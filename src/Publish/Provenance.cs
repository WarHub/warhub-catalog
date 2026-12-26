using System.Globalization;

namespace WarHub.Catalog.Publish;

/// <summary>Which release this is, what it was made from, and where people will find it.</summary>
public sealed record Provenance
{
    /// <summary><c>2026.12.25</c>, and for the next one of the same day <c>2026.12.25.2</c>.</summary>
    public required string Version { get; init; }
    public required string GeneratedAt { get; init; }
    public string? GitCommit { get; init; }
    /// <summary><c>owner/name</c> on GitHub.</summary>
    public required string Repo { get; init; }
    public string? ReleaseTag { get; init; }
    /// <summary>The address of the folder that holds the published files, without a last <c>/</c>.</summary>
    public string? PageBaseUrl { get; init; }

    public static string VersionOf(DateOnly day) => day.ToString("yyyy.M.d", CultureInfo.InvariantCulture);

    public static string TagOf(string version) => $"v{version}";

    /// <summary>The first version of a day that no tag has. A release is never changed, so each needs its own.</summary>
    public static string NextVersion(DateOnly day, IReadOnlyCollection<string> tags)
    {
        var version = VersionOf(day);
        for (var count = 2; tags.Contains(TagOf(version), StringComparer.Ordinal); count++) version = $"{VersionOf(day)}.{count}";
        return version;
    }
}
