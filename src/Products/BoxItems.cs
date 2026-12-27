using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>What a box holds, in the words of its source: for each item what the line gives of code, name and count.</summary>
internal static partial class BoxItems
{
    private static readonly char[] AroundNames = [' ', '-', '–', '—', '.', '*'];

    /// <summary>The first way of telling that gives anything, and only that one: two lists of one box do not add up.</summary>
    public static (IReadOnlyList<BoxItem> Items, ContentsFrom? From) Of(Statements rows, string? description, string? sku, string name)
    {
        if (rows.Hint("contentSkus").Texts is { Count: > 0 } codes) return ([.. codes.Select(code => new BoxItem { Code = code })], ContentsFrom.Stated);
        if (InProse(description ?? "") is { Count: > 0 } listed) return (listed, ContentsFrom.Description);
        if (InLines(rows.Hint("contentLines").Texts) is { Count: > 0 } lines) return (lines, ContentsFrom.Description);
        if (rows.Hint("contentNames").Texts is { Count: > 1 } names) return ([.. names.Select(Named)], ContentsFrom.Description);
        if (rows.Hint("contentCodes").Texts is { Count: > 0 } found) return ([.. found.Select(code => new BoxItem { Code = code })], ContentsFrom.Description);
        // A case of one paint has the number of the single pot, without its ending.
        if (sku is not null && Case().IsMatch(sku.Trim()) && PackOf().IsMatch(name)) return ([new BoxItem { Code = $"{sku.Trim()}-S" }], ContentsFrom.Sku);
        return ([], null);
    }

    /// <summary>
    /// The list in a description of AK, which is the only one that prints codes: "- 2x AK11001 - White". One code alone is a
    /// hint at another product. An item may come twice; the box has two of it.
    /// </summary>
    private static List<BoxItem> InProse(string description)
    {
        // The whole text comes again in Spanish, in a second block.
        var blocks = LanguageBlock().Matches(description);
        var english = blocks.Count > 1 ? description[..blocks[1].Index] : description;
        var lines = LineEnd().Replace(ListItem().Replace(english, "\n- "), "\n").Split('\n').Select(line => Html.Decode(Tag().Replace(line, "")).Trim());
        // What a box does not hold is listed in the same way, below such a line. "Box not included" is no such line.
        var items = lines.TakeWhile(line => !NotInTheBox().IsMatch(line)).Select(line => AkItem().Match(line)).Where(item => item.Success)
            .Select(item => new BoxItem { Code = item.Groups["code"].Value, Name = item.Groups["name"].Success ? item.Groups["name"].Value.Trim() : null, Quantity = Count(item.Groups["count"]) }).ToList();
        return items.DistinctBy(item => item.Code, StringComparer.Ordinal).Count() > 1 ? items : [];
    }

    /// <summary>The short lines of a page. An item has a count or a code; where none has, the lines behind a hyphen are the items.</summary>
    private static List<BoxItem> InLines(IReadOnlyList<string> lines)
    {
        var items = lines.Select(InLine).OfType<BoxItem>().ToList();
        if (items.Count == 0) items = [.. lines.Where(line => line.StartsWith("- ", StringComparison.Ordinal)).Select(line => new BoxItem { Name = line[2..].Trim() })];
        return items.Count > 1 ? items : [];
    }

    private static BoxItem? InLine(string printed)
    {
        var line = printed.TrimStart('-', '*', '•', ' ').Trim();
        if (AboutTheBox().IsMatch(line)) return null;
        var count = CountFirst().Match(line);
        line = line[count.Length..];
        var code = CodeFirst().Match(line);
        var name = Size().Replace(line[code.Length..], "").Trim(AroundNames);
        if (!code.Success)
        {
            code = CodeLast().Match(name);
            if (code.Success) name = name[..code.Index].Trim(AroundNames);
        }
        var item = new BoxItem { Code = code.Success ? code.Groups[1].Value : null, Name = name, Quantity = Count(count.Groups[1]) };
        return name.Length > 0 && (item.Code is not null || item.Quantity > 0) ? item : null;
    }

