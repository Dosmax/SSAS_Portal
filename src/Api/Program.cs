using System.IO.Compression;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.AspNetCore.ResponseCompression;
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

// Response compression (TASK-0035, approved off the back of TASK-0033's profile).
//
// The crosstab payload is extremely repetitive JSON. Measured over HTTP on the 19,085-row
// baseline: 13,621,003 bytes go out as 348,326 with Brotli and 632,023 with gzip. Nothing
// about the content changes -- the client decompresses to a byte-identical payload, proved by
// an equivalence gate -- so no DTO, contract or frontend change is involved.
//
// Be clear about what is proven: the SIZE reduction is measured, the BENEFIT is not. Every
// measurement available here is loopback, where 13 MB already transfers in 15 ms and
// compression can only cost. The case for it is a real link -- LAN, VPN, home connection --
// which this machine has no way to measure over.
//
// MIME types are an explicit allow-list rather than ResponseCompressionDefaults.MimeTypes,
// because what must NOT be compressed matters more here than what must:
//   - application/problem+json is deliberately absent. Error bodies are the one place where a
//     compressed-size side channel could say something an attacker does not already know, and
//     they are small enough that compression would buy nothing anyway.
//   - XLSX exports are absent. The format is a ZIP container; recompressing it spends CPU to
//     save nothing.
//   - text/csv IS included: a large, highly repetitive text export, the same shape of win as
//     the JSON, and not a category the PO's exclusions cover.
builder.Services.AddResponseCompression(options =>
{
    // Compression over TLS is off by default in ASP.NET Core because of BREACH/CRIME. That
    // attack needs a response that mixes attacker-chosen text with a secret, plus the ability
    // to watch sizes across many requests. Leaving this false would make the feature inert in
    // production, where every deployment is HTTPS -- the only place it was approved to help.
    //
    // It is enabled because TWO INVARIANTS hold, and it stops being safe if either stops:
    //
    //   1. NO SECRET IN ANY COMPRESSED BODY. Authentication is Negotiate, so no bearer or
    //      session token is ever serialized. There is no anti-forgery token in a JSON body.
    //      The metadata contract's physicalKey is an HMAC digest disclosed in full to the
    //      caller it belongs to -- not a secret FROM that caller -- and the signing key itself
    //      never leaves PhysicalKeyProtector. A caller only ever receives their own
    //      SSAS-authorized rows. Adding any secret to a response body invalidates this.
    //
    //   2. NO CROSS-ORIGIN PATH TO THE ONE REFLECTION POINT. QueryResult echoes the caller's
    //      X-Correlation-Id -- attacker-chosen text inside a compressed body, which is
    //      structurally the shape BREACH needs. Sending a custom header cross-origin requires
    //      a CORS preflight, and CORS is registered ONLY under IsDevelopment() below;
    //      production registers no policy, so a browser cannot make that request with the
    //      user's credentials. Widening CORS means revisiting this decision, not just that
    //      one.
    //
    // Security review established both. See TASK-0035, and the tests that hold invariant 2 in
    // ResponseCompressionTests.
    options.EnableForHttps = true;

    options.MimeTypes = new[] { "application/json", "text/json", "text/csv" };

    // Brotli first, so a browser gets it; gzip for anything that does not send "br" -- curl,
    // PowerShell, an older proxy. A client that sends no Accept-Encoding, or asks for
    // identity, gets identity; the middleware honors that and does not compress.
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
});

// These two levels are NOT the same tier, and that asymmetry is measured rather than tidy.
//
// The obvious configuration -- CompressionLevel.Fastest for both -- makes Brotli WORSE than
// gzip: 1,194,895 bytes against gzip's 632,022 on the same payload. .NET maps Brotli's Fastest
// to quality 1, and quality 1 is hurt badly by the flush boundaries that streaming a response
// necessarily produces. Compressed in one shot the same payload is 383,304 bytes at that
// level, so an isolated codec benchmark predicts none of this. Only measuring over HTTP does.
//
//   over HTTP        gzip Fastest  632,022   brotli Fastest  1,194,895
//                    brotli Optimal  348,327
//   in one shot      gzip Fastest  619,955   brotli Fastest    383,304
//
// Brotli's Optimal is quality 4, not the quality 11 that "optimal" suggests and that
// SmallestSize actually selects -- 7.4 SECONDS for this payload, which would be indefensible.
// Quality 4 costs about 29 ms and survives streaming, so Brotli runs there and gzip stays at
// its fastest level, where it already gives 22x for about 7 ms.
//
// Against the request as a whole, none of this is expensive: five warm runs put server CPU at
// 1,722-1,788 ms per request whether the response is compressed or not. The codec cost is
// below that measurement's own noise.
builder.Services.Configure<BrotliCompressionProviderOptions>(
    options => options.Level = CompressionLevel.Optimal);
builder.Services.Configure<GzipCompressionProviderOptions>(
    options => options.Level = CompressionLevel.Fastest);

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

// Deliberately INSIDE the timing middleware. Order decides what gets counted: the timer
// installs its counting stream first, compression wraps that counter, so the bytes recorded
// are the ones that actually go on the wire and the measured serialize-and-write duration
// includes the compression CPU. Registering it the other way round would report the
// uncompressed size and hide the cost -- both of them the wrong number.
app.UseResponseCompression();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

// Exposed for WebApplicationFactory-based integration tests.
public partial class Program;
