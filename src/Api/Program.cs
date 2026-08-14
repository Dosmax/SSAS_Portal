using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SsasStudio.Api.Correlation;
using SsasStudio.Api.Diagnostics;
using SsasStudio.Api.ErrorHandling;
using SsasStudio.Api.Identity;
using SsasStudio.Api.Queries;
using SsasStudio.Domain.Connections;
using SsasStudio.Domain.Diagnostics;
using SsasStudio.Domain.Export;
using SsasStudio.Domain.Identity;
using SsasStudio.Domain.Metadata;
using SsasStudio.Domain.Persistence;
using SsasStudio.Domain.Query;
using SsasStudio.Infrastructure.Sql.Persistence;
using SsasStudio.Infrastructure.Ssas.Configuration;
using SsasStudio.Infrastructure.Ssas.Connections;
using SsasStudio.Infrastructure.Ssas.Dax;
using SsasStudio.Infrastructure.Ssas.Diagnostics;
using SsasStudio.Infrastructure.Ssas.Metadata;
using SsasStudio.Infrastructure.Ssas.Query;

var builder = WebApplication.CreateBuilder(args);

// Windows Integrated Authentication (Negotiate/Kerberos where the environment supports
// delegation, NTLM otherwise). See docs/architecture/SECURITY.md "Identity decision" and
// TASK-0001 for the infrastructure prerequisites this depends on.
//
// Negotiate relies on a per-connection handshake (IConnectionItemsFeature) that only a
// real Kestrel connection provides; it throws on the in-memory TestServer used by
// WebApplicationFactory. The "Testing" environment (set by
// tests/Api.IntegrationTests/CustomWebApplicationFactory.cs) therefore registers its own
// deterministic authentication scheme instead of Negotiate. This is a well-known
// ASP.NET Core + Negotiate testing limitation, not a shortcut around real auth: no
// production code path skips Negotiate.
if (!builder.Environment.IsEnvironment("Testing"))
{
    builder.Services
        .AddAuthentication(NegotiateDefaults.AuthenticationScheme)
        .AddNegotiate();
}

builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = options.DefaultPolicy;
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICorrelationIdAccessor, CorrelationIdAccessor>();
builder.Services.AddScoped<ICallerIdentityAccessor, HttpCallerIdentityAccessor>();

builder.Services.Configure<SsasConnectionOptions>(
    builder.Configuration.GetSection(SsasConnectionOptions.SectionName));
builder.Services.Configure<QueryLimits>(
    builder.Configuration.GetSection(QueryLimits.SectionName));
builder.Services.Configure<SqlPersistenceOptions>(
    builder.Configuration.GetSection(SqlPersistenceOptions.SectionName));

builder.Services.AddSingleton<IConnectionCatalog, ConfigurationConnectionCatalog>();
// TASK-0032: the security-scoped metadata cache QueryLimits.MetadataCacheMinutes always
// described and nothing implemented. The real reader is registered under its own type and
// the cache decorates it, so every consumer -- GET /metadata, validation, query planning,
// member browsing and export -- goes through one cache rather than each remembering to.
// The store is a singleton -- it has to outlive the scoped reader it decorates, which is the
// whole point -- and bounds itself by DISTINCT principal/catalog pairs.
builder.Services.AddSingleton<MetadataSnapshotStore>();
builder.Services.AddScoped<AdomdSsasMetadataService>();
builder.Services.AddScoped<ISsasMetadataService>(sp => new CachingSsasMetadataService(
    sp.GetRequiredService<AdomdSsasMetadataService>(),
    sp.GetRequiredService<MetadataSnapshotStore>(),
    sp.GetRequiredService<IOptions<QueryLimits>>(),
    sp.GetRequiredService<ILogger<CachingSsasMetadataService>>()));
builder.Services.AddScoped<ISsasReferenceQueryService, AdomdReferenceQueryService>();

// Query engine and crosstab pipeline (TASK-0003): validator + compiler + executor +
// transformer, in that order, per docs/architecture/BACKEND.md "Query orchestration".
// IAnalysisValidator is pure/adapter-neutral (Domain); IDaxCompiler/ISsasQueryExecutor/
// IQueryResultTransformer are SSAS/DAX-specific (Infrastructure.Ssas).
builder.Services.AddScoped<IAnalysisValidator, AnalysisValidator>();
builder.Services.AddScoped<IDaxCompiler, SsasDaxCompiler>();
builder.Services.AddScoped<ISsasQueryExecutor, AdomdQueryExecutor>();
builder.Services.AddScoped<IQueryResultTransformer, SsasQueryResultTransformer>();
builder.Services.AddSingleton<IQueryCancellationRegistry, QueryCancellationRegistry>();
builder.Services.AddSingleton<IQueryConcurrencyLimiter, QueryConcurrencyLimiter>();
builder.Services.AddScoped<IMemberSearchService, AdomdMemberSearchService>();

// Save/open/rename/duplicate/delete with ETag (TASK-0014, docs/project/TECH_STACK.md
// "Persistence | SQL Server"). The "Testing" environment registers its own
// InMemory-backed SavedAnalysisDbContext instead of this real SqlServer registration
// (see tests/Api.IntegrationTests/CustomWebApplicationFactory.cs), the same pattern
// already used above for Negotiate vs. the deterministic test auth scheme.
if (!builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddDbContext<SavedAnalysisDbContext>((serviceProvider, options) =>
    {
        var sqlOptions = serviceProvider.GetRequiredService<IOptions<SqlPersistenceOptions>>().Value;
        options.UseSqlServer(sqlOptions.ConnectionString);
    });
}

builder.Services.AddScoped<ISavedAnalysisService, EfSavedAnalysisService>();

// CSV/XLSX exports (TASK-0015, AC-13). Generation re-runs the same validator/compiler/
// executor/transformer pipeline POST /queries uses (see ExportsController), so no new
// SSAS-touching service is registered here. The "Testing" environment registers its own
// InMemory-backed ExportJobDbContext instead of this real SqlServer registration, the
// same pattern already used above for SavedAnalysisDbContext.
if (!builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddDbContext<ExportJobDbContext>((serviceProvider, options) =>
    {
        var sqlOptions = serviceProvider.GetRequiredService<IOptions<SqlPersistenceOptions>>().Value;
        options.UseSqlServer(sqlOptions.ConnectionString);
    });
}

builder.Services.AddScoped<ICsvExportGenerator, CsvExportGenerator>();
builder.Services.AddScoped<IXlsxExportGenerator, XlsxExportGenerator>();
builder.Services.AddScoped<IExportJobService, EfExportJobService>();

builder.Services.AddExceptionHandler<SsasExceptionHandler>();
builder.Services.AddProblemDetails();

builder.Services.AddControllers();
builder.Services.AddOpenApi();

builder.Services.AddCors(options =>
{
    options.AddPolicy("DevFrontend", policy =>
    {
        policy
            .WithOrigins("http://localhost:5173", "http://127.0.0.1:5173")
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

var app = builder.Build();

app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.UseCors("DevFrontend");
}

app.UseMiddleware<CorrelationIdMiddleware>();

// TASK-0033: times serialization and the response write, which no timer inside the action can
// see -- the action returns an object and ASP.NET serializes it afterwards. Only /queries and
// /exports are measured; everything else passes straight through.
app.UseMiddleware<ResponseWriteTimingMiddleware>();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

// Exposed for WebApplicationFactory-based integration tests.
public partial class Program;