    private static BoxItem Named(string printed)
    {
        var line = printed.StartsWith("- ", StringComparison.Ordinal) ? printed[2..] : printed;
        var count = CountFirst().Match(line);
        return new() { Name = Pigments().Replace(line[count.Length..], ""), Quantity = Count(count.Groups[1]) };
    }

    private static int? Count(Group digits) => digits.Success ? int.Parse(digits.Value, CultureInfo.InvariantCulture) : null;

    private const RegexOptions AnyCase = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;

    [GeneratedRegex(@"<span[^>]*class=""[^""]*collapseomatic", AnyCase)] private static partial Regex LanguageBlock();
    [GeneratedRegex(@"<li\b[^>]*>", AnyCase)] private static partial Regex ListItem();
    [GeneratedRegex(@"</(?:li|p|ul|ol|div|h[1-6])\s*>|<br\s*/?>", AnyCase)] private static partial Regex LineEnd();
    [GeneratedRegex("<[^>]+>", RegexOptions.CultureInvariant)] private static partial Regex Tag();
    [GeneratedRegex(@"(?<!\bbox\s+)not\s+included|no\s+incluid|optional\s+material", AnyCase)] private static partial Regex NotInTheBox();
    [GeneratedRegex(@"^[-*•]\s*(?:(?<count>[0-9]+)\s*[xX×]\s*)?(?<code>(?:AK(?:ABT|AD|G|MQ?)?|ABT(?:PF?)?|RCM?)[0-9]{2,6})(?:(?:\s*[,;:\-–—]\s*|\s+)(?<name>\S.*))?\z", RegexOptions.CultureInvariant)] private static partial Regex AkItem();

    // "Contains 6x 17ml", "8 x 18 ml/0.6 fl oz", "Ref. 26.235": how many of what size, or the number of the box itself.
    [GeneratedRegex(@"[0-9]\s?[xX×]\s?[0-9]+\s?ml|^ref\.?\s*[0-9.]+\z", AnyCase)] private static partial Regex AboutTheBox();
    // "1x Forest Green", "1x 1606 Gold", "1x 4BO", but not "2x35 g".
    [GeneratedRegex(@"^([0-9]{1,2})\s?[xX×]\s*(?=[^0-9]|[0-9]{3}|[0-9][A-Za-z])", RegexOptions.CultureInvariant)] private static partial Regex CountFirst();
    // "ref. 1761 Pigments", "72.098 Elven Flesh", "MMP-009 Olivgrun RAL 6003".
    [GeneratedRegex(@"^(?:ref\.?\s*)?([0-9]{2}\.[0-9]{3,4}|[0-9]{3,5}|[A-Z]{3}-[0-9]{3})(?![0-9.])\s*[-–—:]?\s*(?=[^0-9])", AnyCase)] private static partial Regex CodeFirst();
    [GeneratedRegex(@"\s([0-9]{2}\.[0-9]{3,4}|[0-9]{3,5})\z", RegexOptions.CultureInvariant)] private static partial Regex CodeLast();
    [GeneratedRegex(@"\s*\b[0-9]+(?:[.,][0-9]+)?\s?(?:ml|g)\b\.?", AnyCase)] private static partial Regex Size();
    // Kimera prints the pigments before a name, "PBR25, PBK7 – Smoke", or a price group after it, "Dark Ochre – Series 3 (PBR 48)".
    [GeneratedRegex(@"^P[A-Z]+[0-9]+(?:[:.][0-9])?(?:, P[A-Z]+[0-9]+(?:[:.][0-9])?)* – | – Series [0-9]\b.*\z", RegexOptions.CultureInvariant)] private static partial Regex Pigments();
    [GeneratedRegex(@"\ASFP3-N[0-9]{3}\z", RegexOptions.CultureInvariant)] private static partial Regex Case();
    [GeneratedRegex(@"\(pack of [0-9]+\)\s*\z", AnyCase)] private static partial Regex PackOf();
}
