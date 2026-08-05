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
/// SSAS/DAX-specific <see cref="IMemberSearchService"/> implementation (ADR-002 adapter
/// boundary). Mirrors <see cref="AdomdQueryExecutor"/>'s short-lived-connection/
/// impersonation/cancellation pattern. The DAX text itself is built once by the pure,
/// separately-tested <see cref="MemberSearchDaxBuilder"/> from an already-authorized
/// <see cref="ColumnAuthorization.ResolvedColumn"/> — this class never sees a raw table or
/// column name, only what the caller (<c>MembersController</c>) already resolved against
/// the caller's own metadata snapshot.
/// </summary>
public sealed class AdomdMemberSearchService : IMemberSearchService
{
    private readonly ICallerIdentityAccessor _callerIdentityAccessor;
    private readonly ILogger<AdomdMemberSearchService> _logger;

    public AdomdMemberSearchService(ICallerIdentityAccessor callerIdentityAccessor, ILogger<AdomdMemberSearchService> logger)
    {
        _callerIdentityAccessor = callerIdentityAccessor;
        _logger = logger;
    }

    public async Task<MemberSearchResult> SearchAsync(
        EngineContext context,
        ColumnAuthorization.ResolvedColumn column,
        string? searchText,
        int take,
        QueryLimits limits,
        CancellationToken cancellationToken)
    {
        var delegationIdentity = _callerIdentityAccessor.TryGetDelegationCapableWindowsIdentity();

        _logger.LogInformation(
            "Searching members. correlationId={CorrelationId} connectionId={ConnectionId} table={Table} column={Column}",
            context.CorrelationId, context.ConnectionId, column.TableName, column.ColumnName);

        try
        {
            return await ImpersonationRunner.RunAsync(
                delegationIdentity,
                () => RunSearch(context, column, searchText, take, limits, cancellationToken),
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
                "Member search failed. correlationId={CorrelationId} table={Table} column={Column} errorCode={ErrorCode}",
                context.CorrelationId, column.TableName, column.ColumnName, classified.ErrorCode);
            throw classified;
        }
    }

    private static MemberSearchResult RunSearch(
        EngineContext context,
        ColumnAuthorization.ResolvedColumn column,
        string? searchText,
        int take,
        QueryLimits limits,
        CancellationToken cancellationToken)
    {
        var connectionString = SsasConnectionStringFactory.Build(context.Server, context.Catalog, limits.QueryTimeoutSeconds);
        // Request one extra row so HasMore can be reported without a second round trip.
        var dax = MemberSearchDaxBuilder.Build(column.TableName, column.ColumnName, column.DataType, searchText, take + 1);

        using var connection = new AdomdConnection(connectionString);
        connection.Open();
        cancellationToken.ThrowIfCancellationRequested();

        using var command = new AdomdCommand(dax, connection)
        {
            CommandTimeout = limits.QueryTimeoutSeconds
        };

        using var registration = cancellationToken.Register(SafeCancel, command);

        using var reader = command.ExecuteReader();

        var members = new List<MemberValue>(Math.Min(take, 256));
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (members.Count >= take)
            {
                // The extra requested row proves more members exist beyond this page.
                return new MemberSearchResult(members, true);
            }

            if (reader.IsDBNull(0))
            {
                // VALUES() can include a blank member for unmatched rows; the DAX predicate
                // already excludes it via NOT ISBLANK(...), but guard defensively here too.
                continue;
            }

            var raw = reader.GetValue(0);
            members.Add(new MemberValue(MemberKeyFormatter.ToKey(raw, column.DataType), MemberKeyFormatter.ToCaption(raw, column.DataType)));
        }

        return new MemberSearchResult(members, false);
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
