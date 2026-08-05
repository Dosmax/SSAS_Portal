using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SsasStudio.Api.Correlation;
using SsasStudio.Domain.Connections;
using SsasStudio.Domain.Diagnostics;
using SsasStudio.Domain.Identity;
using SsasStudio.Domain.Metadata;
using SsasStudio.Domain.Query;

namespace SsasStudio.Api.Controllers;

/// <summary>
/// POST /api/v1/models/{modelId}/members/search per docs/architecture/API_CONTRACTS.md
/// ("Bounded typed member page"). The request body carries only a semantic object ID and
/// free search text — there is no path here that accepts DAX text, a table name, or a
/// column name directly. <see cref="ColumnAuthorization"/> resolves the object ID against
/// the caller's own freshly fetched, security-scoped metadata snapshot before
/// <see cref="IMemberSearchService"/> ever runs, following the same fail-closed
/// <see cref="EngineContext"/> construction as <see cref="ModelsController"/> and
/// <see cref="QueriesController"/>.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/models")]
public sealed class MembersController : ControllerBase
{
    private readonly IConnectionCatalog _connectionCatalog;
    private readonly ISsasMetadataService _metadataService;
    private readonly IMemberSearchService _memberSearchService;
    private readonly ICallerIdentityAccessor _callerIdentityAccessor;
    private readonly ICorrelationIdAccessor _correlationIdAccessor;
    private readonly QueryLimits _limits;

    public MembersController(
        IConnectionCatalog connectionCatalog,
        ISsasMetadataService metadataService,
        IMemberSearchService memberSearchService,
        ICallerIdentityAccessor callerIdentityAccessor,
        ICorrelationIdAccessor correlationIdAccessor,
        IOptions<QueryLimits> limits)
    {
        _connectionCatalog = connectionCatalog;
        _metadataService = metadataService;
        _memberSearchService = memberSearchService;
        _callerIdentityAccessor = callerIdentityAccessor;
        _correlationIdAccessor = correlationIdAccessor;
        _limits = limits.Value;
    }

    [HttpPost("{modelId}/members/search")]
    public async Task<ActionResult<MemberSearchResponse>> Search(
        string modelId,
        [FromBody] MemberSearchRequest request,
        CancellationToken cancellationToken)
    {
        var context = BuildContext(modelId);

        var metadata = await _metadataService.GetMetadataAsync(context, cancellationToken);

        var resolved = ColumnAuthorization.Resolve(metadata, request.ObjectId);
        if (resolved is null)
        {
            return BuildInvalidObjectResponse(request.ObjectId, context.CorrelationId);
        }

        var take = request.Take > 0
            ? Math.Min(request.Take, _limits.MemberSearchMaxPageSize)
            : _limits.MemberSearchDefaultPageSize;

        var result = await _memberSearchService.SearchAsync(
            context, resolved, request.SearchText, take, _limits, cancellationToken);

        return Ok(new MemberSearchResponse(resolved.DataType, result.Members, result.HasMore));
    }

    private ActionResult<MemberSearchResponse> BuildInvalidObjectResponse(string objectId, string correlationId)
    {
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "The requested object could not be validated.",
            Type = "https://ssas-studio/problems/INVALID_ANALYSIS",
            Extensions =
            {
                ["code"] = "INVALID_ANALYSIS",
                ["correlationId"] = correlationId,
                // Echoes back only the caller's own submitted object ID; never names an
                // unauthorized/hidden object the caller did not already reference.
                ["errors"] = new[] { new { code = "UnknownObject", detail = $"'{objectId}' is not an authorized filterable column for this model." } }
            }
        };

        return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest };
    }

    // Mirrors ModelsController.BuildContext/QueriesController.BuildContext: fails closed to
    // AuthorizationDenied when the supplied model ID does not match an authorized
    // connection. There is no path here that accepts a raw server/catalog from the caller.
    private EngineContext BuildContext(string modelId)
    {
        var profile = _connectionCatalog.FindById(modelId);
        if (profile is null)
        {
            throw new SsasOperationException(
                SsasErrorCode.AuthorizationDenied,
                "The requested connection is not authorized.");
        }

        var identity = _callerIdentityAccessor.Resolve();
        return new EngineContext(profile.Id, profile.Server, profile.Catalog, identity, _correlationIdAccessor.CorrelationId);
    }
}
