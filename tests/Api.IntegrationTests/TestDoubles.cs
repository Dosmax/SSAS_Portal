using SsasStudio.Domain.Connections;
using SsasStudio.Domain.Diagnostics;
using SsasStudio.Domain.Identity;
using SsasStudio.Domain.Metadata;
using SsasStudio.Domain.Query;

namespace SsasStudio.Api.IntegrationTests;

// API-layer tests must not depend on a live SSAS instance; they verify routing,
// authorization, and error-contract plumbing only. Real ADOMD behavior is proven in
// SsasStudio.Ssas.IntegrationTests against the actual local instance.
internal sealed class FakeConnectionCatalog : IConnectionCatalog
{
    public static readonly ConnectionProfile Known = new(
        "known-connection", "Known Test Connection", "localhost", "TestCatalog", "WindowsIntegrated");

    // A second authorized connection, resolvable via FindById only (deliberately NOT
    // included in GetAuthorizedConnections(), which several existing tests --
    // ModelsAndConnectionsEndpointTests.GetConnections_Authenticated_ReturnsAuthorizedCatalogOnly
    // -- assert returns exactly one entry). Exists so AnalysesControllerTests can prove an
    // Update that changes ModelId to a genuinely different, still-authorized connection is
    // persisted correctly (TASK-0014 independent review finding 1).
    public static readonly ConnectionProfile KnownSecondary = new(
        "known-connection-2", "Known Test Connection 2", "localhost", "TestCatalog2", "WindowsIntegrated");

    public IReadOnlyList<ConnectionProfile> GetAuthorizedConnections() => new[] { Known };

    public ConnectionProfile? FindById(string connectionId)
    {
        if (string.Equals(connectionId, Known.Id, StringComparison.OrdinalIgnoreCase)) return Known;
        if (string.Equals(connectionId, KnownSecondary.Id, StringComparison.OrdinalIgnoreCase)) return KnownSecondary;
        return null;
    }
}

internal sealed class FakeMetadataService : ISsasMetadataService
{
    /// <summary>
    /// The hidden column that "Category" sorts by. Named distinctively so a test can assert
    /// it appears nowhere in the response body, whatever shape a regression might take.
    /// </summary>
    public const string HiddenSortTarget = "Category Sort Order";

    public Task<ModelMetadata> GetMetadataAsync(EngineContext context, CancellationToken cancellationToken) =>
        Task.FromResult(BuildSnapshot(context.ConnectionId));

    /// <summary>
    /// Exposed so a test can compare the internal snapshot against the serialized response
    /// without going through DI, and see for itself that the fixture had something to leak.
    /// </summary>
    public static ModelMetadata BuildSnapshot(string modelId)
    {
        var metadata = new ModelMetadata(
            modelId,
            "TestCube",
            new List<TableMetadata>
            {
                new(
                    "Product",
                    true,
                    new List<ColumnMetadata>
                    {
                        new("Name", "string", true),
                        // TASK-0021: a visible column whose model-defined sort target is the
                        // hidden one below -- the real corporate shape (measured: all 35
                        // visible columns that declare a sort column point at a hidden
                        // target). Set here so the metadata-boundary test has something that
                        // would actually leak if the response mapper regressed.
                        new("Category", "string", true, SortByColumnName: HiddenSortTarget),
                        new(HiddenSortTarget, "string", false)
                    },
                    new List<MeasureMetadata> { new("Total Sales", true, "decimal", "$#,0.00") },
                    // Gap 3 (code-reviewer, test-coverage): a non-empty hierarchy/level, so at
                    // least one Api.IntegrationTests test exercises ModelMetadata's Hierarchies
                    // serialization at the actual HTTP/JSON layer (not just domain-level tests).
                    new List<HierarchyMetadata>
                    {
                        new(
                            "Category Hierarchy",
                            true,
                            new List<LevelMetadata>
                            {
                                new("Category", true, 0, "Category", "string"),
                                // TASK-0023: a VISIBLE level over a HIDDEN column -- 19 of 86
                                // levels on the corporate model look like this, and browsing
                                // them is the case the level identifier exists to serve.
                                new("Sort Order", true, 1, HiddenSortTarget, "string")
                            }),
                        // Hidden hierarchy: reachable by neither its levels nor its name.
                        new(
                            "Hidden Hierarchy",
                            false,
                            new List<LevelMetadata> { new("Category", true, 0, "Category", "string") })
                    })
            },
            DateTimeOffset.UtcNow);

        return metadata;
    }
}

