using Microsoft.AnalysisServices.AdomdClient;
using Microsoft.Extensions.Logging;
using SsasStudio.Domain.Diagnostics;
using SsasStudio.Domain.Identity;
using SsasStudio.Infrastructure.Ssas.Connections;
using SsasStudio.Infrastructure.Ssas.Identity;

namespace SsasStudio.Infrastructure.Ssas.Diagnostics;

// Executes exactly one fixed, whitelisted DAX statement per known connection id. There is
// no code path in this class that accepts DAX text, a table/column name, or any other
// identifier from a caller. Adding a new proof query means adding a new whitelist entry
// here, not accepting one from a request.
public sealed class AdomdReferenceQueryService : ISsasReferenceQueryService
{
    private static readonly IReadOnlyDictionary<string, string> ReferenceQueryByConnectionId =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["adventure-works-internet-sales"] = ReferenceDaxQueries.AdventureWorksInternetSalesTopCategories
        };

    private readonly ICallerIdentityAccessor _callerIdentityAccessor;
    private readonly ILogger<AdomdReferenceQueryService> _logger;

    public AdomdReferenceQueryService(
        ICallerIdentityAccessor callerIdentityAccessor,
        ILogger<AdomdReferenceQueryService> logger)
    {
        _callerIdentityAccessor = callerIdentityAccessor;
        _logger = logger;
    }

    public async Task<ReferenceQueryResult> ExecuteReferenceQueryAsync(EngineContext context, CancellationToken cancellationToken)
    {
        if (!ReferenceQueryByConnectionId.TryGetValue(context.ConnectionId, out var dax))
        {
            throw new SsasOperationException(
                SsasErrorCode.QuerySyntax,
                "No reference query is whitelisted for this connection.");
        }

        var delegationIdentity = _callerIdentityAccessor.TryGetDelegationCapableWindowsIdentity();

        _logger.LogInformation(
            "Executing SSAS reference query. correlationId={CorrelationId} connectionId={ConnectionId} identitySource={IdentitySource}",
            context.CorrelationId, context.ConnectionId, context.Identity.Source);

        try
        {
            return await ImpersonationRunner.RunAsync(
                delegationIdentity,
                () => RunQuery(context, dax, cancellationToken),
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
                "SSAS reference query failed. correlationId={CorrelationId} errorCode={ErrorCode}",
                context.CorrelationId, classified.ErrorCode);
            throw classified;
        }
    }

    private static ReferenceQueryResult RunQuery(EngineContext context, string dax, CancellationToken cancellationToken)
    {
        var started = DateTime.UtcNow;
        var connectionString = SsasConnectionStringFactory.Build(context.Server, context.Catalog, 60);

        using var connection = new AdomdConnection(connectionString);
        connection.Open();
        cancellationToken.ThrowIfCancellationRequested();

        using var command = new AdomdCommand(dax, connection)
        {
            CommandTimeout = 60
        };

        using var registration = cancellationToken.Register(SafeCancel, command);

        using var reader = command.ExecuteReader();

        var columnNames = new List<string>(reader.FieldCount);
        for (var i = 0; i < reader.FieldCount; i++)
        {
            columnNames.Add(reader.GetName(i));
        }

        var rows = new List<IReadOnlyList<object?>>();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();

            var row = new object?[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++)
            {
                row[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            }

            rows.Add(row);
        }

        return new ReferenceQueryResult(columnNames, rows, DateTime.UtcNow - started);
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
