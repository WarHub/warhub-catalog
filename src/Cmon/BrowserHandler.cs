using System.Net;
using Microsoft.Playwright;

namespace WarHub.Catalog.Cmon;

/// <summary>
/// Loads every address in one tab, because the site tries a browser once and then lets it through. The browser stays as it
/// is and does not pass for another.
/// </summary>
public sealed class BrowserHandler(IPage tab) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var address = request.RequestUri!.OriginalString;
        try
        {
            var answer = await tab.GotoAsync(address, new() { WaitUntil = WaitUntilState.DOMContentLoaded }).WaitAsync(cancellationToken)
                ?? throw new HttpRequestException($"the browser got no answer from {address}");
            // As the site sent it: what Chromium makes of a sitemap is a page of its own.
            var body = await answer.BodyAsync().WaitAsync(cancellationToken);
            var response = new HttpResponseMessage((HttpStatusCode)answer.Status) { Content = new ByteArrayContent(body) };
            foreach (var (name, value) in answer.Headers)
                if (!response.Headers.TryAddWithoutValidation(name, value)) response.Content.Headers.TryAddWithoutValidation(name, value);
            return response;
        }
        catch (Exception error) when (error is PlaywrightException or TimeoutException)
        {
            throw new HttpRequestException($"the browser could not load {address}", error);
        }
    }
}
