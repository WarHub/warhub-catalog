using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// Barcodes that shops state for the pots. A shop's row says by the short code which paint it is; the title must agree, and
/// the barcode itself tells the label, because Games Workshop counts its barcodes up. Nobody says which code of a release
/// such a barcode belongs to, so it is given to the release.
/// </summary>
internal static partial class ShopBarcodes
{
    private const string Prefix = "5011921";

    /// <summary>What a title says besides the name of the paint.</summary>
    private static readonly IReadOnlySet<string> OtherWords = new HashSet<string>(StringComparer.Ordinal)
    {
        "citadel", "games", "workshop", "warhammer", "colour", "color", "paint", "paints", "pot", "spray", "primer", "von", "the", "new", "pro", "tone", "tech",
        "air", "base", "layer", "dry", "shade", "contrast", "technical",
    };

    private sealed record ShopRow(string Key, string? Sku, string Ean, string Title)
    {
        public string Shop => Key.Split(':')[0];
    }

    /// <summary>The words that can be the name, and the numbers: "Blackstone Void 1" is not "Blackstone Void 2".</summary>
    private sealed record TitleWords(IReadOnlyList<string> Words, IReadOnlyList<string> Numbers);

    private readonly record struct Place(Pot? Pot, string? Refusal)
    {
        public static implicit operator Place(Pot pot) => new(pot, null);
        public static implicit operator Place(string refusal) => new(null, refusal);
    }

