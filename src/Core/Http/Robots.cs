using System.Globalization;

namespace WarHub.Catalog.Core;

/// <summary>robots.txt forbids an address, or could not be read: no answer is not a permission.</summary>
public sealed class RobotsException(string message, Exception? cause = null) : Exception(message, cause);

/// <summary>
/// What a robots.txt asks of this bot (RFC 9309). Groups for crawlers of other names, AI crawlers included, do not bind it.
/// </summary>
public sealed class Robots
{
    private const string OurName = "warhub-catalog-bot";

    private readonly List<Rule> rules = [];

    /// <summary>The site publishes no robots.txt.</summary>
    public static Robots None { get; } = new();

    /// <summary>Seconds between two requests, if the site states them.</summary>
    public double? CrawlDelay { get; private set; }

    public static Robots Parse(string text)
    {
        var groups = new List<Group>();
        var naming = false; // agents in consecutive lines share one group
        foreach (var line in text.Split('\r', '\n'))
        {
            var parts = line.Split('#')[0].Split(':', 2, StringSplitOptions.TrimEntries);
            if (parts is not [var name, var value]) continue;
            var field = name.ToLowerInvariant();
            switch (field)
            {
                case "user-agent":
                    if (!naming) groups.Add(new Group());
                    naming = true;
                    groups[^1].Agents.Add(value);
                    break;
                case "allow" or "disallow" or "crawl-delay" when groups.Count > 0:
                    naming = false;
                    groups[^1].Lines.Add((field, value));
                    break;
            }
        }

        // The longest agent found in our name wins, so "bot" means us too. All groups for it count together.
        var agent = groups.SelectMany(group => group.Agents)
            .Where(named => named != "" && OurName.Contains(named, StringComparison.OrdinalIgnoreCase))
            .MaxBy(named => named.Length) ?? "*";
        var robots = new Robots();
        foreach (var (field, value) in groups.Where(group => group.Agents.Contains(agent, StringComparer.OrdinalIgnoreCase)).SelectMany(group => group.Lines))
            if (field == "crawl-delay") robots.SlowDown(value);
            else if (value != "") robots.rules.Add(new Rule(field == "allow", value));
        return robots;
    }

    /// <summary>The line that forbids this path and query, or null. The longest pattern decides, and at equal length "Allow".</summary>
    public string? Refusal(string pathAndQuery) =>
        rules.Where(rule => Matches(rule.Pattern, pathAndQuery)).MaxBy(rule => (rule.Pattern.Length, rule.Allow)) is { Allow: false } rule
            ? $"Disallow: {rule.Pattern}"
            : null;

    private void SlowDown(string seconds)
    {
        if (double.TryParse(seconds, NumberStyles.Float, CultureInfo.InvariantCulture, out var delay) && double.IsFinite(delay))
            CrawlDelay = Math.Max(CrawlDelay ?? 0, delay);
    }

    /// <summary>"*" stands for any text and "$" at the end for the end; all else is the start of the path, letter by letter.</summary>
    private static bool Matches(string pattern, string path)
    {
        var toTheEnd = pattern.EndsWith("$", StringComparison.Ordinal);
        var pieces = (toTheEnd ? pattern[..^1] : pattern).Split('*');
        if (!path.StartsWith(pieces[0], StringComparison.Ordinal)) return false;
        var at = pieces[0].Length;
        foreach (var piece in pieces.Skip(1))
        {
            var found = path.IndexOf(piece, at, StringComparison.Ordinal);
            if (found < 0) return false;
            at = found + piece.Length;
        }
        if (!toTheEnd || at == path.Length) return true;
        return pieces.Length > 1 && path.EndsWith(pieces[^1], StringComparison.Ordinal); // the last piece was found too early perhaps, and stands at the end as well
    }

    private sealed record Rule(bool Allow, string Pattern);

    private sealed class Group
    {
        public List<string> Agents { get; } = [];
        public List<(string Field, string Value)> Lines { get; } = [];
    }
}
