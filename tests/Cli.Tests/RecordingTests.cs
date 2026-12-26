using System.Text.Json;
using System.Text.Json.Nodes;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli.Tests;

public sealed class RecordingTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("recording").FullName;

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static async Task<List<string>> Read(HttpMessageHandler web)
    {
        using var client = new SiteClient(web, TimeProvider.System, "https://shop.test") { Waits = false };
        var seen = new List<string>();
        await Note(() => client.GetText("/a?q=x%20y", Stop));
        await Note(() => client.GetText("/a?q=x%20y", Stop));
        await Note(() => client.GetText("/moved", Stop));
        await Note(async () => (await client.PostJson<JsonElement>("/api", new { page = 1 }, Stop)).GetRawText());
        await Note(async () => (await client.PostJson<JsonElement>("/api", new { page = 2 }, Stop)).GetRawText());
        return seen;

        async Task Note(Func<Task<string>> ask)
        {
            try
            {
                seen.Add(await ask());
            }
            catch (FetchException error)
            {
                seen.Add($"{error.Status} {error.Location}");
            }
        }
    }

    [Fact]
    public async Task A_replay_gives_the_same_answers_and_its_own_recording_the_same_requests()
    {
        var (first, second) = (Path.Combine(folder, "1"), Path.Combine(folder, "2"));
        var live = await Read(Recording.Record(first, new Counting()));
        Assert.Equal(["1 ğ", "3 ğ", "301 /new", "5", "6"], live);
        Assert.Equal(live, await Read(Recording.Record(second, Recording.Replay(first))));
        Assert.Equal(Requests(first), Requests(second));
        Assert.Equal(6, Requests(first).Count);

        static List<string> Requests(string folder) =>
            [.. File.ReadLines(Path.Combine(folder, "exchanges.jsonl")).Select(line => JsonNode.Parse(line)!).Select(line => $"{line["method"]} {line["url"]} {line["requestBody"]}")];
    }

    [Fact]
    public async Task Requests_are_matched_by_meaning_and_each_answer_is_given_once()
    {
        Directory.CreateDirectory(Path.Combine(folder, "bodies"));
        await File.WriteAllTextAsync(Path.Combine(folder, "bodies", "00001"), "7", Stop);
        await File.WriteAllLinesAsync(Path.Combine(folder, "exchanges.jsonl"),
        [
            """{"n":1,"at":0.0,"method":"GET","url":"https://shop.test/%C5%81?q=x+y&r=%7E","requestHeaders":{"accept":"*/*"},"requestBody":null,"status":200,"headers":[],"body":"00001"}""",
            """{"n":2,"at":1.0,"method":"GET","url":"https://shop.test/%cat%/a","requestBody":null,"status":200,"headers":[],"body":"00001"}""",
            """{"n":3,"at":2.0,"method":"POST","url":"https://shop.test/api","requestBody":"{\"b\": 1, \"a\": \"\\u0141\"}","status":200,"headers":[],"body":"00001"}""",
        ], Stop);
        using var client = new SiteClient(Recording.Replay(folder), TimeProvider.System, "https://shop.test") { Waits = false };
        Assert.Equal("7", await client.GetText("/Ł?q=x%20y&r=~", Stop));
        Assert.Equal("7", await client.GetText("/%25cat%25/a", Stop));
        Assert.Equal(7, await client.PostJson<int>("/api", new { a = "Ł", b = 1 }, Stop));
        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetText("/Ł?q=x%20y&r=~", Stop));
    }

    [Fact]
    public void A_recording_is_never_mixed_with_another()
    {
        File.WriteAllText(Path.Combine(folder, "exchanges.jsonl"), "");
        Assert.Throws<IOException>(() => Recording.Record(folder, new Counting()));
    }

    /// <summary>Drops every second connection to /a, and counts.</summary>
    private sealed class Counting : HttpMessageHandler
    {
        private int calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            calls++;
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/a" && calls == 2) throw new HttpRequestException(HttpRequestError.ConnectionError);
            var answer = new HttpResponseMessage { Content = new StringContent(path == "/api" ? $"{calls}" : $"{calls} ğ") };
            if (path == "/moved")
            {
                answer.StatusCode = System.Net.HttpStatusCode.MovedPermanently;
                answer.Headers.TryAddWithoutValidation("Location", "/new");
            }
            return Task.FromResult(answer);
        }
    }
}
