using System.Text;
using WarHub.Catalog.Core;
using WarHub.Catalog.Paints;
using WarHub.Catalog.Products;

namespace WarHub.Catalog.Cli;

/// <summary>What a run of <c>integrate</c> did. What a failed stage would have said is null.</summary>
public sealed class Night(CarryOver carryOver)
{
    public CarryOver CarryOver => carryOver;
    public RosterResult? Rosters { get; set; }
    public ProductResult? Products { get; set; }
    public GuardReport? Guard { get; set; }
    public CheckReport? Check { get; set; }
    public string? Coverage { get; set; }
    public List<FailedStage> Failed { get; } = [];

    /// <summary>A person has to look at it before it is merged.</summary>
    public bool IsBad => Failed.Count > 0 || Guard is { IsLoss: true } || Check is { Problems.Count: > 0 };
}

public sealed record FailedStage(string Name, string Message);

/// <summary>The text of the bot's pull request, in Markdown: first what a person has to look at, last the tables.</summary>
public static class Body
{
    private const int LinesShown = 10;
    private static readonly Status[] Columns = [Status.Current, Status.Upcoming, Status.SuspectedDiscontinued, Status.Discontinued];

    /// <param name="runUrl">Where people can read the log.</param>
    /// <param name="trigger">What started the run, in GitHub's words: <c>schedule</c>.</param>
    /// <param name="reading">How the jobs that read ended, in GitHub's words: <c>success</c>, <c>failure</c> or <c>cancelled</c>.</param>
    public static string Of(Night night, string? runUrl, string? trigger, string? reading)
    {
        string?[] sections =
        [
            Head(runUrl, trigger, reading), Failures(night.Failed), Products(night.Products), Guard(night.Guard), Checks(night.Check), CarryOver(night.CarryOver),
            Rosters(night.Rosters), night.Coverage,
        ];
        return string.Join("\n\n", sections.OfType<string>().Select(section => section.Trim('\n'))) + "\n";
    }

    private static string Head(string? runUrl, string? trigger, string? reading)
    {
        var text = new StringBuilder("What shops and makers list today, and the products that follow from it.");
        if (runUrl is not null) text.Append("\n\n**Run:** ").Append(runUrl);
        if (trigger is not null) text.Append("\n\n**Trigger:** ").Append(trigger);
        if (reading is "failure" or "cancelled") text.Append("\n\n:warning: A group of sources failed or was cut off. The page of the run says which.");
        return text.ToString();
    }

    private static string? Failures(IReadOnlyList<FailedStage> failed) => failed.Count == 0 ? null
        : $"""
        ### :rotating_light: Failed: {string.Join(", ", failed.Select(stage => stage.Name))}

        The evidence was saved before and is good. The files of these stages are still those of `main`. Do not merge until this is understood.

        {string.Join("\n\n", failed.Select(stage => $"**{stage.Name}**\n\n```\n{Shown(stage.Message.ReplaceLineEndings("\n").Split('\n'))}\n```"))}
        """;

    private static string? Products(ProductResult? made) => made is null ? null
        : $"""
        ### Products

        {StageFiles.Summary(made)}

        What waits for a person is in `data/review/conflicts.yaml`, `categorize.yaml` and `supersession-proposals.yaml`. None of it stops a merge.
        """;

    private static string? Guard(GuardReport? guard) => guard switch
    {
        null => null,
        { IsLoss: true } => $"### :rotating_light: Barcodes: published ones are gone\n\nNo record holds them any more. Do not merge before each is found again or declared in `data/catalog/withdrawn-eans.yaml`.\n\n{Sections(guard)}",
        { Findings.Count: > 0 } => $"### Barcodes: some moved, none is lost\n\n{Sections(guard)}",
        _ => "### Barcodes: none moved",
    };

    /// <summary>Under headings that stand below those of this text.</summary>
    private static string Sections(GuardReport guard) => string.Join("\n\n", guard.Sections.Select(section => $"#### {section.Heading}\n\n{Shown(section.Lines)}"));

    private static string? Checks(CheckReport? check)
    {
        if (check is null) return null;
        var text = check.Problems.Count == 0 ? "### Data checks: passed"
            : $"### :rotating_light: Data checks: failed\n\nDo not merge until this is understood.\n\n{Bullets(check.Problems)}";
        return check.Notices.Count == 0 ? text : $"{text}\n\nTo look at some time:\n\n{Bullets(check.Notices)}";
    }

    private static string CarryOver(CarryOver sources)
    {
        var text = sources.Carried.Count == 0 ? "### Sources carried over: none"
            : $"### Sources carried over\n\nThis run brought nothing new of these sources, and the branch held changes to them that `main` does not have, so their evidence is the branch's. That is expected of a source that is read once a week. Of any other, `data/review/acquisition-health.md` says why.\n\n{Names(sources.Carried)}";
        return sources.Kept.Count == 0 ? text
            : $"{text}\n\nThe branch had changed these too, but `main` has changed them since, so `main`'s evidence stands:\n\n{Names(sources.Kept)}";
    }

    private static string? Rosters(RosterResult? made)
    {
        if (made is null) return null;
        var rows = made.Rosters.OrderBy(brand => brand.Key, StringComparer.Ordinal).Select(brand =>
            $"| {brand.Key} | {brand.Value.Releases.Count} | {string.Join(" | ", Columns.Select(status => brand.Value.Releases.Count(release => release.Status == status)))} |");
        var text = $"""
            ### Paints of Games Workshop

            | brand | releases | {string.Join(" | ", Columns.Select(status => Core.Json.WordOf(status)))} |
            |---|---:|{string.Concat(Columns.Select(_ => "---:|"))}
            {string.Join('\n', rows)}
            """;
        return made.Refused.Count == 0 ? text : $"{text}\n\nLeft out, because the sources contradict each other or do not say enough:\n\n{Bullets(made.Refused)}";
    }

    private static string Names(IEnumerable<string> sources) => string.Join('\n', sources.Select(source => $"- `{source}`"));

    private static string Bullets(IEnumerable<object> lines) => Shown([.. lines.Select(line => $"- {line}")]);

    /// <summary>GitHub takes no more than 65,536 characters. The log has the rest.</summary>
    private static string Shown(IReadOnlyList<string> lines) =>
        string.Join('\n', lines.Count <= LinesShown ? lines : lines.Take(LinesShown).Append($"- and {lines.Count - LinesShown} more in the log of the run"));
}
