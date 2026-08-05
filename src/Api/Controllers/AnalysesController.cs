using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SsasStudio.Api.Analyses;
using SsasStudio.Api.Correlation;
using SsasStudio.Domain.Connections;
using SsasStudio.Domain.Diagnostics;
using SsasStudio.Domain.Identity;
using Microsoft.Extensions.Options;
using SsasStudio.Domain.Persistence;
using SsasStudio.Domain.Query;

namespace SsasStudio.Api.Controllers;

/// <summary>
/// Save/open/rename/duplicate/delete with ETag (docs/architecture/API_CONTRACTS.md,
/// AC-12). Every operation is scoped to the caller's own effective identity name
/// (<see cref="ICallerIdentityAccessor"/>) as the owner id: an id that exists but is
/// owned by someone else produces the exact same 404 ANALYSIS_NOT_FOUND response as an id
/// that does not exist anywhere, so this controller can never be used to enumerate or
/// distinguish another user's saved analyses (IDOR resistance -- see
/// <see cref="ISavedAnalysisService"/>'s own doc comment for why this same guarantee is
/// enforced one layer down, not only here).
///
/// A saved analysis's <see cref="AnalysisDefinition"/> is stored exactly as authored --
/// semantic object IDs and typed filter values, never DAX or result rows (ADR-005). It is
/// NOT re-authorized against fresh SSAS metadata at save time (there is nothing to
/// authorize yet: no DAX is compiled and no SSAS call is made here). Opening
/// (GET .../{id}) only re-checks that the referenced model id is still an authorized
/// connection (docs/architecture/DATA_FLOW.md "Open re-authorizes model access");
/// per-object drift (a since-removed/hidden column, say) is caught the moment the reopened
/// analysis is actually run, by the existing POST /queries -> IAnalysisValidator path --
/// see "Design decisions" in
/// docs/tasks/TASK-0014-save-open-rename-duplicate-delete-with-etag.md for the scope
/// boundary this implies.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/analyses")]
public sealed class AnalysesController : ControllerBase
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    private readonly ISavedAnalysisService _service;
    private readonly IConnectionCatalog _connectionCatalog;
    private readonly ICallerIdentityAccessor _callerIdentityAccessor;
    private readonly ICorrelationIdAccessor _correlationIdAccessor;
    private readonly QueryLimits _limits;

    public AnalysesController(
        ISavedAnalysisService service,
        IConnectionCatalog connectionCatalog,
        ICallerIdentityAccessor callerIdentityAccessor,
        ICorrelationIdAccessor correlationIdAccessor,
        IOptions<QueryLimits> limits)
    {
        _service = service;
        _connectionCatalog = connectionCatalog;
        _callerIdentityAccessor = callerIdentityAccessor;
        _correlationIdAccessor = correlationIdAccessor;
        _limits = limits.Value;
    }

    // GET /api/v1/analyses -- list the caller's own saved analyses only.
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<SavedAnalysisSummaryResponse>>> List(CancellationToken cancellationToken)
    {
        var items = await _service.ListAsync(OwnerId(), cancellationToken);
        return Ok(items.Select(ToSummaryResponse).ToList());
    }

    // POST /api/v1/analyses -- save a new semantic definition.
    [HttpPost]
    public async Task<ActionResult<SavedAnalysisResponse>> Create([FromBody] SaveAnalysisRequest request, CancellationToken cancellationToken)
    {
        EnsureModelAuthorized(request.Analysis.ModelId);
        var name = RequireName(request.Name);
        await EnsureSavedAnalysesCountWithinLimit(cancellationToken);

        var definitionJson = JsonSerializer.Serialize(request.Analysis, SerializerOptions);
        EnsureDefinitionSizeWithinLimit(definitionJson);
        var detail = await _service.CreateAsync(
            OwnerId(), name, request.Analysis.ModelId!, request.Analysis.SchemaVersion, definitionJson, cancellationToken);

        var response = ToDetailResponse(detail);
        Response.Headers.ETag = detail.ETag;
        return CreatedAtAction(nameof(Get), new { id = detail.Id }, response);
    }

    // GET /api/v1/analyses/{id} -- re-authorize and open.
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<SavedAnalysisResponse>> Get(Guid id, CancellationToken cancellationToken)
    {
        var detail = await _service.GetAsync(OwnerId(), id, cancellationToken);
        if (detail is null)
        {
            return NotFoundProblem();
        }

        // Re-authorize model access at open time (docs/architecture/DATA_FLOW.md "Open
        // re-authorizes model access"); a model the caller can no longer see at all is a
        // MODEL_OBJECT_CHANGED, not a silent substitution.
        if (_connectionCatalog.FindById(detail.ModelId) is null)
        {
            return ModelChangedProblem();
        }

        Response.Headers.ETag = detail.ETag;
        return Ok(ToDetailResponse(detail));
    }

    // PUT /api/v1/analyses/{id} with If-Match -- update with optimistic concurrency.
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<SavedAnalysisResponse>> Update(Guid id, [FromBody] UpdateAnalysisRequest request, CancellationToken cancellationToken)
    {
        EnsureModelAuthorized(request.Analysis.ModelId);
        var name = RequireName(request.Name);

        // A missing If-Match is treated as an automatic mismatch (empty string can never
        // equal a real ETag) rather than a separate error shape: it forces every client to
        // fetch the current ETag before updating, which is the safe default for
        // optimistic concurrency and avoids introducing a third stable error code just for
        // a missing header.
        var ifMatch = Request.Headers.IfMatch.Count > 0 ? Request.Headers.IfMatch.ToString() : string.Empty;

        var definitionJson = JsonSerializer.Serialize(request.Analysis, SerializerOptions);
        EnsureDefinitionSizeWithinLimit(definitionJson);
        var result = await _service.UpdateAsync(
            OwnerId(), id, name, request.Analysis.ModelId!, request.Analysis.SchemaVersion, definitionJson, ifMatch, cancellationToken);

        switch (result.Status)
        {
            case SavedAnalysisUpdateStatus.Ok:
                Response.Headers.ETag = result.Detail!.ETag;
                return Ok(ToDetailResponse(result.Detail));
            case SavedAnalysisUpdateStatus.NotFound:
                return NotFoundProblem();
            default:
                return ConflictProblem(result.Detail);
        }
    }

    // POST /api/v1/analyses/{id}/duplicate -- create a personal copy.
    [HttpPost("{id:guid}/duplicate")]
    public async Task<ActionResult<SavedAnalysisResponse>> Duplicate(Guid id, [FromBody] DuplicateAnalysisRequest request, CancellationToken cancellationToken)
    {
        var name = RequireName(request.Name);
        await EnsureSavedAnalysesCountWithinLimit(cancellationToken);
        var detail = await _service.DuplicateAsync(OwnerId(), id, name, cancellationToken);
        if (detail is null)
        {
            return NotFoundProblem();
        }

        Response.Headers.ETag = detail.ETag;
        return CreatedAtAction(nameof(Get), new { id = detail.Id }, ToDetailResponse(detail));
    }

    // DELETE /api/v1/analyses/{id} -- delete an owned analysis. If-Match is optional; when
    // present it must match the current ETag.
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        string? ifMatch = Request.Headers.IfMatch.Count > 0 ? Request.Headers.IfMatch.ToString() : null;
        var result = await _service.DeleteAsync(OwnerId(), id, ifMatch, cancellationToken);

        return result.Status switch
        {
            SavedAnalysisDeleteStatus.Ok => NoContent(),
            SavedAnalysisDeleteStatus.NotFound => NotFoundProblem(),
            _ => ConflictProblem(result.Detail),
        };
    }

    private string OwnerId() => _callerIdentityAccessor.Resolve().Name;

    // Mirrors QueriesController.BuildContext/ModelsController.BuildContext: fails closed
    // to the existing MODEL_ACCESS_DENIED problem (via SsasExceptionHandler) when the
    // supplied model id does not match an authorized connection. Reused here rather than
    // inventing a parallel code, since the meaning is identical.
    private void EnsureModelAuthorized(string? modelId)
    {
        if (string.IsNullOrEmpty(modelId) || _connectionCatalog.FindById(modelId) is null)
        {
            throw new SsasOperationException(SsasErrorCode.AuthorizationDenied, "The requested connection is not authorized.");
        }
    }

    private static string RequireName(string? name)
    {
        var trimmed = name?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || trimmed.Length > 200)
        {
            throw new SsasOperationException(SsasErrorCode.QuerySyntax, "A saved analysis name is required and must be 200 characters or fewer.");
        }

        return trimmed;
    }

    // Coarse storage/resource-exhaustion safeguard (see QueryLimits.MaxSavedDefinitionJsonLength):
    // a saved definition is never validated against the query-time field/measure/sort
    // count limits, so this is the only bound on how large one saved analysis can be.
    // Measured in actual serialized UTF-8 bytes (not .NET's UTF-16 String.Length, which
    // undercounts non-ASCII content by roughly 3x for common multi-byte characters) --
    // TASK-0014 independent review finding 5: the limit is documented and reported as
    // bytes, so it must actually be enforced as bytes.
    private void EnsureDefinitionSizeWithinLimit(string definitionJson)
    {
        var byteCount = System.Text.Encoding.UTF8.GetByteCount(definitionJson);
        if (byteCount > _limits.MaxSavedDefinitionJsonLength)
        {
            throw new SsasOperationException(
                SsasErrorCode.QuerySyntax,
                $"The analysis definition is too large to save (limit {_limits.MaxSavedDefinitionJsonLength} bytes).");
        }
    }

    // Per-owner cap on saved-analysis row count (TASK-0014 independent review finding 2):
    // without this, a single authenticated caller could create an unbounded number of
    // rows via repeated Create/Duplicate calls. Checked before Create/Duplicate succeed,
    // not on Update (which never adds a row).
    private async Task EnsureSavedAnalysesCountWithinLimit(CancellationToken cancellationToken)
    {
        var count = await _service.CountAsync(OwnerId(), cancellationToken);
        if (count >= _limits.MaxSavedAnalysesPerOwner)
        {
            throw new SsasOperationException(
                SsasErrorCode.QuerySyntax,
                $"You have reached the maximum number of saved analyses ({_limits.MaxSavedAnalysesPerOwner}).");
        }
    }

    private static SavedAnalysisSummaryResponse ToSummaryResponse(SavedAnalysisSummary summary) => new(
        summary.Id, summary.Name, summary.ModelId, summary.CreatedAtUtc, summary.UpdatedAtUtc, summary.ETag);

    private static SavedAnalysisResponse ToDetailResponse(SavedAnalysisDetail detail)
    {
        var analysis = JsonSerializer.Deserialize<AnalysisDefinition>(detail.DefinitionJson, SerializerOptions)
            ?? throw new InvalidOperationException("A stored saved-analysis definition failed to deserialize.");

        return new SavedAnalysisResponse(detail.Id, detail.Name, analysis, detail.CreatedAtUtc, detail.UpdatedAtUtc, detail.ETag);
    }

    private ActionResult NotFoundProblem()
    {
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status404NotFound,
            Title = "The saved analysis was not found.",
            Type = "https://ssas-studio/problems/ANALYSIS_NOT_FOUND",
            Extensions =
            {
                ["code"] = "ANALYSIS_NOT_FOUND",
                ["correlationId"] = _correlationIdAccessor.CorrelationId,
            },
        };
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status404NotFound };
    }

    private ActionResult ModelChangedProblem()
    {
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = "The model this analysis references is no longer available.",
            Type = "https://ssas-studio/problems/MODEL_OBJECT_CHANGED",
            Extensions =
            {
                ["code"] = "MODEL_OBJECT_CHANGED",
                ["correlationId"] = _correlationIdAccessor.CorrelationId,
            },
        };
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict };
    }

    // Includes the caller's own current saved state (never another user's data --
    // ownership is already enforced before this is ever called) so the client can decide
    // whether to reload or force-overwrite.
    private ActionResult ConflictProblem(SavedAnalysisDetail? current)
    {
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = "The saved analysis was changed by another request.",
            Type = "https://ssas-studio/problems/ANALYSIS_CONFLICT",
            Extensions =
            {
                ["code"] = "ANALYSIS_CONFLICT",
                ["correlationId"] = _correlationIdAccessor.CorrelationId,
                ["current"] = current is null ? null : ToDetailResponse(current),
            },
        };
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict };
    }
}
