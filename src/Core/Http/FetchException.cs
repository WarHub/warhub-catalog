namespace WarHub.Catalog.Core;

public enum FetchKind
{
    /// <summary>This one address could not be read.</summary>
    Failed,
    /// <summary>The site asks us to slow down for longer than we may wait.</summary>
    RateLimited,
    /// <summary>The site shows automated clients a challenge. No later run gets through it.</summary>
    Blocked,
    /// <summary>The run's time was up, so nothing was sent.</summary>
    OutOfTime,
}

/// <summary>
/// An address that could not be read. A status is missing when no answer came; <paramref name="location"/> is where a
/// redirect points, as the site wrote it, because where a page now leads is for the reader to judge.
/// </summary>
public sealed class FetchException(FetchKind kind, int? status, string url, string? location = null, Exception? cause = null)
    : Exception(MessageOf(kind, status, url), cause)
{
    public FetchKind Kind => kind;
    public int? Status => status;
    public string? Location => location;

    /// <summary>The site or the clock ended the run, so the pages still waiting would fare no better.</summary>
    public bool EndsQueue => kind != FetchKind.Failed;

    private static string MessageOf(FetchKind kind, int? status, string url) => kind == FetchKind.OutOfTime
        ? $"no time left to fetch {url}"
        : $"failed to fetch {url} ({(status is null ? "no answer" : $"status={status}")})";
}
