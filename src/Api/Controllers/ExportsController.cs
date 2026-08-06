using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SsasStudio.Api.Correlation;
using SsasStudio.Api.Exports;
using SsasStudio.Domain.Connections;
using SsasStudio.Domain.Diagnostics;
using SsasStudio.Domain.Export;
using SsasStudio.Domain.Identity;
using SsasStudio.Domain.Metadata;
using SsasStudio.Domain.Query;

namespace SsasStudio.Api.Controllers;

/// <summary>
/// POST /api/v1/exports, GET /api/v1/exports/{id}, GET /api/v1/exports/{id}/download
/// (AC-13, docs/architecture/API_CONTRACTS.md). The request body is the exact same
/// semantic <see cref="AnalysisDefinition"/> shape POST /queries already accepts, plus a
/// format field -- there is no code path here that accepts DAX text, a table name, or a
/// column name directly from the caller. Export generation re-runs the SAME
/// validate -> compile -> execute -> transform pipeline <see cref="QueriesController.RunQuery"/>
/// uses, under the caller's OWN effective identity (<see cref="BuildContext"/> mirrors
/// <see cref="QueriesController.BuildContext"/> exactly), so RLS/OLS is enforced
/// identically to an interactive query -- never a shared/service identity, never a
/// cached/stale result.
///
/// Deliberately synchronous (no background job queue/worker): the export completes fully
/// -- validate, compile, execute, transform, generate the file, persist it -- inside this
/// one POST /exports call. This keeps the export's security surface identical to
/// POST /queries's own (there is no separate place a stale/cached result could diverge
/// from a fresh RLS/OLS-authorized run). A generation failure never persists a row; it
/// produces an EXPORT_FAILED Problem Details response instead, so GET /exports/{id} only
/// ever reports a job that already finished successfully -- "Status" is always
/// "completed" (see <see cref="ExportStatusResponse"/>'s doc comment).
///
/// Ownership scoping mirrors <see cref="AnalysesController"/> exactly: every read is
/// scoped to the caller's own effective identity (<see cref="IExportJobService"/>'s
/// ownerId parameter), and an id that exists but is owned by someone else -- or has
/// expired -- produces the identical 404 EXPORT_NOT_FOUND response as an id that never
/// existed (IDOR resistance).
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/exports")]
public sealed class ExportsController : ControllerBase
{
    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();

    private readonly IConnectionCatalog _connectionCatalog;
    private readonly ISsasMetadataService _metadataService;
    private readonly IAnalysisValidator _validator;
    private readonly IDaxCompiler _compiler;
    private readonly ISsasQueryExecutor _executor;
    private readonly IQueryResultTransformer _transformer;
    private readonly ICsvExportGenerator _csvGenerator;
    private readonly IXlsxExportGenerator _xlsxGenerator;
    private readonly IExportJobService _exportJobService;
    private readonly ICallerIdentityAccessor _callerIdentityAccessor;
    private readonly ICorrelationIdAccessor _correlationIdAccessor;
    private readonly QueryLimits _limits;
    private readonly ILogger<ExportsController> _logger;

    public ExportsController(
        IConnectionCatalog connectionCatalog,
        ISsasMetadataService metadataService,
        IAnalysisValidator validator,
        IDaxCompiler compiler,
        ISsasQueryExecutor executor,
        IQueryResultTransformer transformer,
        ICsvExportGenerator csvGenerator,
        IXlsxExportGenerator xlsxGenerator,
        IExportJobService exportJobService,
        ICallerIdentityAccessor callerIdentityAccessor,
        ICorrelationIdAccessor correlationIdAccessor,
        IOptions<QueryLimits> limits,
        ILogger<ExportsController> logger)
    {
        _connectionCatalog = connectionCatalog;
        _metadataService = metadataService;
        _validator = validator;
        _compiler = compiler;
        _executor = executor;
        _transformer = transformer;
        _csvGenerator = csvGenerator;
        _xlsxGenerator = xlsxGenerator;
        _exportJobService = exportJobService;
        _callerIdentityAccessor = callerIdentityAccessor;
        _correlationIdAccessor = correlationIdAccessor;
        _limits = limits.Value;
        _logger = logger;
    }

    [HttpPost]
    public async Task<ActionResult<ExportStatusResponse>> Create([FromBody] ExportRequest request, CancellationToken cancellationToken)
    {
        if (!ExportFormatExtensions.TryParse(request.Format, out var format))
        {
            throw new SsasOperationException(SsasErrorCode.QuerySyntax, "The export format must be 'csv' or 'xlsx'.");
        }

        RequireValidName(request.Name);

        await EnsureExportsCountWithinLimit(cancellationToken);

        var context = BuildContext(request.Analysis.ModelId);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(_limits.QueryTimeoutSeconds));

