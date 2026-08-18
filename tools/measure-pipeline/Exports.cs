using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;

// Verifies the two export content types behave as the compression allow-list intends:
// text/csv compresses (large, repetitive text -- the same shape of win as the JSON), and XLSX
// does not (it is a ZIP container; recompressing it spends CPU to save nothing).
internal static class Exports
{
    public static async Task RunAsync(string baseUrl, string analysisJson)
    {
        foreach (var format in new[] { "csv", "xlsx" })
        {
            var handler = new HttpClientHandler
            {
                UseDefaultCredentials = true,
                AutomaticDecompression = DecompressionMethods.None,
            };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(10) };

            // The export request wraps the same analysis the query harness uses, so the two
            // measurements describe the same result rather than two different ones.
            using var doc = JsonDocument.Parse(analysisJson);
            var analysis = doc.RootElement.GetProperty("analysis").GetRawText();
            var body = "{\"name\":\"compression probe " + format + "\",\"format\":\"" + format +
                       "\",\"analysis\":" + analysis + "}";

            var sw = Stopwatch.StartNew();
            using var create = await client.PostAsync($"{baseUrl}/exports",
                new StringContent(body, Encoding.UTF8, "application/json"));
            var createBody = await create.Content.ReadAsStringAsync();
            if ((int)create.StatusCode != 200 && (int)create.StatusCode != 201)
            {
                Console.WriteLine($"{format,-5} create failed {(int)create.StatusCode}: {createBody[..Math.Min(200, createBody.Length)]}");
                continue;
            }

            using var created = JsonDocument.Parse(createBody);
            var id = created.RootElement.GetProperty("id").GetString();

            using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/exports/{id}/download");
            request.Headers.TryAddWithoutValidation("Accept-Encoding", "br, gzip");
            using var download = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            var bytes = await download.Content.ReadAsByteArrayAsync();
            sw.Stop();

            var encoding = download.Content.ContentEncoding().FirstOrDefault() ?? "identity";
            var contentType = download.Content.Headers.ContentType?.MediaType ?? "";
            var vary = download.Headers.TryGetValues("Vary", out var v) ? string.Join(",", v) : "";
            Console.WriteLine(
                $"{format,-5} contentType={contentType,-72} enc={encoding,-9} wire={bytes.LongLength,10:N0} " +
                $"vary='{vary}' total={sw.Elapsed.TotalMilliseconds:F0}ms");
        }
    }

    private static IEnumerable<string> ContentEncoding(this HttpContent content) =>
        content.Headers.ContentEncoding;
}
