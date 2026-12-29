using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace WarHub.Catalog.Core;

/// <summary>
/// Reads one site politely: one request at a time, not faster than the pace, nothing that its robots.txt forbids, three
/// tries, and no redirect followed. It alone waits. An address is a path under <paramref name="baseUrl"/> or complete.
/// </summary>
public sealed class SiteClient(HttpMessageHandler web, TimeProvider time, string baseUrl = "") : IDisposable
{
    public const string Bot = "warhub-catalog-bot/1.0 (+https://github.com/WarHub/warhub-catalog)";
    /// <summary>For a site that refuses every name with the word "bot". robots.txt is judged under the first name all the same.</summary>
    public const string Plain = "warhub-catalog/1.0 (+https://github.com/WarHub/warhub-catalog)";
    /// <summary>For a site that wants the form that browsers and search engines use. No name of ours is a browser's.</summary>
    public const string Compatible = "Mozilla/5.0 (compatible; warhub-catalog/1.0; +https://github.com/WarHub/warhub-catalog)";

    private const int Tries = 3;
    private static readonly TimeSpan LongestThrottle = TimeSpan.FromSeconds(120), AllThrottles = TimeSpan.FromSeconds(900);

    private readonly HttpMessageInvoker http = new(web);
    private readonly long opened = time.GetTimestamp();
    private long? lastStart;
    private TimeSpan throttled;
    private Robots robots = Robots.None;
    private TimeSpan interval = TimeSpan.FromSeconds(2);

    static SiteClient() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public double RequestsPerSecond { init => interval = TimeSpan.FromSeconds(1 / value); }
    /// <summary>The longest silence of a site, before its answer and within it. A large file may take longer in all.</summary>
    public TimeSpan Patience { private get; init; } = TimeSpan.FromSeconds(30);
    public string UserAgent { private get; init; } = Bot;
    /// <summary>After this time nothing more is sent, and no wait reaches past it.</summary>
    public TimeSpan? TimeLimit { private get; init; }
    /// <summary>False for a replay, which has nobody to spare.</summary>
    public bool Waits { private get; init; } = true;

