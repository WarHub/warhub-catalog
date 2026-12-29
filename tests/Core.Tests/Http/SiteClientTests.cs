using System.IO.Pipelines;
using System.Net;
using System.Text;
using System.Text.Json;

namespace WarHub.Catalog.Core.Tests;

public class SiteClientTests
{
    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("503 503 200", "0 1 3", "ok")]
    [InlineData("503 503 503", "0 1 3", "Failed 503")]
    [InlineData("503:3600 200", "0 3600", "ok")]
    [InlineData("429:60 200", "0 60", "ok")]
    [InlineData("429:120 200", "0 120", "ok")]
    [InlineData("429:48.362 200", "0 49", "ok")] // the clock of the test goes in whole seconds
    [InlineData("429:121", "0", "RateLimited 429")]
    [InlineData("429:Fri,_25_Dec_2026_10:00:00_GMT 429 429", "0 1 3", "RateLimited 429")]
    [InlineData("drop 200", "0 1", "ok")]
    [InlineData("drop drop drop", "0 1 3", "Failed ")]
    [InlineData("silent 200", "0 31", "ok")]
    [InlineData("html html 200", "0 1 3", "ok")]
    [InlineData("html html html", "0 1 3", "Failed 200")]
    [InlineData("404", "0", "Failed 404")]
    [InlineData("301>/new?a=%7E", "0", "Failed 301 /new?a=%7E")]
    [InlineData("403", "0", "Failed 403")]
    [InlineData("403+cf-ray=1", "0", "RateLimited 403")]
    [InlineData("403+Server=cloudflare", "0", "RateLimited 403")]
    [InlineData("404+cf-ray=1", "0", "Failed 404")]
    [InlineData("403+cf-mitigated=challenge", "0", "Blocked 403")]
    [InlineData("503+cf-mitigated=challenge 200", "0 1", "ok")]
    [InlineData("503+cf-mitigated=challenge 503+cf-mitigated=challenge 503+cf-mitigated=challenge", "0 1 3", "Failed 503")]
    public async Task Tries_again_only_what_may_pass_and_as_late_as_the_site_asks(string script, string starts, string outcome)
    {
        var shop = new Shop(script);
        Assert.Equal(outcome, await Outcome(shop, shop.Client().GetJson<JsonElement>("/a", Stop)));
        Assert.Equal(starts, string.Join(' ', shop.Starts));
    }

    private static async Task<string> Outcome<T>(Shop shop, Task<T> work)
    {
        try
        {
            await shop.Run(work);
            return "ok";
        }
        catch (FetchException error)
        {
            return $"{error.Kind} {error.Status}{(error.Location is { } location ? $" {location}" : "")}";
        }
    }

    [Fact]
    public async Task All_waits_for_429_together_have_a_limit()
    {
        var shop = new Shop(string.Join(' ', Enumerable.Repeat("429:120 200", 8)));
        var client = shop.Client();
        for (var page = 1; page <= 7; page++) Assert.Equal("ok", await Outcome(shop, client.GetText("/a", Stop)));
        Assert.Equal("RateLimited 429", await Outcome(shop, client.GetText("/a", Stop)));
        Assert.Equal(840, shop.Starts[^1]);
    }

    [Fact]
    public async Task Two_requests_never_start_closer_than_the_pace_retries_included()
    {
        var shop = new Shop("200 503 200 200");
        var client = shop.Client(rps: 0.25);
        await shop.Run(client.GetText("/a", Stop));
        shop.Time.Advance(TimeSpan.FromSeconds(3));
        await shop.Run(client.GetText("/b", Stop));
        shop.Time.Advance(TimeSpan.FromSeconds(9));
        await shop.Run(client.GetText("/c", Stop));
        Assert.Equal([0, 4, 8, 17], shop.Starts);
    }

    [Fact]
    public async Task A_replay_waits_for_nothing()
    {
        var shop = new Shop("503:60 200 429:60 200");
        var client = new SiteClient(shop, shop.Time, "https://shop.test") { Waits = false };
        await client.GetText("/a", Stop);
        await client.GetText("/b", Stop);
        Assert.Equal([0, 0, 0, 0], shop.Starts);
    }

    [Theory]
    [InlineData("503:9 200", "0 9", "ok")]
    [InlineData("503:10", "0", "Failed 503")]
    [InlineData("429:60", "0", "RateLimited 429")]
    [InlineData("503:7 503:1", "0 7", "Failed 503")] // the pace would hold the third try back until 11
    public async Task No_wait_reaches_past_the_time_limit(string script, string starts, string outcome)
    {
        var shop = new Shop(script);
        Assert.Equal(outcome, await Outcome(shop, shop.Client(rps: 0.25, limit: TimeSpan.FromSeconds(10)).GetText("/a", Stop)));
        Assert.Equal(starts, string.Join(' ', shop.Starts));
    }

    [Fact]
    public async Task What_could_only_start_after_the_time_limit_is_not_sent()
    {
        var shop = new Shop("200 200 200");
        var client = shop.Client(rps: 0.2, limit: TimeSpan.FromSeconds(10));
        await shop.Run(client.GetText("/a", Stop));
        await shop.Run(client.GetText("/b", Stop));
        var error = await Assert.ThrowsAsync<FetchException>(() => shop.Run(client.GetText("/c", Stop)));
        Assert.Equal((FetchKind.OutOfTime, true, "no time left to fetch /c"), (error.Kind, error.EndsQueue, error.Message));
        Assert.Equal([0, 5], shop.Starts);
    }

    [Fact]
    public async Task A_large_file_may_take_longer_than_the_patience_if_it_keeps_coming()
    {
        var shop = new Shop("200");
        var client = new SiteClient(new Slow(shop.Time), shop.Time);
        Assert.Equal("xxxx", Encoding.ASCII.GetString(await shop.Run(client.GetBytes("https://shop.test/list.pdf", Stop))));
        Assert.Equal(100, (shop.Time.GetUtcNow() - shop.Time.Start).TotalSeconds);
    }

    [Fact]
    public async Task A_descriptor_says_the_pace_the_patience_and_the_name()
    {
        var shop = new Shop("silent 200 200 200");
        var client = SiteClient.For(shop, shop.Time, "https://shop.test", new() { Rps = 0.1m, TimeoutSeconds = 5, UaProfile = UserAgent.Plain }, timeLimit: TimeSpan.FromSeconds(25));
        await shop.Run(client.GetText("/a", Stop));
        await shop.Run(client.GetText("/b", Stop));
        Assert.Equal([0, 10, 20], shop.Starts);
        Assert.Equal(SiteClient.Plain, shop.AskedAs);
        await Assert.ThrowsAsync<FetchException>(() => shop.Run(client.GetText("/c", Stop)));

        // One that says nothing: thirty seconds of patience, and a request every two seconds.
        var other = new Shop("silent 200 200");
        client = SiteClient.For(other, other.Time, "https://shop.test", new());
        await other.Run(client.GetText("/a", Stop));
        await other.Run(client.GetText("/b", Stop));
        Assert.Equal([0, 31, 33], other.Starts);
        Assert.Equal(SiteClient.Bot, other.AskedAs);
    }

    [Fact]
    public async Task A_run_that_is_stopped_is_no_failure_of_the_site()
    {
        using var stop = new CancellationTokenSource();
        var shop = new Shop("silent");
        var work = shop.Client().GetText("/a", stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => work);
    }

    [Fact]
    public async Task A_404_can_be_read_when_the_caller_wants_it()
    {
        var shop = new Shop("404 410") { Body = "build id" };
        var client = shop.Client();
        Assert.Equal("build id", await client.GetText("/a", Stop, alsoAccept: HttpStatusCode.NotFound));
        await Assert.ThrowsAsync<FetchException>(() => client.GetText("/a", Stop, alsoAccept: HttpStatusCode.NotFound));
    }

    [Fact]
    public async Task Json_of_another_shape_is_not_asked_for_again()
    {
        var shop = new Shop("200") { Body = "[]" };
        var error = await Assert.ThrowsAsync<JsonException>(() => shop.Client().GetJson<Dictionary<string, int>>("/a.json", Stop));
        Assert.StartsWith("/a.json ", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_header_of_the_answer_can_be_had_with_its_json()
    {
        var client = new Shop("200+X-Pages=3 200") { Body = "[1]" }.Client();
        Assert.Equal((1, "3"), await client.GetJson<int[]>("/a", "x-pages", Stop) is ([var one], var pages) ? (one, pages) : default);
        Assert.Null((await client.GetJson<int[]>("/a", "x-pages", Stop)).Header);
    }

    [Theory]
    [InlineData("text/html", "C5 81", "Ł")]
    [InlineData("text/html; charset=windows-1250", "A3", "Ł")]
    [InlineData("text/html; charset=\"iso-8859-2\"", "A3", "Ł")]
    [InlineData("text/html; charset=nonsense", "C5 81 FF", "Ł\uFFFD")]
    [InlineData("text/html", "EF BB BF C5 81", "Ł")]
    public async Task Text_is_read_in_the_charset_the_site_declares_or_in_UTF_8(string type, string bytes, string text)
    {
        var client = new SiteClient(new Fixed(type, [.. bytes.Split(" ").Select(hex => Convert.ToByte(hex, 16))]), TimeProvider.System);
        Assert.Equal(text, await client.GetText("https://shop.test/", Stop));
    }

    [Fact]
    public async Task Exactly_these_lines_go_over_the_wire()
    {
        var web = (SocketsHttpHandler)SiteClient.Web();
        await using var wire = new Wire(
            "HTTP/1.1 200 OK\r\nSet-Cookie: basket=7; Path=/\r\nContent-Length: 2\r\n\r\nhi",
            "HTTP/1.1 302 Found\r\nLocation: /elsewhere\r\nContent-Length: 0\r\n\r\n",
            "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\n{}",
            "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nhi");
        web.ConnectCallback = (_, _) => ValueTask.FromResult<Stream>(wire);
        using var client = new SiteClient(web, TimeProvider.System, "http://shop.test") { Waits = false };
        await client.GetText("/a?q=%7Ex", Stop);
        await Assert.ThrowsAsync<FetchException>(() => client.GetText("/moved", Stop));
        await client.PostJson<JsonElement>("/api", new { page = 2 }, Stop, new Dictionary<string, string>(StringComparer.Ordinal) { ["X-WP-Nonce"] = "1f" });
        await client.PostForm("/list", "type=paint&page=1", Stop);

        const string Common = "Host: shop.test\r\nAccept: */*\r\nAccept-Encoding: gzip, deflate\r\nConnection: keep-alive\r\n"
            + "User-Agent: warhub-catalog-bot/1.0 (+https://github.com/WarHub/warhub-catalog)\r\n";
        Assert.Equal(
            [
                $"GET /a?q=~x HTTP/1.1\r\n{Common}\r\n",
                $"GET /moved HTTP/1.1\r\n{Common}Cookie: basket=7\r\n\r\n",
                $"POST /api HTTP/1.1\r\n{Common}X-WP-Nonce: 1f\r\nCookie: basket=7\r\nContent-Type: application/json\r\nContent-Length: 10\r\n\r\n{{\"page\":2}}",
                $"POST /list HTTP/1.1\r\n{Common}Cookie: basket=7\r\nContent-Type: application/x-www-form-urlencoded\r\nContent-Length: 17\r\n\r\ntype=paint&page=1",
            ],
            wire.Sent);
    }

    private sealed class Fixed(string type, byte[] body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var answer = new HttpResponseMessage { Content = new ByteArrayContent(body) };
            answer.Content.Headers.TryAddWithoutValidation("Content-Type", type);
            return Task.FromResult(answer);
        }
    }

    /// <summary>Sends one byte every 20 seconds, five times until it ends.</summary>
    private sealed class Slow(TimeProvider time) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage { Content = new StreamContent(new Drops(time)) });

        private sealed class Drops(TimeProvider time) : MemoryStream
        {
            private int left = 4;

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                await Task.Delay(TimeSpan.FromSeconds(20), time, cancellationToken);
                buffer.Span[0] = (byte)'x';
                return left-- > 0 ? 1 : 0;
            }
        }
    }

    /// <summary>The site's end of a connection: keeps each request and answers with the next text.</summary>
    private sealed class Wire : MemoryStream
    {
        private readonly Queue<string> answers;
        private readonly Pipe pipe = new();
        private readonly Stream incoming;

        public Wire(params string[] answers) => (this.answers, incoming) = (new Queue<string>(answers), pipe.Reader.AsStream());

        public List<string> Sent { get; } = [];

        /// <summary>A small request comes in one piece.</summary>
        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Sent.Add(Encoding.ASCII.GetString(buffer.Span));
            await pipe.Writer.WriteAsync(Encoding.ASCII.GetBytes(answers.Dequeue()), cancellationToken);
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            incoming.ReadAsync(buffer, cancellationToken);
    }
}
