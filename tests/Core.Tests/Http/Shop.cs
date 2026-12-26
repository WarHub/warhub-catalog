using System.Net;
using Microsoft.Extensions.Time.Testing;

namespace WarHub.Catalog.Core.Tests;

/// <summary>
/// A site that gives the answers of a script, one word each: "200", "429:60" (Retry-After), "drop" (no connection),
/// "silent" (never answers), "301>/new" (Location), "html" (200, but no JSON), "403+cf-ray=1" (a header).
/// </summary>
internal sealed class Shop(string script) : HttpMessageHandler
{
    private readonly Queue<string> answers = new(script.Split(' '));

    public FakeTimeProvider Time { get; } = new();
    /// <summary>When each request started, in seconds, and its address.</summary>
    public List<double> Starts { get; } = [];
    public List<string> Asked { get; } = [];
    public string? AskedAs { get; private set; }
    public string Body { get; set; } = "{}";

    public SiteClient Client(double rps = double.PositiveInfinity, TimeSpan? limit = null) => new(this, Time, "https://shop.test") { RequestsPerSecond = rps, TimeLimit = limit };

    /// <summary>Lets the clock run until the work is done.</summary>
    public async Task<T> Run<T>(Task<T> work)
    {
        for (var ticks = 0; !work.IsCompleted; ticks++)
        {
            Assert.True(ticks < 100_000, "the work never ends");
            Time.Advance(TimeSpan.FromSeconds(1));
        }
        return await work;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Starts.Add((Time.GetUtcNow() - Time.Start).TotalSeconds);
        Asked.Add(request.RequestUri!.OriginalString);
        AskedAs = request.Headers.NonValidated["User-Agent"].ToString();
        var word = answers.Dequeue();
        if (word == "drop") throw new HttpRequestException("no connection");
        if (word == "silent") await Forever(cancellationToken);
        if (word == "html") return new HttpResponseMessage { Content = new StringContent("<html>") };
        var answer = new HttpResponseMessage((HttpStatusCode)int.Parse(word[..3], System.Globalization.CultureInfo.InvariantCulture)) { Content = new StringContent(Body) };
        var rest = word[3..];
        if (rest is [':', ..]) answer.Headers.TryAddWithoutValidation("Retry-After", rest[1..].Replace('_', ' '));
        if (rest is ['>', ..]) answer.Headers.TryAddWithoutValidation("Location", rest[1..]);
        if (rest is ['+', ..]) answer.Headers.TryAddWithoutValidation(rest[1..].Split('=')[0], rest.Split('=')[1]);
        return answer;
    }

    /// <summary>Ends within the call that cancels it; Task.Delay would end a little later, and the clock runs on meanwhile.</summary>
    private static async Task Forever(CancellationToken stop)
    {
        var never = new TaskCompletionSource();
        await using var end = stop.Register(() => never.SetCanceled(stop));
        await never.Task;
    }
}
