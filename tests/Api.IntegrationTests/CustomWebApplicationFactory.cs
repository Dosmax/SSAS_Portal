using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SsasStudio.Domain.Connections;
using SsasStudio.Domain.Diagnostics;
using SsasStudio.Domain.Export;
using SsasStudio.Domain.Identity;
using SsasStudio.Domain.Metadata;
using SsasStudio.Domain.Persistence;
using SsasStudio.Domain.Query;
using SsasStudio.Infrastructure.Sql.Persistence;

namespace SsasStudio.Api.IntegrationTests;

// Boots the real Api host/pipeline (routing, DI, exception handling, controllers) but
// replaces the SSAS-backed services with fakes and Negotiate with a deterministic test
// authentication handler. Set Authenticated=false to exercise the real default
// authorization/challenge behavior for an unauthenticated caller (see
// TestUnauthenticatedHandler and the "Testing" environment check in Program.cs).
public class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    public const string SchemeName = "Test";

    public bool Authenticated { get; set; } = true;

    // Configurable so tests can simulate a second, distinct caller identity against the
    // SAME running host (e.g. AnalysesControllerTests' IDOR/ownership checks) by creating
    // a second CustomWebApplicationFactory instance with a different CallerName. Two
    // factory instances get two separate InMemory SavedAnalyses databases (see
    // ConfigureWebHost below), so a genuine cross-instance ownership test additionally
    // needs both factories to share one database name -- see
    // AnalysesControllerTests.TwoCallerFactories for the pattern used.
    public string CallerName { get; set; } = @"TESTHOST\test-user";

    // Each factory instance gets its own InMemory SavedAnalyses database by default, kept
    // isolated across factories that do not explicitly opt into a shared name (see
    // SharedSavedAnalysesDatabaseName). Every request from this factory's clients reuses
    // the same one, so state persists across a scenario's several calls (save, then
    // open, then update, ...) exactly like a real database connection would.
    public string SharedSavedAnalysesDatabaseName { get; set; } = Guid.NewGuid().ToString();

    // Optional per-test override of QueryLimits.MaxSavedAnalysesPerOwner (TASK-0014
    // independent review finding 2), so a dedicated test can exercise the per-owner
    // saved-analysis cap without needing to actually create the real default (200) rows.
    // Null (the default) leaves the configured/default limit untouched.
    public int? MaxSavedAnalysesPerOwnerOverride { get; set; }

    // Each factory instance gets its own InMemory ExportJobs database by default, same
    // pattern as SharedSavedAnalysesDatabaseName above (TASK-0015).
    public string SharedExportJobsDatabaseName { get; set; } = Guid.NewGuid().ToString();

    // Optional per-test override of QueryLimits.MaxExportsPerOwner (TASK-0015), so a
    // dedicated test can exercise the per-owner export cap without needing to actually
    // create the real default (50) rows. Null (the default) leaves the configured/default
    // limit untouched.
    public int? MaxExportsPerOwnerOverride { get; set; }

    // TASK-0016 hardening additions below: optional per-test overrides/replacements so
    // availability-control tests (timeout, in-flight cancellation, concurrency limit,
    // SSAS/persistence failure) don't need a real ADOMD/SQL Server round trip to exercise
    // genuinely time-dependent or failure-path behavior.

    /// <summary>Optional per-test override of QueryLimits.QueryTimeoutSeconds, so a
    /// dedicated test can force a real CancelAfter-driven timeout quickly instead of
    /// waiting out the real default (60s).</summary>
    public int? QueryTimeoutSecondsOverride { get; set; }

    /// <summary>Optional per-test override of QueryLimits.MaxConcurrentInteractiveQueriesPerUser.</summary>
    public int? MaxConcurrentInteractiveQueriesPerUserOverride { get; set; }

    /// <summary>Optional replacement for the registered ISsasQueryExecutor (default:
    /// FakeSsasQueryExecutor). Set before CreateClient() -- e.g. to SlowSsasQueryExecutor
    /// (genuine in-flight timeout/cancellation) or ThrowingSsasQueryExecutor (SSAS
    /// unavailable).</summary>
    public ISsasQueryExecutor? SsasQueryExecutorOverride { get; set; }

    /// <summary>Optional replacement for the registered ISavedAnalysisService (default:
    /// the real EfSavedAnalysisService over the InMemory provider). Set before
    /// CreateClient() -- e.g. to ThrowingSavedAnalysisService to simulate a broken SQL
    /// persistence layer.</summary>
    public ISavedAnalysisService? SavedAnalysisServiceOverride { get; set; }

    /// <summary>Optional replacement for the registered IExportJobService (default: the
    /// real EfExportJobService over the InMemory provider). Set before CreateClient() --
    /// e.g. to ThrowingExportJobService to simulate a broken SQL persistence layer.</summary>
    public IExportJobService? ExportJobServiceOverride { get; set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IConnectionCatalog>();
            services.AddSingleton<IConnectionCatalog, FakeConnectionCatalog>();

            services.RemoveAll<ISsasMetadataService>();
            services.AddScoped<ISsasMetadataService, FakeMetadataService>();

            services.RemoveAll<ISsasReferenceQueryService>();
            services.AddScoped<ISsasReferenceQueryService, FakeReferenceQueryService>();

            // Real IAnalysisValidator/IDaxCompiler/IQueryResultTransformer (registered by
            // Program.cs) stay as-is: none of them touch ADOMD. Only the one SSAS-touching
            // boundary, ISsasQueryExecutor, is faked here.
            services.RemoveAll<ISsasQueryExecutor>();
            services.AddScoped<ISsasQueryExecutor>(_ => SsasQueryExecutorOverride ?? new FakeSsasQueryExecutor());

            services.RemoveAll<IMemberSearchService>();
            services.AddScoped<IMemberSearchService, FakeMemberSearchService>();

            // The real HttpCallerIdentityAccessor only reads a WindowsIdentity, which
            // TestAuthHandler deliberately does not provide (see its own doc comment) --
            // replaced here so CallerName actually reaches AnalysesController's ownerId
            // scoping. See TestCallerIdentityAccessor's doc comment for the full "why".
            services.RemoveAll<ICallerIdentityAccessor>();
            services.AddScoped<ICallerIdentityAccessor, TestCallerIdentityAccessor>();

            // Program.cs skips registering SavedAnalysisDbContext entirely in the
            // "Testing" environment (it would otherwise try to open a real SqlServer
            // connection). Register a real EF Core InMemory-backed one instead; the real
            // ISavedAnalysisService (EfSavedAnalysisService, registered unconditionally by
            // Program.cs) is exercised as-is -- only the database provider is a test
            // double, same pattern as tests/Sql.IntegrationTests.
            services.AddDbContext<SavedAnalysisDbContext>(options =>
                options.UseInMemoryDatabase(SharedSavedAnalysesDatabaseName));

            // Same pattern for CSV/XLSX exports (TASK-0015): Program.cs skips registering
            // ExportJobDbContext entirely in the "Testing" environment; register a real EF
            // Core InMemory-backed one here instead so the real IExportJobService
            // (EfExportJobService) is exercised as-is.
            services.AddDbContext<ExportJobDbContext>(options =>
                options.UseInMemoryDatabase(SharedExportJobsDatabaseName));

            if (MaxSavedAnalysesPerOwnerOverride is { } maxSavedAnalysesPerOwner)
            {
                services.PostConfigure<QueryLimits>(o => o.MaxSavedAnalysesPerOwner = maxSavedAnalysesPerOwner);
            }

            if (MaxExportsPerOwnerOverride is { } maxExportsPerOwner)
            {
                services.PostConfigure<QueryLimits>(o => o.MaxExportsPerOwner = maxExportsPerOwner);
            }

            if (QueryTimeoutSecondsOverride is { } queryTimeoutSeconds)
            {
                services.PostConfigure<QueryLimits>(o => o.QueryTimeoutSeconds = queryTimeoutSeconds);
            }

            if (MaxConcurrentInteractiveQueriesPerUserOverride is { } maxConcurrentInteractiveQueriesPerUser)
            {
                services.PostConfigure<QueryLimits>(o => o.MaxConcurrentInteractiveQueriesPerUser = maxConcurrentInteractiveQueriesPerUser);
            }

            // Program.cs registers the real EfSavedAnalysisService/EfExportJobService
            // unconditionally (only their DbContext provider differs between "Testing" and
            // production, see above); only replace the service itself when a test
            // explicitly opts in (e.g. ThrowingSavedAnalysisService/ThrowingExportJobService
            // to simulate a broken SQL persistence layer without a real SQL Server).
            if (SavedAnalysisServiceOverride is { } savedAnalysisServiceOverride)
            {
                services.RemoveAll<ISavedAnalysisService>();
                services.AddScoped<ISavedAnalysisService>(_ => savedAnalysisServiceOverride);
            }

            if (ExportJobServiceOverride is { } exportJobServiceOverride)
            {
                services.RemoveAll<IExportJobService>();
                services.AddScoped<IExportJobService>(_ => exportJobServiceOverride);
            }

            var authenticationBuilder = services.AddAuthentication(SchemeName);

            if (Authenticated)
            {
                authenticationBuilder.AddScheme<TestAuthSchemeOptions, TestAuthHandler>(SchemeName, options => options.UserName = CallerName);
            }
            else
            {
                authenticationBuilder.AddScheme<AuthenticationSchemeOptions, TestUnauthenticatedHandler>(SchemeName, _ => { });
            }
        });
    }
}
