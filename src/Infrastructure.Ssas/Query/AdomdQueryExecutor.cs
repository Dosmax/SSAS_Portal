using Microsoft.AnalysisServices.AdomdClient;
using Microsoft.Extensions.Logging;
using SsasStudio.Domain.Diagnostics;
using SsasStudio.Domain.Identity;
using SsasStudio.Domain.Query;
using SsasStudio.Infrastructure.Ssas.Connections;
using SsasStudio.Infrastructure.Ssas.Diagnostics;
using SsasStudio.Infrastructure.Ssas.Identity;

namespace SsasStudio.Infrastructure.Ssas.Query;

/// <summary>
/// Executes exactly the DAX text carried by a <see cref="QueryPlan"/> — produced only by
/// the validator + <c>IDaxCompiler</c> pipeline, never accepted raw from a request — using
/// the same short-lived-connection/impersonation/timeout/cancellation pattern as
/// <see cref="SsasStudio.Infrastructure.Ssas.Diagnostics.AdomdReferenceQueryService"/>.
/// </summary>
public sealed class AdomdQueryExecutor : ISsasQueryExecutor
{
    private readonly ICallerIdentityAccessor _callerIdentityAccessor;
    private readonly ILogger<AdomdQueryExecutor> _logger;

    public AdomdQueryExecutor(ICallerIdentityAccessor callerIdentityAccessor, ILogger<AdomdQueryExecutor> logger)
    {
        _callerIdentityAccessor = callerIdentityAccessor;
        _logger = logger;
    }

    public async Task<RawQueryResult> ExecuteAsync(EngineContext context, QueryPlan plan, QueryLimits limits, CancellationToken cancellationToken)
    {
        var delegationIdentity = _callerIdentityAccessor.TryGetDelegationCapableWindowsIdentity();

        _logger.LogInformation(
            "Executing compiled query. correlationId={CorrelationId} connectionId={ConnectionId} fingerprint={Fingerprint} identitySource={IdentitySource}",
            context.CorrelationId, context.ConnectionId, plan.Fingerprint, context.Identity.Source);

        try
        {
            return await ImpersonationRunner.RunAsync(
                delegationIdentity,
                () => RunQuery(context, plan, limits, cancellationToken),
                cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not SsasOperationException)
        {
            var classified = SsasErrorClassifier.Classify(ex);
            _logger.LogWarning(
                "Compiled query execution failed. correlationId={CorrelationId} fingerprint={Fingerprint} errorCode={ErrorCode}",
                context.CorrelationId, plan.Fingerprint, classified.ErrorCode);
            throw classified;
        }
    }

    private static RawQueryResult RunQuery(EngineContext context, QueryPlan plan, QueryLimits limits, CancellationToken cancellationToken)
    {
        var started = DateTime.UtcNow;
        var connectionString = SsasConnectionStringFactory.Build(context.Server, context.Catalog, limits.QueryTimeoutSeconds);

        using var connection = new AdomdConnection(connectionString);
        connection.Open();
        cancellationToken.ThrowIfCancellationRequested();

        using var command = new AdomdCommand(plan.Dax, connection)
        {
            CommandTimeout = limits.QueryTimeoutSeconds
        };

        using var registration = cancellationToken.Register(SafeCancel, command);

        using var reader = command.ExecuteReader();

        var columnNames = new List<string>(reader.FieldCount);
        for (var i = 0; i < reader.FieldCount; i++)
        {
            columnNames.Add(reader.GetName(i));
        }

        var rows = new List<IReadOnlyList<object?>>();
        var truncated = false;

        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (rows.Count >= limits.MaxSourceRows)
            {
                // Do not silently keep reading an unbounded result: stop, report the
                // truncation, and let the transformer surface it as a warning rather than
                // throwing (docs/architecture/DAX_COMPILER.md "Safety and reliability").
                truncated = true;
                break;
            }

            var row = new object?[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++)
            {
                row[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            }

            rows.Add(row);
        }

        return new RawQueryResult(columnNames, rows, truncated, DateTime.UtcNow - started);
    }

    private static void SafeCancel(object? state)
    {
        if (state is AdomdCommand command)
        {
            try
            {
                command.Cancel();
            }
            catch
            {
                // Best-effort cancellation only; the primary ExecuteReader call will still
                // observe OperationCanceledException via the token check above.
            }
        }
    }
}