        try
        {
            var metadata = await _metadataService.GetMetadataAsync(context, timeoutCts.Token);

            var validation = _validator.Validate(request.Analysis, metadata, _limits);
            if (!validation.IsValid)
            {
                // Same reasoning as QueriesController.RunQuery: a validation failure
                // returns directly instead of throwing, so it never reaches
                // SsasExceptionHandler's own logging.
                _logger.LogInformation(
                    "Export validation failed. correlationId={CorrelationId} modelId={ModelId} failureCount={FailureCount}",
                    context.CorrelationId, context.ConnectionId, validation.Failures.Count);
                return BuildInvalidAnalysisResponse(validation.Failures, context.CorrelationId);
            }

            var plan = _compiler.Compile(validation.Analysis!, metadata, _limits);
            var raw = await _executor.ExecuteAsync(context, plan, _limits, timeoutCts.Token);
            var result = _transformer.Transform(plan, raw, _limits);

            var (content, contentType) = GenerateFile(format, result);

            var name = DeriveExportName(request.Name);
            var expiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(_limits.ExportDownloadTtlMinutes);

            var job = await _exportJobService.CreateAsync(
                OwnerId(), name, format, result.ModelId, content, contentType, expiresAtUtc, cancellationToken);

            // Only success-path completion record for exports anywhere -- counts/size/
            // format only, per .claude/rules/backend.md "Log fingerprints and timings,
            // not raw sensitive filters or result values"; never a cell value or the
            // exported name (a user-chosen display string, not a stable/safe attribute).
            _logger.LogInformation(
                "Export completed. correlationId={CorrelationId} modelId={ModelId} exportId={ExportId} format={Format} elapsedMs={ElapsedMs} rowCount={RowCount} byteCount={ByteCount}",
                context.CorrelationId, context.ConnectionId, job.Id, format, result.Elapsed.TotalMilliseconds, result.RowAxis.Count, content.Length);

            var response = ToStatusResponse(job.Id, job.Name, job.Format, job.CreatedAtUtc, job.ExpiresAtUtc);
            return CreatedAtAction(nameof(GetStatus), new { id = job.Id }, response);
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new SsasOperationException(SsasErrorCode.Timeout, "The export timed out.");
        }
    }

    // GET /api/v1/exports/{id} -- status only. Always reports "completed" (see
    // ExportStatusResponse's doc comment): generation is synchronous, so a job only ever
    // exists once it has already finished.
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ExportStatusResponse>> GetStatus(Guid id, CancellationToken cancellationToken)
    {
        var status = await _exportJobService.GetStatusAsync(OwnerId(), id, cancellationToken);
        if (status is null)
        {
            return NotFoundProblem();
        }

        return Ok(ToStatusResponse(status.Id, status.Name, status.Format, status.CreatedAtUtc, status.ExpiresAtUtc));
    }

    // GET /api/v1/exports/{id}/download -- short-lived authorized download. An id that
    // does not exist, is owned by someone else, or has expired all produce the identical
    // 404 EXPORT_NOT_FOUND response (see NotFoundProblem/IExportJobService's doc comment).
    [HttpGet("{id:guid}/download")]
    public async Task<IActionResult> Download(Guid id, CancellationToken cancellationToken)
    {
        var job = await _exportJobService.GetForDownloadAsync(OwnerId(), id, cancellationToken);
        if (job is null)
        {
            return NotFoundProblem();
        }

        var fileName = SanitizeFileName(job.Name) + ExtensionFor(job.Format);
        Response.Headers.ContentDisposition = $"attachment; filename=\"{fileName}\"";
        return File(job.Content, job.ContentType);
    }

    private string OwnerId() => _callerIdentityAccessor.Resolve().Name;

    // Mirrors QueriesController.BuildContext exactly: fails closed to MODEL_ACCESS_DENIED
    // when the supplied model id does not match an authorized connection, and always
    // builds the EngineContext from the caller's OWN resolved effective identity -- never
    // a shared/service identity. There is no path here that accepts a raw server/catalog
    // from the caller.
    private EngineContext BuildContext(string? modelId)
    {
        var profile = modelId is not null ? _connectionCatalog.FindById(modelId) : null;
        if (profile is null)
        {
            throw new SsasOperationException(
                SsasErrorCode.AuthorizationDenied,
                "The requested connection is not authorized.");
        }

        var identity = _callerIdentityAccessor.Resolve();
        return new EngineContext(profile.Id, profile.Server, profile.Catalog, identity, _correlationIdAccessor.CorrelationId);
    }

    // Per-owner cap on active export-job row count (mirrors
    // AnalysesController.EnsureSavedAnalysesCountWithinLimit / QueryLimits.MaxExportsPerOwner's
    // own doc comment): each row stores full generated file bytes, so without this a
    // caller could accumulate an unbounded number of them.
    private async Task EnsureExportsCountWithinLimit(CancellationToken cancellationToken)
    {
        var count = await _exportJobService.CountActiveAsync(OwnerId(), cancellationToken);
        if (count >= _limits.MaxExportsPerOwner)
        {
            throw new SsasOperationException(
                SsasErrorCode.QuerySyntax,
                $"You have reached the maximum number of active exports ({_limits.MaxExportsPerOwner}).");
        }
    }

    // File generation is pure in-process formatting of an already-authorized QueryResult
    // (no further SSAS/DAX involvement); a failure here is classified as EXPORT_FAILED and
    // never surfaced with the raw underlying exception message/stack trace
    // (.claude/rules/backend.md "Return RFC 7807 Problem Details with stable application
    // codes"; the raw exported cell values themselves are never logged either -- only the
    // exception is passed through as SsasOperationException's inner exception, which
    // SsasExceptionHandler logs via structured fields, not raw content).
    private (byte[] Content, string ContentType) GenerateFile(ExportFormat format, QueryResult result)
    {
        try
        {
            return format switch
            {
                ExportFormat.Csv => (_csvGenerator.Generate(result), "text/csv"),
                ExportFormat.Xlsx => (_xlsxGenerator.Generate(result), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"),
                _ => throw new SsasOperationException(SsasErrorCode.QuerySyntax, "The export format must be 'csv' or 'xlsx'."),
            };
        }
        catch (SsasOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new SsasOperationException(SsasErrorCode.ExportFailed, "The export could not be generated.", ex);
        }
    }

    // Mirrors AnalysesController.RequireName's length bound (ExportJobEntity.Name is
    // NVARCHAR(200), see 0002_CreateExportJobs.sql), but -- unlike a saved analysis's name
    // -- an export Name is optional (DeriveExportName auto-derives "export" when absent),
    // so a null/blank Name is always allowed through here; only an explicit, over-length
    // Name is rejected. Deliberately called BEFORE the validate -> compile -> execute ->
    // transform -> generate pipeline runs: without this, an over-length Name would still
    // pass validation, trigger a real SSAS round trip under the caller's identity, and only
    // then fail inside EfExportJobService.CreateAsync's SaveChangesAsync -- which is not
    // covered by ExportsController's own EXPORT_FAILED try/catch (only file generation is),
    // so it would otherwise surface as a generic 500 UNEXPECTED_ERROR instead of a clean
    // 400 INVALID_ANALYSIS, after wasted work.
    private static void RequireValidName(string? name)
    {
        var trimmed = name?.Trim();
        if (!string.IsNullOrEmpty(trimmed) && trimmed.Length > 200)
        {
            throw new SsasOperationException(SsasErrorCode.QuerySyntax, "An export name must be 200 characters or fewer.");
        }
    }

    // Derives a safe file-name base: the caller-supplied display name (e.g. the currently
    // open saved analysis's own name) if present, else a generic name. The raw string is
    // never trusted as-is -- SanitizeFileName strips anything that could break a
    // filesystem path or a Content-Disposition header before it is ever used as one.
    private static string DeriveExportName(string? requestedName)
    {
        var trimmed = requestedName?.Trim();
        return string.IsNullOrEmpty(trimmed) ? "export" : trimmed;
    }

    // Strips filesystem-invalid characters plus anything that could break a
    // Content-Disposition header value (quotes, control characters, CR/LF) -- never let a
    // caller-supplied display name inject header-breaking content into the download
    // response. Bounded length so an unreasonably long name cannot bloat the header.
    private static string SanitizeFileName(string name)
    {
        var builder = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (Array.IndexOf(InvalidFileNameChars, ch) >= 0 || ch == '"' || ch < 0x20)
            {
                continue;
            }

            builder.Append(ch);
        }

        var sanitized = builder.ToString().Trim();
        if (sanitized.Length == 0)
        {
            sanitized = "export";
        }

        return sanitized.Length > 100 ? sanitized[..100] : sanitized;
    }

    private static string ExtensionFor(ExportFormat format) => format switch
    {
        ExportFormat.Csv => ".csv",
        ExportFormat.Xlsx => ".xlsx",
        _ => string.Empty,
    };

    private static ExportStatusResponse ToStatusResponse(Guid id, string name, ExportFormat format, DateTimeOffset createdAtUtc, DateTimeOffset expiresAtUtc) =>
        new(id, name, format.ToWireValue(), "completed", createdAtUtc, expiresAtUtc);

    // Mirrors QueriesController.BuildInvalidAnalysisResponse exactly: detail text only
    // ever echoes back the caller's own submitted object IDs and a stable failure code.
    private ActionResult<ExportStatusResponse> BuildInvalidAnalysisResponse(IReadOnlyList<ValidationFailure> failures, string correlationId)
    {
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "The analysis could not be validated.",
            Type = "https://ssas-studio/problems/INVALID_ANALYSIS",
            Extensions =
            {
                ["code"] = "INVALID_ANALYSIS",
                ["correlationId"] = correlationId,
                ["errors"] = failures.Select(f => new { code = f.Code.ToString(), detail = f.Detail }).ToList(),
            },
        };

        return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest };
    }

    // Mirrors AnalysesController.NotFoundProblem exactly -- "does not exist", "owned by
    // someone else", and "expired" are all reported identically, by design.
    private ActionResult NotFoundProblem()
    {
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status404NotFound,
            Title = "The export was not found.",
            Type = "https://ssas-studio/problems/EXPORT_NOT_FOUND",
            Extensions =
            {
                ["code"] = "EXPORT_NOT_FOUND",
                ["correlationId"] = _correlationIdAccessor.CorrelationId,
            },
        };
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status404NotFound };
    }
}
