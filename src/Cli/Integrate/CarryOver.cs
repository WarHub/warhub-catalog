using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli;

/// <summary>
/// Evidence that the last runs read and nobody has merged yet. Every run makes the branch anew from main, so what stands only
/// on the branch would be lost with it: some sources are read once a week, and a site may refuse us tonight.
/// </summary>
/// <param name="Carried">The sources whose evidence is now the branch's.</param>
/// <param name="Kept">Those that main has changed too, since the branch was made. Main's evidence stands.</param>
public sealed record CarryOver(IReadOnlyList<string> Carried, IReadOnlyList<string> Kept)
{
    private const string Checkout = "HEAD";

    /// <summary>Whose evidence of a source the run ends with.</summary>
    public enum Copy { Main, MainOverBranch, Branch }

    /// <summary>The commit from which the branch was made. Null when there is no branch, as after a merge.</summary>
    public static string? BaseOf(Git git, string branch) => git.Commit(branch) is null ? null
        : git.MergeBase(Checkout, branch) ?? throw new DataException(branch, null,
            "it shares no commit with the checkout, so nothing tells what it holds that main lacks. Is the whole history fetched?");

    /// <summary>Takes over what the branch has of every source that this run has not brought anew.</summary>
    /// <param name="common">What <see cref="BaseOf"/> gave.</param>
    public static CarryOver Run(DataFolder data, Git git, string branch, string common)
    {
        const string folder = DataFolder.EvidenceFolder;
        // A run that read a source and found nothing new leaves its folder as it was, and the branch may still know more.
        var brought = git.Changed(Checkout, folder).Select(file => file[(folder.Length + 1)..].Split('/')[0]).ToHashSet(StringComparer.Ordinal);
        var (atBase, onBranch, onMain) = (git.TreeIds(common, folder), git.TreeIds(branch, folder), git.TreeIds(Checkout, folder));
        // A source without a descriptor was given up on main, and rows of it would stop every later stage.
        var copies = onBranch.Keys.Where(source => !brought.Contains(source) && data.Sources.ContainsKey(source))
            .ToLookup(source => Choose(atBase.GetValueOrDefault(source), onBranch[source], onMain.GetValueOrDefault(source)));
        foreach (var source in copies[Copy.Branch]) git.Restore(branch, $"{folder}/{source}");
        return new([.. copies[Copy.Branch]], [.. copies[Copy.MainOverBranch]]);
    }

    /// <summary>By the ids of a source's folder in the three trees. Null: the tree has none.</summary>
    public static Copy Choose(string? atBase, string onBranch, string? onMain) =>
        onBranch == atBase || onBranch == onMain ? Copy.Main : onMain == atBase ? Copy.Branch : Copy.MainOverBranch;
}
