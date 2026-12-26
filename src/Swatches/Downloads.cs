using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>The files that a brand's charts are read from.</summary>
/// <param name="site">Null when nobody may be asked.</param>
public sealed class Downloads(SiteClient? site)
{
    private readonly Dictionary<string, byte[]> charts = new(StringComparer.Ordinal);
    private FetchException? end;

    public bool AreOff => site is null;

    /// <summary>The site refused us or the time was up. Nothing more is asked for then.</summary>
    public bool WereCutShort => end is not null;

    /// <summary>A file that several charts of the brand may show: a maker's catalogue is large, so it is fetched once.</summary>
    public async Task<byte[]> Chart(string url, CancellationToken stop) =>
        charts.TryGetValue(url, out var file) ? file : charts[url] = await Get(url, stop);

    public async Task<byte[]> Get(string url, CancellationToken stop)
    {
        if (end is not null) throw new FetchException(end.Kind, end.Status, url);
        try
        {
            return await site!.GetBytes(url, stop);
        }
        catch (FetchException error) when (error.EndsQueue)
        {
            end = error;
            throw;
        }
    }
}
