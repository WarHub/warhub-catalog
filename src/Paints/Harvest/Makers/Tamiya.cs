using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// A title is <c>ACRYLIC PAINT MINI X-20A THINNER (10ml)</c>. The shop's number is of the item, and the code on the bottle
/// stands in the title. Shops state barcodes by the item number.
/// </summary>
internal static partial class Tamiya
{
    public static void Read(BrandReading brand)
    {
        // One code is in several ranges, and a larger bottle is a paint of its own, with the size in its name.
        brand.Find = paint => paint.VolumeMl is not null ? null
            : brand.Archive.WithCode(paint.ProductCode).FirstOrDefault(held => held.Details.Set == paint.Set && !held.Name.EndsWith(" ml", StringComparison.Ordinal));
        brand.Read(brand.Rows("mfr-tamiya"), (row, page) =>
        {
            var title = Title().Match(page.Name);
            var paint = brand.Placed(row, page with { ProductCode = title.Groups["code"].Value });
            if (!title.Success || paint.Set.Length == 0) return "a marker, a palette, a stick or a tool, not a paint of a range";
            paint = paint with { Name = NameIn(title.Groups["name"].Value, brand.Rules), ItemNumber = page.ProductCode };
            return paint.Name.EndsWith("hinner", StringComparison.Ordinal) ? Thinner(paint, title.Groups["ml"]) : paint;
        });
    }

    public static void AddBarcodes(BrandReading brand)
    {
        var stated = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var holders = new Dictionary<string, string>(StringComparer.Ordinal);
        // A barcode stays with the item that is first said to have it. A shop may give TS-67 the one of TS-66.
        foreach (var row in brand.StoreItems)
        {
            var item = ItemInName().Match(row.Name) is { Success: true } named ? named.Groups[1].Value : ItemNumber().Match(row.Sku).Groups[1].Value;
            // Of the short barcodes only the first digits tell that they are Japanese.
            if (item.Length == 0 || Barcode.Canonical(row.Ean) is not { } barcode || !Block().IsMatch(barcode) || !holders.TryAdd(barcode, item) && holders[barcode] != item) continue;
            if (stated.TryGetValue(item, out var known)) known.Add(barcode);
            else stated.Add(item, [barcode]);
        }
        foreach (var entry in brand.Added.Concat(brand.Known.Values))
            if (stated.TryGetValue(entry.Paint.ItemNumber ?? entry.Paint.ProductCode ?? "", out var barcodes))
            {
                var item = entry.Paint.ItemNumber ?? entry.Paint.ProductCode;
                // The newest labels have numbers of their own, and the older ones hold the item number.
                var sorted = barcodes.Distinct(StringComparer.Ordinal).OrderBy(barcode => !IsNewLabel(barcode)).ThenBy(barcode => barcode.Length == 13 && barcode[7..12] == item).ToList();
                entry.Paint = entry.Paint with { Ean = sorted[0], AdditionalEans = sorted[1..] };
            }
    }

    /// <summary>Thinners are sold in several sizes under one code. The usual bottle of a range has no size in its name.</summary>
    private static Addition Thinner(Addition paint, Group size)
    {
        if (paint.Name == "Thinner") paint = paint with { Name = "Acrylic thinner" };
        if (!size.Success || (paint.Set, size.Value) is ("Enamels Gloss", "10") or ("Lacquer Paint", "10") or ("Acrylics Gloss", "23")) return paint;
        return paint with { Name = $"{paint.Name} {size.Value} ml", VolumeMl = int.Parse(size.ValueSpan, CultureInfo.InvariantCulture), Container = Container.Bottle };
    }

    /// <summary>"DARK GREEN(IJN)" is "Dark green (IJN)".</summary>
    private static string NameIn(string title, PaintMakerHarvest rules)
    {
        var text = NoSpaceBefore().Replace(title, " (").Replace("GRREY", "GREY", StringComparison.Ordinal);
        text = SemiGloss().Replace(JapaneseInitials().Replace(text, "J.$1."), "semi-gloss");
        var name = Word().Replace(text, word => rules.Words.FirstOrDefault(proper => proper.Equals(word.Value, StringComparison.OrdinalIgnoreCase)) ?? word.Value.ToLowerInvariant());
        return char.ToUpperInvariant(name[0]) + name[1..];
    }

    private static bool IsNewLabel(string barcode) => barcode.Length == 13 && string.CompareOrdinal(barcode[..12], "495034406830") >= 0 && string.CompareOrdinal(barcode[..12], "495034407700") < 0;

    [GeneratedRegex(@"^(?:ACRYLIC (?:PAINT )?(?:MINI )?|DECORATION COLOR )?(?<code>(?:XF|X|LP|TS|AS|PS|D)-[0-9]+A?) (?<name>.+?)(?: ?\((?<ml>[0-9]+)ml\))?\z", RegexOptions.CultureInvariant)] private static partial Regex Title();
    [GeneratedRegex(@"(?<=\w)\(", RegexOptions.CultureInvariant)] private static partial Regex NoSpaceBefore();
    [GeneratedRegex(@"\bJ\. ?([AN])\.", RegexOptions.CultureInvariant)] private static partial Regex JapaneseInitials();
    [GeneratedRegex(@"\bsemi gloss\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex SemiGloss();
    [GeneratedRegex("[A-Za-z.]+", RegexOptions.CultureInvariant)] private static partial Regex Word();
    [GeneratedRegex(@"^Tamiya ([0-9]{5})\b", RegexOptions.CultureInvariant)] private static partial Regex ItemInName();
    [GeneratedRegex(@"^(?:TAM-?)?([0-9]{5})\z", RegexOptions.CultureInvariant)] private static partial Regex ItemNumber();
    [GeneratedRegex(@"^(?:4950344[0-9]{6}|4[59][0-9]{6})\z", RegexOptions.CultureInvariant)] private static partial Regex Block();
}
