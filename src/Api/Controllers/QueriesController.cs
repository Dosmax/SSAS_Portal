using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SsasStudio.Api.Correlation;
using SsasStudio.Api.Diagnostics;
using SsasStudio.Api.Queries;
using SsasStudio.Domain.Connections;
using SsasStudio.Domain.Diagnostics;
using SsasStudio.Domain.Identity;
using SsasStudio.Domain.Metadata;
using SsasStudio.Domain.Query;

namespace SsasStudio.Api.Controllers;

/// <summary>
/// POST /api/v1/queries and POST /api/v1/queries/{correlationId}/cancel per
/// docs/architecture/API_CONTRACTS.md. The request body is a semantic
/// <see cref="AnalysisDefinition"/> (object IDs and typed filter values) only — there is
/// no path here, or anywhere else in this controller, that accepts DAX text, a table
/// name, or a column name directly from the caller. Every object ID is resolved against
/// the caller's own freshly fetched, security-scoped metadata snapshot by
/// <see cref="IAnalysisValidator"/> before <see cref="IDaxCompiler"/> ever runs, following
/// docs/architecture/BACKEND.md "Query orchestration" and
/// <see cref="ModelsController.BuildContext"/>'s fail-closed EngineContext construction.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/queries")]
public sealed class QueriesController : ControllerBase
{
    private readonly IConnectionCatalog _connectionCatalog;
    private readonly ISsasMetadataService _metadataService;
    private readonly IAnalysisValidator _validator;
    private readonly IDaxCompiler _compiler;
    private readonly ISsasQueryExecutor _executor;
    private readonly IQueryResultTransformer _transformer;
    private readonly ICallerIdentityAccessor _callerIdentityAccessor;
    private readonly ICorrelationIdAccessor _correlationIdAccessor;
    private readonly IQueryCancellationRegistry _cancellationRegistry;
    private readonly IQueryConcurrencyLimiter _concurrencyLimiter;
    private readonly QueryLimits _limits;
    private readonly ILogger<QueriesController> _logger;

    public QueriesController(
        IConnectionCatalog connectionCatalog,
        ISsasMetadataService metadataService,
        IAnalysisValidator validator,
        IDaxCompiler compiler,
        ISsasQueryExecutor executor,
        IQueryResultTransformer transformer,
        ICallerIdentityAccessor callerIdentityAccessor,
        ICorrelationIdAccessor correlationIdAccessor,
        IQueryCancellationRegistry cancellationRegistry,
        IQueryConcurrencyLimiter concurrencyLimiter,
        IOptions<QueryLimits> limits,
        ILogger<QueriesController> logger)
    {
        _connectionCatalog = connectionCatalog;
        _metadataService = metadataService;
        _validator = validator;
        _compiler = compiler;
        _executor = executor;
        _transformer = transformer;
        _callerIdentityAccessor = callerIdentityAccessor;
        _correlationIdAccessor = correlationIdAccessor;
        _cancellationRegistry = cancellationRegistry;
        _concurrencyLimiter = concurrencyLimiter;
        _limits = limits.Value;
        _logger = logger;
    }

