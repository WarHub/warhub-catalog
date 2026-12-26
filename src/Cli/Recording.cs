using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace WarHub.Catalog.Cli;

/// <summary>
/// Keeps every web answer in a folder, or answers from it. The folder holds <c>exchanges.jsonl</c>, one line per
/// exchange in the order they were made, and <c>bodies/00001</c> and so on, the bytes of the answers, unpacked.
/// To see what was asked of a recording, record its replay.
/// </summary>
public static class Recording
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Asks <paramref name="web"/> and writes down each exchange at once, so a run that is killed keeps what it has read.</summary>
    public static HttpMessageHandler Record(string folder, HttpMessageHandler web) => new Recorder(folder, web);

    /// <summary>Answers a request once per recorded exchange, in their order. A request that is not there ends the run.</summary>
    public static HttpMessageHandler Replay(string folder) => new Player(folder);

    /// <summary>
    /// How a command reaches one of its sites: <paramref name="web"/>, or the recording <paramref name="name"/> in
    /// <paramref name="replay"/>, and recorded under that name when <paramref name="record"/> is given.
    /// </summary>
    public static HttpMessageHandler Around(Func<HttpMessageHandler> web, string name, DirectoryInfo? record, DirectoryInfo? replay)
    {
        var inner = replay is null ? web() : Replay(Path.Combine(replay.FullName, name));
        return record is null ? inner : Record(Path.Combine(record.FullName, name), inner);
    }

    private static string ListOf(string folder) => Path.Combine(folder, "exchanges.jsonl");

    private static string BodyOf(string folder, string name) => Path.Combine(folder, "bodies", name);

    private sealed class Recorder : DelegatingHandler
    {
        // The answers are kept unpacked.
        private static readonly HashSet<string> Framing = new(StringComparer.OrdinalIgnoreCase)
            { "Content-Encoding", "Content-Length", "Transfer-Encoding" };

        private readonly string folder;
        private int count;

        public Recorder(string folder, HttpMessageHandler web) : base(web)
        {
            if (File.Exists(ListOf(folder))) throw new IOException($"{folder} holds a recording already");
            Directory.CreateDirectory(Path.Combine(folder, "bodies"));
            this.folder = folder;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var sent = new Exchange
            {
                N = ++count,
                Method = request.Method.Method,
                Url = request.RequestUri!.OriginalString,
                RequestBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken),
            };
            try
            {
                var answer = await base.SendAsync(request, cancellationToken);
                var bytes = await answer.Content.ReadAsByteArrayAsync(cancellationToken); // stays readable for the caller
                var name = $"{count:00000}";
#pragma warning disable RS0030 // a recording is no data file of the catalog
                await File.WriteAllBytesAsync(BodyOf(folder, name), bytes, cancellationToken);
#pragma warning restore RS0030
                Write(sent with
                {
                    Status = (int)answer.StatusCode,
                    Headers = [.. answer.Headers.NonValidated.Concat(answer.Content.Headers.NonValidated)
                        .Where(header => !Framing.Contains(header.Key))
                        .SelectMany(header => header.Value, (header, value) => new[] { header.Key.ToLowerInvariant(), value })],
                    Body = name,
                });
                return answer;
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException)
            {
                Write(sent with { Error = (error as HttpRequestException)?.HttpRequestError.ToString() ?? "Timeout" });
                throw;
            }
        }

        private void Write(Exchange exchange) =>
            File.AppendAllText(ListOf(folder), JsonSerializer.Serialize(exchange, Options) + "\n", new UTF8Encoding(false));
    }

    private sealed class Player(string folder) : HttpMessageHandler
    {
        private readonly Dictionary<string, List<Exchange>> left = File.ReadLines(ListOf(folder))
            .Select(line => JsonSerializer.Deserialize<Exchange>(line, Options)!)
            .GroupBy(exchange => AddressOf(exchange.Method, exchange.Url), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToList(), StringComparer.Ordinal);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (method, url) = (request.Method.Method, request.RequestUri!.OriginalString);
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            var there = left.GetValueOrDefault(AddressOf(method, url));
            var exchange = there?.Find(exchange => SameBody(exchange.RequestBody, body))
                ?? throw new InvalidOperationException($"not in the recording, or asked too often: {method} {url} {body}");
            there!.Remove(exchange);
            if (exchange.Error is not null) throw new HttpRequestException($"{exchange.Error}, from the recording");

            var answer = new HttpResponseMessage((HttpStatusCode)exchange.Status!)
            {
                RequestMessage = request,
                Content = new ByteArrayContent(await File.ReadAllBytesAsync(BodyOf(folder, exchange.Body!), cancellationToken)),
            };
            foreach (var header in exchange.Headers!)
                if (!answer.Headers.TryAddWithoutValidation(header[0], header[1]))
                    answer.Content.Headers.TryAddWithoutValidation(header[0], header[1]);
            return answer;
        }

        /// <summary>By meaning: another client writes a space as "+", and escapes more or fewer letters.</summary>
        private static string AddressOf(string method, string url) => $"{method} {Uri.UnescapeDataString(url.Replace('+', ' '))}";

        private static bool SameBody(string? a, string? b) =>
            a == b || (a is not null && b is not null && JsonNode.DeepEquals(JsonNode.Parse(a), JsonNode.Parse(b)));
    }

    private sealed record Exchange
    {
        public int N { get; init; }
        public required string Method { get; init; }
        public required string Url { get; init; }
        public string? RequestBody { get; init; }
        public int? Status { get; init; }
        public string[][]? Headers { get; init; }
        public string? Body { get; init; }
        public string? Error { get; init; }
    }
}
