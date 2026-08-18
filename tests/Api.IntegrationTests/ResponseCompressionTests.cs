using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.RegularExpressions;
using SsasStudio.Domain.Diagnostics;
using SsasStudio.Domain.Export;
using SsasStudio.Domain.Query;

namespace SsasStudio.Api.IntegrationTests;

/// <summary>
/// TASK-0035. Compression is the one change in this codebase that alters the BYTES a client
/// receives without being allowed to alter the RESULT, so these tests are written around that
/// distinction: what must be negotiated, what must never be compressed, and -- most
/// importantly -- that the payload the caller ends up with is unchanged.
///
/// The client here deliberately does NOT use automatic decompression. HttpClient would happily
/// hand back the decompressed body and every assertion would pass whether or not the
/// middleware did anything at all.
/// </summary>
public sealed class ResponseCompressionTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public ResponseCompressionTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private static QueryRequest ValidRequest() => new(
        1,
        new AnalysisDefinition(
            1,
            FakeConnectionCatalog.Known.Id,
            "ssas-tabular-dax",
            new List<AxisItem> { new("column::Product::Category", "without-details") },
            Array.Empty<AxisItem>(),
            new List<AxisItem> { new("measure::Product::Total Sales", "without-details") },
            Array.Empty<FilterAxisItem>(),
            new TotalsFlags(false, false, false),
            new SuppressionFlags(true, true, false, false)),
        "interactive",
        "en-CA");

    private static async Task<(HttpResponseMessage Response, byte[] Wire)> PostAsync(
        HttpClient client, object body, string? acceptEncoding)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/queries")
        {
            Content = JsonContent.Create(body),
        };
        // Sending no header at all is a distinct case from sending "identity", and both have
        // to end up uncompressed.
        if (acceptEncoding is not null)
        {
            request.Headers.TryAddWithoutValidation("Accept-Encoding", acceptEncoding);
        }

        var response = await client.SendAsync(request);
        return (response, await response.Content.ReadAsByteArrayAsync());
    }

    private static byte[] Decompress(byte[] wire, string encoding)
    {
        using var source = new MemoryStream(wire);
        using var output = new MemoryStream();
        switch (encoding)
        {
            case "br":
                using (var brotli = new BrotliStream(source, CompressionMode.Decompress))
                {
                    brotli.CopyTo(output);
                }

                break;
            case "gzip":
                using (var gzip = new GZipStream(source, CompressionMode.Decompress))
                {
                    gzip.CopyTo(output);
                }

                break;
            default:
                return wire;
        }

        return output.ToArray();
    }

    /// <summary>
    /// Blanks the two fields that legitimately differ between any two requests, and only
    /// those two. Everything else -- every cell, caption, flag and semantic identity -- is
    /// still compared byte for byte. Without this, a byte comparison across requests fails
    /// even between two UNCOMPRESSED responses, which is how the first version of this gate
    /// managed to report a difference that had nothing to do with compression.
    /// </summary>
    private static string Normalize(byte[] payload)
    {
        var text = Encoding.UTF8.GetString(payload);
        text = Regex.Replace(text, "\"correlationId\":\"[^\"]*\"", "\"correlationId\":\"<normalized>\"");
        return Regex.Replace(text, "\"elapsed\":\"[^\"]*\"", "\"elapsed\":\"<normalized>\"");
    }

    private static string EncodingOf(HttpResponseMessage response) =>
        response.Content.Headers.ContentEncoding.FirstOrDefault() ?? "identity";

    [Theory]
    [InlineData("gzip", "gzip")]
    [InlineData("br", "br")]
    [InlineData("br, gzip", "br")]
    public async Task AClientThatAcceptsAnEncoding_GetsIt(string accept, string expected)
    {
        using var client = _factory.CreateClient();

        var (response, wire) = await PostAsync(client, ValidRequest(), accept);

        response.EnsureSuccessStatusCode();
        Assert.Equal(expected, EncodingOf(response));
        Assert.Contains("Accept-Encoding", response.Headers.Vary);

        // Proves the body really is in that encoding rather than merely labelled with it: the
        // wire bytes must NOT already be readable JSON, and must become readable JSON only
        // after decoding. Asserting the decoded text alone would pass on an uncompressed body,
        // since Decompress returns unknown encodings unchanged.
        Assert.False(
            Encoding.UTF8.GetString(wire).StartsWith('{'),
            $"the '{expected}' response body was plain JSON on the wire; nothing compressed it");
        Assert.StartsWith("{", Encoding.UTF8.GetString(Decompress(wire, expected)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("identity")]
    [InlineData("deflate")]
    public async Task AClientThatDoesNotAcceptOneOfTheConfiguredEncodings_GetsIdentity(string? accept)
    {
        // "deflate" matters as much as the other two: no deflate provider is registered, and a
        // client asking only for it must get plain bytes rather than something it cannot read.
        using var client = _factory.CreateClient();

        var (response, wire) = await PostAsync(client, ValidRequest(), accept);

        response.EnsureSuccessStatusCode();
        Assert.Equal("identity", EncodingOf(response));
        Assert.StartsWith("{", Encoding.UTF8.GetString(wire));
    }

    [Theory]
    [InlineData("gzip")]
    [InlineData("br")]
    public async Task TheDecompressedPayload_IsEquivalentToTheUncompressedOne(string accept)
    {
        using var client = _factory.CreateClient();

        var (compressedResponse, compressedWire) = await PostAsync(client, ValidRequest(), accept);
        var (_, identityWire) = await PostAsync(client, ValidRequest(), "identity");

        // Assert the encoding BEFORE decompressing, and decode with the encoding that was
        // ASKED FOR rather than the one the server reported. Without this the test cannot
        // fail for the reason it exists: Decompress passes unknown encodings through
        // unchanged, so if compression were removed entirely the server would answer
        // "identity", the decode would be a no-op, and the assertion would degenerate into
        // comparing two uncompressed responses to each other -- which always passes. Code
        // review caught exactly that; it is the same shape of dead test TASK-0032's bounded
        // count assertion turned out to be.
        Assert.Equal(accept, EncodingOf(compressedResponse));
        Assert.True(
            compressedWire.Length < identityWire.Length,
            $"the '{accept}' response was not smaller than the uncompressed one " +
            $"({compressedWire.Length} vs {identityWire.Length} bytes)");

        var decompressed = Normalize(Decompress(compressedWire, accept));
        Assert.Equal(Normalize(identityWire), decompressed);
    }

    [Fact]
    public async Task TwoUncompressedResponses_AreAlsoEquivalent()
    {
        // The control for the test above. If normalization were insufficient this would fail
        // too, which is the only way to know the equivalence assertion is testing compression
        // rather than testing the normalizer.
        using var client = _factory.CreateClient();

        var (_, first) = await PostAsync(client, ValidRequest(), "identity");
        var (_, second) = await PostAsync(client, ValidRequest(), "identity");

        Assert.Equal(Normalize(first), Normalize(second));
    }

    [Fact]
    public async Task ProblemDetails_AreNeverCompressed()
    {
        // application/problem+json is left out of the allow-list on purpose. An error body is
        // the one response whose compressed SIZE could say something the caller was not told,
        // and it is far too small for compression to be worth anything anyway.
        using var client = _factory.CreateClient();
        var request = ValidRequest() with
        {
            Analysis = ValidRequest().Analysis with
            {
                Rows = new List<AxisItem> { new("column::Product::UnknownObject", "without-details") },
            },
        };

        var (response, wire) = await PostAsync(client, request, "br, gzip");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("identity", EncodingOf(response));
        Assert.Contains("INVALID_ANALYSIS", Encoding.UTF8.GetString(wire));
    }

    [Fact]
    public async Task ANonDevelopmentOrigin_CannotPreflightAMutatingEndpoint()
    {
        // Not a compression test on its face, and here on purpose. EnableForHttps = true rests
        // on two invariants (see Program.cs); this holds the second one. QueryResult echoes the
        // caller's X-Correlation-Id, which is attacker-chosen text inside a compressed body --
        // structurally what BREACH needs. Sending a custom header cross-origin requires a CORS
        // preflight, and CORS is registered only under IsDevelopment(). If someone later
        // registers a policy for production without revisiting the compression decision, this
        // test is what says so.
        using var client = _factory.CreateClient();

        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/v1/queries");
        preflight.Headers.Add("Origin", "https://attacker.example");
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        preflight.Headers.Add("Access-Control-Request-Headers", "x-correlation-id, content-type");

        var response = await client.SendAsync(preflight);

        Assert.False(
            response.Headers.Contains("Access-Control-Allow-Origin"),
            "a foreign origin was granted CORS access; the BREACH argument for EnableForHttps no longer holds");
    }

    [Fact]
    public async Task GloballyHandledErrors_AreNeverCompressed_AndCarryProblemJson()
    {
        // The test above covers only the inline ObjectResult(problem) validation path.
        // SsasExceptionHandler is the OTHER error path -- 403, 429, 503, 504, 500 -- and it
        // writes the body itself. It used to default to "application/json", which IS in the
        // compression allow-list; those bodies escaped compression only because
        // UseExceptionHandler runs outside UseResponseCompression. Security review found it.
        // This test asserts the content type directly, so the exclusion no longer depends on
        // middleware order that a future refactor could reasonably change.
        using var factory = new CustomWebApplicationFactory
        {
            SsasQueryExecutorOverride = new ThrowingSsasQueryExecutor(
                new SsasOperationException(SsasErrorCode.ConnectionFailed, "unavailable")),
        };
        using var client = factory.CreateClient();

        var (response, wire) = await PostAsync(client, ValidRequest(), "br, gzip");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("identity", EncodingOf(response));
        Assert.Contains("SSAS_UNAVAILABLE", Encoding.UTF8.GetString(wire));
    }

    [Fact]
    public async Task CsvExports_AreCompressed_AndXlsxExportsAreNot()
    {
        // CSV is large repetitive text -- the same shape of win as the JSON. XLSX is a ZIP
        // container: compressing it again spends CPU to save nothing, and the allow-list
        // leaves its content type out for that reason.
        var dbName = Guid.NewGuid().ToString();
        using var factory = new CustomWebApplicationFactory
        {
            CallerName = @"TESTHOST\alice",
            SharedExportJobsDatabaseName = dbName,
        };
        using var client = factory.CreateClient();

        foreach (var (format, expectedEncoding) in new[] { ("csv", "br"), ("xlsx", "identity") })
        {
            var createResponse = await client.PostAsJsonAsync("/api/v1/exports", new ExportRequest(
                ValidRequest().Analysis,
                format,
                "compression " + format));
            Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
            var created = await createResponse.Content.ReadFromJsonAsync<CreatedExport>();

            using var download = new HttpRequestMessage(
                HttpMethod.Get, $"/api/v1/exports/{created!.Id}/download");
            download.Headers.TryAddWithoutValidation("Accept-Encoding", "br, gzip");
            using var downloadResponse = await client.SendAsync(download);

            downloadResponse.EnsureSuccessStatusCode();
            Assert.Equal(expectedEncoding, EncodingOf(downloadResponse));
        }
    }

    /// <summary>Only the id is needed here; the export contract itself is covered by
    /// <see cref="ExportsControllerTests"/>.</summary>
    private sealed record CreatedExport(Guid Id);
}