    [HttpPost]
    public async Task<ActionResult<QueryResult>> RunQuery([FromBody] QueryRequest request, CancellationToken cancellationToken)
    {
        // Per-caller concurrency throttle (QueryLimits.MaxConcurrentInteractiveQueriesPerUser,
        // TASK-0016 hardening -- previously declared but never enforced anywhere). Reserved
        // BEFORE any SSAS/metadata work begins for a request that will be rejected, and
        // always released in the outermost finally below, regardless of how the request
        // completes (success, validation failure, cancellation, or timeout).
        var ownerId = _callerIdentityAccessor.Resolve().Name;
        if (!_concurrencyLimiter.TryEnter(ownerId, _limits.MaxConcurrentInteractiveQueriesPerUser))
        {
            throw new SsasOperationException(
                SsasErrorCode.ConcurrencyLimitExceeded,
                $"You have reached the maximum number of concurrent interactive queries ({_limits.MaxConcurrentInteractiveQueriesPerUser}). Wait for an existing query to finish or cancel it.");
        }

        try
        {
            var context = BuildContext(request.Analysis.ModelId);

            var outerCts = _cancellationRegistry.Register(ownerId, context.CorrelationId, cancellationToken);
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(outerCts.Token);

            try
            {
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(_limits.QueryTimeoutSeconds));

                // TASK-0033: each stage timed separately. Subtracting SSAS from the total and
                // calling the remainder "serialization" is what produced two wrong readings in
                // TASK-0031; a subtraction cannot say which stage grew.
                var stages = new QueryStageTimings();

                var metadata = await _metadataService.GetMetadataAsync(context, timeoutCts.Token);
                stages.MetadataDone();

                var validation = _validator.Validate(request.Analysis, metadata, _limits);
                stages.ValidationDone();
                if (!validation.IsValid)
                {
                    // A validation failure returns a response directly rather than
                    // throwing, so it never reaches SsasExceptionHandler's own logging --
                    // without this, a 400 INVALID_ANALYSIS had zero log trail anywhere.
                    _logger.LogInformation(
                        "Query validation failed. correlationId={CorrelationId} modelId={ModelId} failureCount={FailureCount}",
                        context.CorrelationId, context.ConnectionId, validation.Failures.Count);
                    return BuildInvalidAnalysisResponse(validation.Failures, context.CorrelationId);
                }

                var plan = _compiler.Compile(validation.Analysis!, metadata, _limits);
                stages.PlanningDone();

                var raw = await _executor.ExecuteAsync(context, plan, _limits, timeoutCts.Token);
                stages.SsasDone();

                var result = _transformer.Transform(plan, raw, _limits);
                result = result with { StateRevision = request.StateRevision, CorrelationId = context.CorrelationId };
                stages.TransformDone();

                // The only success-path completion record anywhere in the pipeline (the
                // SSAS execution layer itself only logs the start of execution and
                // failures, docs/architecture/OBSERVABILITY.md's own documented "Metrics"
                // -- row/cell counts, durations, limit rejections -- had no log trail to
                // source from at all before this). Counts/flags only, per
                // .claude/rules/backend.md "Log fingerprints and timings, not raw
                // sensitive filters or result values" -- never a filter value or a cell.
                _logger.LogInformation(
                    "Query completed. correlationId={CorrelationId} modelId={ModelId} fingerprint={Fingerprint} elapsedMs={ElapsedMs} rowCount={RowCount} columnCount={ColumnCount} measureCount={MeasureCount} truncatedByRowLimit={TruncatedByRowLimit} truncatedByCellLimit={TruncatedByCellLimit} warningCount={WarningCount}",
                    context.CorrelationId, context.ConnectionId, plan.Fingerprint, result.Elapsed.TotalMilliseconds,
                    result.RowAxis.Count, result.ColumnAxis.Count, result.Measures.Count,
                    result.TruncatedByRowLimit, result.TruncatedByCellLimit, result.Warnings.Count);

                // Durations and counts only, never a value. "unattributed" is the part the
                // timers do not cover -- if it is large, the cost is somewhere this
                // instrumentation does not yet look, and saying so beats attributing it to
                // whichever stage happened to be measured last.
                _logger.LogInformation(
                    "Query stages. correlationId={CorrelationId} metadataMs={MetadataMs:F0} validationMs={ValidationMs:F0} planningMs={PlanningMs:F0} ssasMs={SsasMs:F0} transformMs={TransformMs:F0} unattributedMs={UnattributedMs:F0} actionMs={ActionMs:F0} rows={RowCount} cells={CellCount}",
                    context.CorrelationId, stages.MetadataMs, stages.ValidationMs, stages.PlanningMs,
                    stages.SsasMs, stages.TransformMs, stages.UnattributedMs, stages.TotalActionMs,
                    result.RowAxis.Count, (long)result.RowAxis.Count * result.ColumnAxis.Count * result.Measures.Count);

                return Ok(result);
            }
            catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !outerCts.IsCancellationRequested)
            {
                // CancelAfter fired but neither the caller's own token nor an explicit
                // POST /cancel did: this is a timeout, not a cancellation.
                throw new SsasOperationException(SsasErrorCode.Timeout, "The query timed out.");
            }
            finally
            {
                _cancellationRegistry.Complete(ownerId, context.CorrelationId);
            }
        }
        finally
        {
            _concurrencyLimiter.Exit(ownerId);
        }
    }

    // POST /api/v1/queries/{correlationId}/cancel
    // Best-effort only (docs/architecture/API_CONTRACTS.md): always returns 202 whether or
    // not a matching in-flight query was found, so this endpoint cannot be used to probe
    // for the existence of another user's correlation ID. TASK-0016 hardening: the
    // caller's own effective identity is resolved here (same accessor/pattern
    // AnalysesController/ExportsController use for OwnerId() scoping) and only a query
    // registered by that SAME identity is actually asked to cancel -- a mismatched owner
    // and a genuinely unknown correlation ID both silently no-op, producing the identical
    // 202 response either way.
    [HttpPost("{correlationId}/cancel")]
    public IActionResult CancelQuery(string correlationId)
    {
        var ownerId = _callerIdentityAccessor.Resolve().Name;
        _cancellationRegistry.TryCancel(ownerId, correlationId);
        return Accepted();
    }

    private ActionResult<QueryResult> BuildInvalidAnalysisResponse(IReadOnlyList<ValidationFailure> failures, string correlationId)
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
                // Detail text only ever echoes back the caller's own submitted object IDs
                // and a stable failure code; it never names an unauthorized/hidden object
                // the caller did not already reference themselves.
                ["errors"] = failures.Select(f => new { code = f.Code.ToString(), detail = f.Detail }).ToList()
            }
        };

        return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest };
    }

    // Mirrors ModelsController.BuildContext: fails closed to AuthorizationDenied when the
    // supplied model ID does not match an authorized connection. There is no path here
    // that accepts a raw server/catalog from the caller.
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
}