    /// <summary>The connection to the real web. Cookies are kept for as long as it lives.</summary>
    public static HttpMessageHandler Web() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
    };

    /// <summary>
    /// The client for a site that a file of ours describes. <see cref="Politeness.IgnoreRobots"/> is left to the caller,
    /// who calls <see cref="ObeyRobots"/> or does not.
    /// </summary>
    public static SiteClient For(HttpMessageHandler web, TimeProvider time, string baseUrl, Politeness manners, TimeSpan? timeLimit = null, bool waits = true) => new(web, time, baseUrl)
    {
        RequestsPerSecond = (double)manners.Rps,
        Patience = waits ? TimeSpan.FromSeconds(manners.TimeoutSeconds) : Timeout.InfiniteTimeSpan, // a slow disk is no silent site
        UserAgent = manners.UaProfile switch
        {
            Core.UserAgent.Plain => Plain,
            Core.UserAgent.Compatible => Compatible,
            _ => Bot,
        },
        TimeLimit = timeLimit,
        Waits = waits,
    };

    public void Dispose() => http.Dispose();

    /// <summary>
    /// Reads the site's robots.txt, which binds every later request. Returns the seconds between two requests that it asks
    /// for, if that is slower than our own pace.
    /// </summary>
    public async Task<double?> ObeyRobots(CancellationToken stop)
    {
        robots = await ReadRobots(stop);
        RefuseIfForbidden(baseUrl);
        if (robots.CrawlDelay is not { } delay || delay <= interval.TotalSeconds) return null;
        interval = TimeSpan.FromSeconds(delay);
        return delay;
    }

    public Task<string> GetText(string url, CancellationToken stop, HttpStatusCode? alsoAccept = null) =>
        Send(new Request(HttpMethod.Get, url), answer => answer.Text(), stop, alsoAccept);

    public Task<byte[]> GetBytes(string url, CancellationToken stop) =>
        Send(new Request(HttpMethod.Get, url), answer => answer.Body, stop);

    public Task<T> GetJson<T>(string url, CancellationToken stop, IReadOnlyDictionary<string, string>? headers = null) =>
        SendForJson<T>(new Request(HttpMethod.Get, url, headers), stop);

    /// <summary>With one header of the answer, which is null when the site did not send it.</summary>
    public async Task<(T Value, string? Header)> GetJson<T>(string url, string header, CancellationToken stop)
    {
        string? sent = null;
        var value = await SendForJson<T>(new Request(HttpMethod.Get, url), stop, answer => sent = answer.Header(header));
        return (value, sent);
    }

    public Task<T> PostJson<T>(string url, object body, CancellationToken stop, IReadOnlyDictionary<string, string>? headers = null) =>
        SendForJson<T>(new Request(HttpMethod.Post, url, headers, JsonSerializer.SerializeToUtf8Bytes(body, Json.Site)), stop);

    /// <summary>Sends the fields as a page's form does.</summary>
    /// <param name="form">As in an address: <c>type=paint&amp;page=1</c>.</param>
    public Task<string> PostForm(string url, string form, CancellationToken stop) =>
        Send(new Request(HttpMethod.Post, url, null, Encoding.UTF8.GetBytes(form), "application/x-www-form-urlencoded"), answer => answer.Text(), stop);

    /// <summary>An answer that is no JSON at all is asked for again; JSON of another shape means that the site has changed.</summary>
    private async Task<T> SendForJson<T>(Request request, CancellationToken stop, Action<Answer>? look = null)
    {
        var json = await Send(request, answer =>
        {
            look?.Invoke(answer);
            return JsonElement.Parse(answer.Text(Encoding.UTF8));
        }, stop);
        try
        {
            return json.Deserialize<T>(Json.Site) ?? throw new JsonException("null");
        }
        catch (JsonException error)
        {
            throw new JsonException($"{request.Url} has another shape: {error.Message}", error);
        }
    }

    private async Task<T> Send<T>(Request request, Func<Answer, T> read, CancellationToken stop, HttpStatusCode? alsoAccept = null)
    {
        RefuseIfForbidden(request.Url);
        return await Try(request, read, stop, alsoAccept);
    }

    private async Task<T> Try<T>(Request request, Func<Answer, T> read, CancellationToken stop, HttpStatusCode? alsoAccept = null)
    {
        if (IsTooLate(PaceLeft)) throw new FetchException(FetchKind.OutOfTime, null, request.Url);
        for (var tries = 1; ; tries++)
        {
            await KeepPace(stop);
            Answer? answer = null;
            Exception? fault = null;
            try
            {
                answer = await Ask(request, stop);
                if (answer.Status is >= 200 and < 300 || answer.Status == (int?)alsoAccept) return read(answer);
            }
            catch (Exception error) when (error is HttpRequestException or IOException or JsonException
                                          || (error is OperationCanceledException && !stop.IsCancellationRequested))
            {
                fault = error;
            }

            var mayPass = fault is not null || answer!.Status is 429 or >= 500;
            if (!mayPass || tries == Tries) throw Failure(request.Url, answer, fault);
            var wait = answer?.RetryAfter ?? TimeSpan.FromSeconds(tries);
            if (answer?.Status == 429)
            {
                if (wait > LongestThrottle || throttled + wait > AllThrottles) throw Failure(request.Url, answer, fault);
                throttled += wait;
            }
            if (IsTooLate(wait > PaceLeft ? wait : PaceLeft)) throw Failure(request.Url, answer, fault);
            await Wait(wait, stop);
        }
    }

    private async Task<Answer> Ask(Request request, CancellationToken stop)
    {
        using var silence = new CancellationTokenSource(Patience, time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(stop, silence.Token);
        using var message = request.Message(FullAddress(request.Url), UserAgent);
        using var response = await http.SendAsync(message, either.Token);
        await using var stream = await response.Content.ReadAsStreamAsync(either.Token);
        using var body = new MemoryStream();
        var chunk = new byte[81920];
        for (int read; (read = await stream.ReadAsync(chunk, either.Token)) > 0; silence.CancelAfter(Patience)) body.Write(chunk, 0, read);
        return new Answer((int)response.StatusCode, response.Headers, response.Content.Headers.ContentType?.CharSet, body.ToArray());
    }

    private async Task KeepPace(CancellationToken stop)
    {
        await Wait(PaceLeft, stop);
        lastStart = time.GetTimestamp();
    }

    private TimeSpan PaceLeft => lastStart is { } last && interval > time.GetElapsedTime(last) ? interval - time.GetElapsedTime(last) : TimeSpan.Zero;

    private bool IsTooLate(TimeSpan wait) => time.GetElapsedTime(opened) + (Waits ? wait : TimeSpan.Zero) >= TimeLimit;

    private Task Wait(TimeSpan span, CancellationToken stop) =>
        Waits ? Task.Delay(span, time, stop) : Task.CompletedTask;

    /// <summary>The site may keep the file elsewhere. What it says there binds requests to the site we came for.</summary>
    private async Task<Robots> ReadRobots(CancellationToken stop)
    {
        var url = $"{baseUrl}/robots.txt";
        for (var hops = 0; ; hops++)
            try
            {
                return Robots.Parse(await Try(new Request(HttpMethod.Get, url), answer => answer.Text(), stop));
            }
            catch (FetchException error) when (error.Status is 404 or 410)
            {
                return Robots.None;
            }
            // A site that throttles or blocks us, or a time that is up, says nothing about its rules: that goes out as it is.
            catch (FetchException error) when (!error.EndsQueue)
            {
                if (hops == 5 || error.Status is not (301 or 302 or 303 or 307 or 308)
                    || !Uri.TryCreate(new Uri(url), error.Location, out var target) || target.Scheme is not ("http" or "https"))
                    throw new RobotsException($"could not read the rules of {baseUrl}, and no answer is no permission: {error.Message}", error);
                url = target.OriginalString;
            }
    }

    private void RefuseIfForbidden(string url)
    {
        if (robots.Refusal(new Uri(FullAddress(url)).PathAndQuery) is { } line)
            throw new RobotsException($"robots.txt of {baseUrl} forbids {url} ({line})");
    }

    private string FullAddress(string url) => url.StartsWith("/", StringComparison.Ordinal) ? baseUrl + url : url;

    private static FetchException Failure(string url, Answer? answer, Exception? fault) => new(answer switch
    {
        { Status: 429 } => FetchKind.RateLimited,
        null or { Status: < 300 or >= 500 } => FetchKind.Failed,
        _ when answer.Header("cf-mitigated") == "challenge" => FetchKind.Blocked,
        // Our addresses need no login, so a 403 of Cloudflare's own judges the client's pace, not the page.
        { Status: 403 } when answer.Header("cf-ray") is not null || answer.Header("Server")?.Contains("cloudflare", StringComparison.OrdinalIgnoreCase) == true => FetchKind.RateLimited,
        _ => FetchKind.Failed,
    }, answer?.Status, url, answer?.Header("Location"), fault);

    private sealed record Request(HttpMethod Method, string Url, IReadOnlyDictionary<string, string>? Headers = null, byte[]? Body = null, string BodyType = "application/json")
    {
        /// <summary>Exactly these headers: with others, or without one of them, shops behind Cloudflare answer with a challenge.</summary>
        public HttpRequestMessage Message(string address, string userAgent)
        {
            var message = new HttpRequestMessage(Method, address);
            message.Headers.TryAddWithoutValidation("Accept", "*/*");
            message.Headers.TryAddWithoutValidation("Accept-Encoding", "gzip, deflate");
            message.Headers.TryAddWithoutValidation("Connection", "keep-alive");
            message.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            foreach (var (name, value) in Headers?.AsEnumerable() ?? [])
            {
                message.Headers.Remove(name);
                message.Headers.TryAddWithoutValidation(name, value);
            }
            if (Body is not null) message.Content = new ByteArrayContent(Body) { Headers = { ContentType = new MediaTypeHeaderValue(BodyType) } };
            return message;
        }
    }

    private sealed record Answer(int Status, HttpResponseHeaders Headers, string? Charset, byte[] Body)
    {
        /// <summary>Some sites ask for a wait of 48.362 seconds, which the reading of .NET refuses. A date in place of seconds is not understood.</summary>
        public TimeSpan? RetryAfter => double.TryParse(Header("Retry-After"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds) ? TimeSpan.FromSeconds(seconds) : null;

        public string? Header(string name) => Headers.NonValidated.TryGetValues(name, out var values) ? values.ToString() : null;

        /// <summary>In the given encoding, or in the one the site declares, or else in UTF-8. A byte order mark is no text.</summary>
        public string Text(Encoding? encoding = null) => (encoding ?? Declared() ?? Encoding.UTF8).GetString(Body).TrimStart('\uFEFF');

        private Encoding? Declared()
        {
            try
            {
                return Charset is null ? null : Encoding.GetEncoding(Charset.Trim('"'));
            }
            catch (ArgumentException)
            {
                return null; // a name nobody knows
            }
        }
    }
}
