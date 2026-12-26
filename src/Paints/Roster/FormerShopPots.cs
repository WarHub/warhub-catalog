using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// Pots of the shop that Games Workshop had until 2020. Its pages name codes, sizes and whole paints that the trade files are
/// too young to have. When a page went up says nothing about the pot, so it dates nothing.
/// </summary>
internal static partial class FormerShopPots
{
    private const string SprayCodes = "992099";

    /// <summary>What the pages of one code say.</summary>
    private sealed record FormerPot(string Code, string Name, string? Set, int? SizeMl);

    /// <summary>
    /// A code goes to the one Citadel release that its pages fit. When none fits and the set is known, it is a release of its own:
    /// an earlier size, or a paint that was gone before 2020.
    /// </summary>
    public static void AddTo(List<Pot> pots, IEnumerable<Observation> rows, ISet<string> refused)
    {
        var known = pots.SelectMany(pot => pot.Codes).Select(code => code.Number).ToHashSet(StringComparer.Ordinal);
        var named = pots.Where(pot => pot.Brand == GwRoster.Citadel).SelectMany(KeysOf, (pot, key) => (Key: key, Pot: pot)).ToList();
        var unknown = rows.Where(row => row.Sku is { } code && PotCode().IsMatch(code) && !known.Contains(code)).GroupBy(row => row.Sku!, StringComparer.Ordinal);
        foreach (var pages in unknown.OrderBy(pages => pages.Key, StringComparer.Ordinal))
        {
            if (Read(pages.Key, [.. pages], refused) is not { } former) continue;

            var key = NameKey.Letters(former.Name);
            var alike = named.Where(one => one.Key == key && (former.Set is null || one.Pot.Set == former.Set)).Select(one => one.Pot).ToList();
            var set = former.Set ?? (alike.Select(pot => pot.Set).Distinct(StringComparer.Ordinal).ToList() is [var only] ? only : null);
            var fits = alike.Count > 0
                ? alike.Where(pot => former.SizeMl is null || pot.SizeMl is null || pot.SizeMl == former.SizeMl).ToList()
                // Names have grown: Stormshield is Stormshield Satin Varnish now.
                : named.Where(one => one.Key.StartsWith(key, StringComparison.Ordinal) && one.Pot.Set == set && one.Pot.SizeMl == former.SizeMl)
                    .Select(one => one.Pot).Distinct().ToList();

            if (fits is [var fit]) fit.FormerShopCodes.Add(former.Code);
            else if (fits.Count > 1 || set is null)
                refused.Add($"{former.Code} {former.Name}: a page of the former shop fits {(fits.Count == 0 ? "no release" : string.Join(" and ", fits))}");
            else
            {
                var added = new Pot(GwRoster.Citadel, alike.FirstOrDefault()?.ShortCode ?? former.Code, set, former.SizeMl, [])
                {
                    Name = former.Name,
                    NameSource = NameSource.Archive,
                    Withdrawal = new(StatusBasis.GwTrade, null), // no trade file has it
                    Successor = alike is [var newer] ? newer : null,
                };
                added.FormerShopCodes.Add(former.Code);
                pots.Add(added);
                named.Add((key, added));
            }
        }
    }

    private static FormerPot? Read(string code, IReadOnlyList<Observation> pages, ISet<string> refused)
    {
        var name = BareName(pages[0].Name);
        var sets = code.StartsWith(SprayCodes, StringComparison.Ordinal) ? ["Spray"]
            : pages.SelectMany(SetsOn).Distinct(StringComparer.Ordinal).ToList();
        var sizes = pages.SelectMany(SizesOn).Distinct().ToList();
        if (sets.Count < 2 && sizes.Count < 2) return new(code, name, sets.FirstOrDefault(), sizes is [var size] ? size : null);
        refused.Add($"{code} {name}: the pages of the former shop have it as {string.Join(" and ", [.. sets, .. sizes.Select(ml => $"{ml} ml")])}");
        return null;
    }

    private static IEnumerable<string> KeysOf(Pot pot) => pot.FormerNames.Prepend(pot.Name).Select(name => NameKey.Letters(BareName(name))).Distinct(StringComparer.Ordinal);

    /// <summary>The former shop put sizes and warehouses in brackets: "Layer: Hashut Copper (Lenton)".</summary>
    private static string BareName(string title) => Names.WithoutNotes(SprayOrBrackets().Replace(title, " "));

    private static IEnumerable<string> SetsOn(Observation page) =>
        PaintSets.Labelled(page.Name) is { } set ? [set]
        : page.Hints["shelves"].Texts.Select(shelf => Shelf().Match(shelf)).Where(shelf => shelf.Success).Select(shelf => shelf.Groups[1].Value);

    private static IEnumerable<int> SizesOn(Observation page) =>
        page.Hints["volumeMl"].Number is { } stated ? [(int)stated]
        : Sizes.PotsMl(page.Name) is { Count: > 0 } sizes ? sizes
        : SizeInAddress().Matches(page.Url ?? "").Select(size => int.Parse(size.Groups[1].Value, CultureInfo.InvariantCulture));

    [GeneratedRegex(@"\A(?:991899|992099)[0-9]{5}\z", RegexOptions.CultureInvariant)] private static partial Regex PotCode();
    [GeneratedRegex(@"\ASpray:|\([^)]*\)", RegexOptions.CultureInvariant)] private static partial Regex SprayOrBrackets();
    [GeneratedRegex(@"(?:Paint by Type - |\A)(Air|Base|Contrast|Dry|Layer|Shade|Technical)\b", RegexOptions.CultureInvariant)] private static partial Regex Shelf();
    [GeneratedRegex(@"-([0-9]{2,3})ML\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex SizeInAddress();
}