    public static void AddTo(IReadOnlyList<Pot> pots, IReadOnlyList<PaintCode> codes, RosterInputs inputs, ISet<string> refused)
    {
        var paints = pots.ToLookup(pot => pot.ShortCode, StringComparer.Ordinal);
        var shortCodes = codes.ToDictionary(code => code.Number, code => code.ShortCode, StringComparer.Ordinal);
        var owners = pots.SelectMany(BarcodesOf, (pot, ean) => (ean, pot)).ToLookup(owned => owned.ean, owned => owned.pot, StringComparer.Ordinal);
        var otherProducts = inputs.TradeRows.Values.ToLookup(row => Barcode.Canonical(row.Ean), row => row.Name, StringComparer.Ordinal);

        var placed = new List<(string Ean, Pot Pot, string Shop)>();
        foreach (var row in RowsOf(inputs))
        {
            if (ShortCodeOf(row, shortCodes) is not { } shortCode || !paints.Contains(shortCode)) continue;
            var ean = Barcode.Canonical(row.Ean);
            var owner = ean is null ? null : owners[ean].FirstOrDefault();
            if (owner?.ShortCode == shortCode) continue; // Games Workshop says so, too
            var place = ean is null || !ean.StartsWith(Prefix, StringComparison.Ordinal) ? "it is no barcode of Games Workshop"
                : owner is not null ? $"Games Workshop gives it to {owner}"
                : otherProducts[ean].FirstOrDefault() is { } product ? $"Games Workshop gives it to {product}"
                : PlaceOf(row.Title, ean, [.. paints[shortCode]]);
            if (place.Pot is { } pot) placed.Add((ean!, pot, row.Shop));
            else refused.Add($"{row.Key} {row.Title} ({shortCode}) has the barcode {row.Ean}: {place.Refusal}");
        }

        foreach (var barcode in placed.GroupBy(one => one.Ean, StringComparer.Ordinal))
        {
            var claimants = barcode.Select(one => one.Pot).Distinct().ToList();
            if (claimants is [var pot])
                pot.ShopBarcodes[barcode.Key] = [.. barcode.Select(one => one.Shop).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
            else refused.Add($"{barcode.Key}: shops give it to {string.Join(" and to ", claimants.Select(one => one.ToString()).Order(StringComparer.Ordinal))}");
        }
    }

    private static IEnumerable<string> BarcodesOf(Pot pot) => pot.Codes.Select(code => code.Ean).OfType<string>();

    /// <summary>The rows of every shop and archive, without what a person took from them, and the shelf of old pots.</summary>
    private static IEnumerable<ShopRow> RowsOf(RosterInputs inputs)
    {
        var evidence = inputs.Evidence.Where(source => source.Key is not (GwRoster.Trade or GwRoster.Storefront)).SelectMany(source => source.Value)
            .Where(row => row is { Manufacturer: "games-workshop", Ean: not null } && !IsRejected(row))
            .Select(row => new ShopRow(row.Key, row.Sku, row.Ean!, row.Name));
        var shelf = (inputs.Shelf?.Items ?? []).SelectMany(item => item.Ean.Split(';'), (item, ean) =>
            new ShopRow($"{item.Store}:{item.Url.TrimEnd('/').Split('/')[^1]}", item.Sku, ean, item.Name));
        return evidence.Concat(shelf);

        bool IsRejected(Observation row) =>
            inputs.RejectEans.GetValueOrDefault(row.Key) is { } rejected
            && rejected.Select(Barcode.Canonical).Contains(Barcode.Canonical(row.Ean), StringComparer.Ordinal);
    }

    /// <summary>
    /// The short code stands in the shop's own number (GWS21-25, GW-62-02-80, 24-14-24ML) or alone in the title. Or the shop's number
    /// is Games Workshop's code, perhaps with the two digits of a pack behind it.
    /// </summary>
    private static string? ShortCodeOf(ShopRow row, IReadOnlyDictionary<string, string> shortCodes)
    {
        var sku = row.Sku?.Trim() ?? "";
        if (ShortCodeInSku().Match(sku) is { Success: true } inSku) return inSku.Groups[1].Value;
        if (CodeInSku().Match(sku) is { Success: true } code && shortCodes.TryGetValue(code.Groups[1].Value, out var ofCode)) return ofCode;
        return ShortCodeInTitle().Matches(row.Title).Select(match => match.Value).Distinct(StringComparer.Ordinal).ToList() is [var only] ? only : null;
    }

    /// <param name="paint">The releases with the short code that the row states.</param>
    private static Place PlaceOf(string title, string ean, IReadOnlyList<Pot> paint)
    {
        var words = WordsOf(title);
        var fits = paint.Where(pot => pot.FormerNames.Prepend(pot.Name).Any(name => IsSameName(WordsOf(name), words))).ToList();
        if (fits.Count == 0) return $"the paint of this short code is {string.Join(" or ", paint.Select(pot => pot.Name).Distinct(StringComparer.Ordinal))}";

        var older = paint.Where(pot => pot.Brand == GwRoster.Citadel).ToList();
        var newer = paint.Where(pot => pot.Brand == GwRoster.Warhammer).ToList();
        if (older.Count > 0 && newer.Count > 0)
        {
            var lastOld = older.SelectMany(BarcodesOf).Max(StringComparer.Ordinal) ?? "";
            var firstNew = newer.SelectMany(BarcodesOf).Min(StringComparer.Ordinal) ?? "~"; // behind every digit
            var (isOld, isNew) = (string.CompareOrdinal(ean, lastOld) < 0, string.CompareOrdinal(ean, firstNew) > 0);
            if (isOld == isNew || string.CompareOrdinal(lastOld, firstNew) > 0)
                return "Games Workshop's barcodes do not tell whether it is the Citadel pot or the Warhammer Colour one";
            fits = [.. fits.Where(pot => pot.Brand == (isOld ? GwRoster.Citadel : GwRoster.Warhammer))];
        }
        if (Sizes.PotsMl(title) is { Count: > 0 } sizes) fits = [.. fits.Where(pot => pot.SizeMl is { } size && sizes.Contains(size))];
        if (fits.Count > 1 && PaintSets.Labelled(title) is { } set) fits = [.. fits.Where(pot => pot.Set == set)];
        // The short code is the trade files', so where the title leaves two pots, it means the one that they have.
        if (fits.Count > 1 && fits.Any(pot => pot.Codes.Count > 0)) fits = [.. fits.Where(pot => pot.Codes.Count > 0)];
        return fits is [var one] ? one : $"{fits.Count} releases have this name, size, set and age";
    }

    private static TitleWords WordsOf(string title)
    {
        var text = ShortCodeInTitle().Replace(Sizes.WithoutPots(title), " ").ToLowerInvariant();
        var words = Word().Matches(text).Select(word => word.Value).ToLookup(word => word.All(char.IsAsciiDigit));
        return new(
            [.. words[false].Where(word => !OtherWords.Contains(word))],
            [.. words[true].Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]);
    }

    /// <summary>One can say more than the other, or spell it in another way: "Catachan Fleshtone" is Catachan Flesh.</summary>
    private static bool IsSameName(TitleWords one, TitleWords other) =>
        one.Words.Count > 0 && other.Words.Count > 0 && one.Numbers.SequenceEqual(other.Numbers, StringComparer.Ordinal)
        && (one.Words.All(word => other.Words.Contains(word, StringComparer.Ordinal)) || other.Words.All(word => one.Words.Contains(word, StringComparer.Ordinal))
            // That is enough to catch a wrong short code.
            || NameKey.Likeness(string.Join(' ', one.Words), string.Join(' ', other.Words)) >= 0.8);

    [GeneratedRegex(@"\A(?:GWS|GW-)?([0-9]{2}-[0-9]{2,3})(?:-[0-9]+(?:ML)?)?\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex ShortCodeInSku();
    [GeneratedRegex(@"\A([0-9]{11})(?:[0-9]{2})?\z", RegexOptions.CultureInvariant)] private static partial Regex CodeInSku();
    [GeneratedRegex(@"(?<![0-9-])[0-9]{2}-[0-9]{2,3}(?![0-9-])", RegexOptions.CultureInvariant)] private static partial Regex ShortCodeInTitle();
    [GeneratedRegex("[a-z0-9]+", RegexOptions.CultureInvariant)] private static partial Regex Word();
}