// API-layer query-pipeline tests use the real IAnalysisValidator/IDaxCompiler/
// IQueryResultTransformer (they never touch ADOMD) and only fake the one SSAS-touching
// boundary, ISsasQueryExecutor, so these tests genuinely exercise the validator+compiler+
// controller+transformer contract offline (docs: "API-layer tests must not depend on a
// live SSAS instance"). Builds a generic, plan-shaped single row: every RowGroupBy/
// ColumnGroupBy/total-flag column gets a placeholder value, every measure gets a typed
// placeholder value, so this works for any ValidatedAnalysis the test sends rather than
// one hard-coded query shape.
internal sealed class FakeSsasQueryExecutor : ISsasQueryExecutor
{
    public Task<RawQueryResult> ExecuteAsync(EngineContext context, QueryPlan plan, QueryLimits limits, CancellationToken cancellationToken) =>
        Task.FromResult(TestExecutorSupport.PlaceholderRawResult(plan));
}

// Shared placeholder-row logic used by every ISsasQueryExecutor test double in this
// project, so the several "controllable" fakes below (slow/throwing) stay a real,
// plan-shaped result once they DO succeed, instead of duplicating FakeSsasQueryExecutor's
// per-column-role logic.
internal static class TestExecutorSupport
{
    public static RawQueryResult PlaceholderRawResult(QueryPlan plan)
    {
        var columnNames = plan.OutputColumns.Select(c => c.ReaderName).ToList();
        var row = plan.OutputColumns.Select(PlaceholderValue).ToList();
        return new RawQueryResult(columnNames, new List<IReadOnlyList<object?>> { row }, false, TimeSpan.FromMilliseconds(1));
    }

    private static object? PlaceholderValue(QueryPlanColumn column) => column.Role switch
    {
        QueryPlanColumnRole.RowTotalFlag or QueryPlanColumnRole.ColumnTotalFlag => false,
        QueryPlanColumnRole.Measure => column.DataType switch
        {
            "int64" => 42L,
            "double" => 42.5,
            "decimal" => 42.5m,
            "boolean" => true,
            "datetime" => new DateTime(2024, 1, 1),
            _ => "42"
        },
        _ => "Sample"
    };
}

// Blocks inside ExecuteAsync until either Release() is called (simulating a query that
// eventually completes normally) or the supplied cancellationToken is cancelled --
// exactly the two ways a real ADOMD call can end (docs/architecture/BACKEND.md "Use
// short-lived ADOMD connections"). Used to prove genuine in-flight timeout/cancellation
// (QueriesControllerTests), not just that the cancel endpoint returns 202 regardless of
// whether anything was actually running. StartedCount lets a test wait for N genuinely
// concurrent ExecuteAsync calls to be blocked before asserting on an (N+1)th request.
internal sealed class SlowSsasQueryExecutor : ISsasQueryExecutor
{
    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _startedCount;

    public int StartedCount => Volatile.Read(ref _startedCount);

    public void Release() => _gate.TrySetResult();

    public async Task<RawQueryResult> ExecuteAsync(EngineContext context, QueryPlan plan, QueryLimits limits, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _startedCount);
        try
        {
            using (cancellationToken.Register(static state => ((TaskCompletionSource)state!).TrySetCanceled(), _gate))
            {
                await _gate.Task.ConfigureAwait(false);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _startedCount);
        }

        return TestExecutorSupport.PlaceholderRawResult(plan);
    }
}

// Stands in for the one SSAS-touching boundary already having classified a real ADOMD
// failure into a stable SsasOperationException (mirrors what AdomdQueryExecutor +
// SsasErrorClassifier actually do -- see AdomdQueryExecutorProofTests/
// SsasErrorClassifierTests for the real-classification proof). Used to prove the API
// layer converts this into a clean SSAS_UNAVAILABLE Problem Details response, never a raw
// exception message or stack trace.
internal sealed class ThrowingSsasQueryExecutor : ISsasQueryExecutor
{
    private readonly SsasOperationException _exception;

    public ThrowingSsasQueryExecutor(SsasOperationException exception)
    {
        _exception = exception;
    }

    public Task<RawQueryResult> ExecuteAsync(EngineContext context, QueryPlan plan, QueryLimits limits, CancellationToken cancellationToken) =>
        throw _exception;
}

// Deterministic in-memory member search fake: returns up to `take` values from a small
// fixed catalog keyed by table::column, filtered by a simple case-insensitive substring
// match on searchText (mirroring, not exercising, the real CONTAINSSTRING/TOPN DAX shape
// proven separately in SsasStudio.Ssas.IntegrationTests.MemberSearchDaxBuilderTests).
internal sealed class FakeMemberSearchService : IMemberSearchService
{
    private static readonly Dictionary<string, string[]> Catalog = new(StringComparer.Ordinal)
    {
        ["Product::Category"] = new[] { "Bikes", "Components", "Clothing", "Accessories" },
        // Keyed by the column a level resolves TO, which is how the controller reaches it.
        ["Product::Category Sort Order"] = new[] { "10", "20" }
    };

    public Task<MemberSearchResult> SearchAsync(
        EngineContext context,
        ColumnAuthorization.ResolvedColumn column,
        string? searchText,
        int take,
        QueryLimits limits,
        CancellationToken cancellationToken)
    {
        var key = $"{column.TableName}::{column.ColumnName}";
        var values = Catalog.TryGetValue(key, out var found) ? found : Array.Empty<string>();

        var filtered = string.IsNullOrEmpty(searchText)
            ? values
            : values.Where(v => v.Contains(searchText, StringComparison.OrdinalIgnoreCase)).ToArray();

        var members = filtered.Take(take).Select(v => new MemberValue(v, v)).ToList();
        var hasMore = filtered.Length > take;

        return Task.FromResult(new MemberSearchResult(members, hasMore));
    }
}

internal sealed class FakeReferenceQueryService : ISsasReferenceQueryService
{
    public Task<ReferenceQueryResult> ExecuteReferenceQueryAsync(EngineContext context, CancellationToken cancellationToken)
    {
        var result = new ReferenceQueryResult(
            new List<string> { "Category", "Sales" },
            new List<IReadOnlyList<object?>> { new object?[] { "Bikes", 1000m } },
            TimeSpan.FromMilliseconds(5));

        return Task.FromResult(result);
    }
}

// Simulates a broken SQL persistence layer (e.g. an unreachable SQL Server, mirroring the
// real EfSavedAnalysisService's own possible failure mode -- see docs/architecture/
// BACKEND.md) without needing an actual reachable/unreachable SQL Server instance in this
// sandbox (docs/STATE.md: "no real SQL Server instance has actually been
// provisioned/verified anywhere for this project"). Every method throws a raw exception
// carrying deliberately sensitive-looking text, so a passing test proves
// SsasExceptionHandler's generic UNEXPECTED_ERROR fallback never forwards it to the
// caller, regardless of what the underlying persistence exception's message contains.
internal sealed class ThrowingSavedAnalysisService : SsasStudio.Domain.Persistence.ISavedAnalysisService
{
    public const string SecretLookingMessage = "Simulated SQL failure: Server=sql.internal;Password=should-never-leak";

    public Task<IReadOnlyList<SsasStudio.Domain.Persistence.SavedAnalysisSummary>> ListAsync(string ownerId, CancellationToken cancellationToken) =>
        throw new InvalidOperationException(SecretLookingMessage);

    public Task<SsasStudio.Domain.Persistence.SavedAnalysisDetail?> GetAsync(string ownerId, Guid id, CancellationToken cancellationToken) =>
        throw new InvalidOperationException(SecretLookingMessage);

    public Task<int> CountAsync(string ownerId, CancellationToken cancellationToken) =>
        throw new InvalidOperationException(SecretLookingMessage);

    public Task<SsasStudio.Domain.Persistence.SavedAnalysisDetail> CreateAsync(
        string ownerId, string name, string modelId, int schemaVersion, string definitionJson, CancellationToken cancellationToken) =>
        throw new InvalidOperationException(SecretLookingMessage);

    public Task<SsasStudio.Domain.Persistence.SavedAnalysisUpdateResult> UpdateAsync(
        string ownerId, Guid id, string name, string modelId, int schemaVersion, string definitionJson, string ifMatchETag, CancellationToken cancellationToken) =>
        throw new InvalidOperationException(SecretLookingMessage);

    public Task<SsasStudio.Domain.Persistence.SavedAnalysisDetail?> DuplicateAsync(string ownerId, Guid id, string newName, CancellationToken cancellationToken) =>
        throw new InvalidOperationException(SecretLookingMessage);

    public Task<SsasStudio.Domain.Persistence.SavedAnalysisDeleteResult> DeleteAsync(string ownerId, Guid id, string? ifMatchETag, CancellationToken cancellationToken) =>
        throw new InvalidOperationException(SecretLookingMessage);
}

// Same rationale as ThrowingSavedAnalysisService, for the export-job persistence path.
internal sealed class ThrowingExportJobService : SsasStudio.Domain.Export.IExportJobService
{
    public const string SecretLookingMessage = "Simulated SQL failure: Server=sql.internal;Password=should-never-leak";

    public Task<int> CountActiveAsync(string ownerId, CancellationToken cancellationToken) =>
        throw new InvalidOperationException(SecretLookingMessage);

    public Task<SsasStudio.Domain.Export.ExportJobRecord> CreateAsync(
        string ownerId, string name, SsasStudio.Domain.Export.ExportFormat format, string modelId, byte[] content, string contentType, DateTimeOffset expiresAtUtc, CancellationToken cancellationToken) =>
        throw new InvalidOperationException(SecretLookingMessage);

    public Task<SsasStudio.Domain.Export.ExportJobStatus?> GetStatusAsync(string ownerId, Guid id, CancellationToken cancellationToken) =>
        throw new InvalidOperationException(SecretLookingMessage);

    public Task<SsasStudio.Domain.Export.ExportJobRecord?> GetForDownloadAsync(string ownerId, Guid id, CancellationToken cancellationToken) =>
        throw new InvalidOperationException(SecretLookingMessage);
}
