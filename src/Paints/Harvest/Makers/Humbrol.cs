using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// A title is <c>Acrylic Dropper Bottle - 33: Black - Matt - 14ml</c>. The number means a paint only within its form, such
/// as the tins or the droppers, and the finish parts each form into sets.
/// </summary>
internal static partial class Humbrol
{
    private const string Acrylics = "Humbrol Acrylics";

    public static void Read(BrandReading brand)
    {
        brand.Find = paint => Numbered(brand, FormOf(paint.Set), paint.ProductCode);
        // The acrylics come first, because they follow the older pots.
        var rows = brand.Rows("mfr-humbrol").OrderBy(row => row.Sku?.StartsWith("DB", StringComparison.Ordinal) != true).ThenBy(row => row.Sku, StringComparer.Ordinal);
        brand.Read(rows, (row, page) =>
        {
            if (Bundle().IsMatch(page.ProductCode ?? "")) return "the shop's own bundle, several products at one price";
            var paint = brand.Placed(row, page).WithSize(row);
            if (paint.Set.Length == 0) return "an item number of no known form";
            return Title().Match(page.Name) is { Success: true } title ? InForm(brand, paint, title) : paint with { Name = NameOf(page.Name) };
        });
        foreach (var same in brand.Added.GroupBy(entry => (FormOf(entry.Paint.Set), entry.Paint.ProductCode)).Where(same => same.Skip(1).Any()).ToList())
        {
            var (first, others) = (same.First(), same.Skip(1).ToList());
            first.Paint = first.Paint with { AdditionalItemNumbers = [.. others.Select(entry => entry.Paint.ItemNumber!)] };
            brand.Added.RemoveAll(others.Contains);
        }
        // The shop has every paint that is still made, by its number. Of the others the maker's old lists may say more.
        foreach (var paint in brand.Archive.Paints.Where(paint => paint.ProductCode is not null && !brand.IsOnSale(paint) && !brand.Listed.Any(listed => listed.ProductCode == paint.ProductCode && listed.Set == paint.Details.Set)))
        {
            // The same number is another product in another form.
            var entry = brand.Added.Find(added => added.Paint.ProductCode == paint.ProductCode && FormOf(added.Paint.Set) == FormOf(paint.Details.Set)) ?? brand.HeldEntryOf(paint);
            entry.Paint = entry.Paint.Or(new() { Name = "", Set = "", ProductCode = paint.ProductCode, Status = Status.SuspectedDiscontinued, SourceUrl = "https://uk.humbrol.com", Source = "mfr-humbrol" });
        }
    }

    private static Addition InForm(BrandReading brand, Addition paint, Match title)
    {
        var (what, number, name) = (title.Groups["what"].Value, title.Groups["number"].Value, title.Groups["name"].Value);
        var finish = what.Contains("Metal Cote", StringComparison.Ordinal) ? "Metal Cote" : brand.Rules.Paints.GetValueOrDefault(paint.ProductCode!)?.Finish ?? title.Groups["finish"].Value;
        if (what.Contains("Varnish", StringComparison.Ordinal) || name.EndsWith("Varnish", StringComparison.Ordinal))
        {
            if (finish.Length == 0) finish = name; // "Acrylic Varnish - 135: Satin"
            name = $"{finish} Varnish";
        }
        else if (what.Contains("Primer", StringComparison.Ordinal)) name = $"{name} Primer";
        else if (title.Groups["rlm"].Success) name = $"{title.Groups["rlm"].Value} {name}";
        name = Rlm().Replace(name, "RLM $1 ");
        if (name.EndsWith($" {finish}", StringComparison.Ordinal)) name = name[..^(finish.Length + 1)];
        var (isSpray, isPot) = (paint.Container == Container.Spray, paint.Container == Container.Pot);
        var code = isSpray ? "S" + number : number;
        return paint with
        {
            Name = name,
            Set = isSpray ? paint.Set : $"{paint.Set} - {(finish == "Metallic" ? "Metallics" : finish)}",
            ProductCode = code,
            ItemNumber = paint.ProductCode,
            Finish = finish switch { "Matt" => "Matte", "Satin" or "Gloss" => finish, _ => null },
            Metallic = finish is "Metallic" or "Metal Cote" ? true : null,
            Status = isPot ? Status.Discontinued : null,
            SupersededBy = isPot ? DropperOf(brand, code) : null,
        };
    }

    /// <summary>The acrylic that took the place of a pot: one of the archive, or one that this harvest adds.</summary>
    private static string? DropperOf(BrandReading brand, string code) =>
        Numbered(brand, Acrylics, code)?.Id
        ?? brand.Added.Select(entry => entry.Paint).Where(paint => FormOf(paint.Set) == Acrylics && paint.ProductCode == code).Select(paint => $"{paint.Name}|{paint.Set}").FirstOrDefault();

    /// <summary>The name of a wash, a powder or a varnish, which have no number.</summary>
    private static string NameOf(string title)
    {
        var name = title.Without(AroundUnnumbered());
        return name.StartsWith("Clear Varnish - ", StringComparison.Ordinal) ? $"{name["Clear Varnish - ".Length..]} Clear Varnish" : name;
    }

    private static Paint? Numbered(BrandReading brand, string form, string? code) => brand.Archive.WithCode(code).FirstOrDefault(paint => FormOf(paint.Details.Set) == form);

    private static string FormOf(string set) => set.Without(Finish());

    [GeneratedRegex(@"^(?<what>(?:Acrylic|Enamel|Primer)[A-Za-z ]*?)(?::| -) (?<number>[0-9]+)(?: \((?<rlm>RLM [0-9]+)\))?(?::| -) (?<name>.+?)(?: - (?<finish>Matt|Satin|Gloss|Metallic|Metal Cote))? - \(?[0-9]+ml\b.*\z", RegexOptions.CultureInvariant)] private static partial Regex Title();
    [GeneratedRegex("^(?:BUNDLE|MBUN)", RegexOptions.CultureInvariant)] private static partial Regex Bundle();
    [GeneratedRegex("^RLM ?([0-9]+): ", RegexOptions.CultureInvariant)] private static partial Regex Rlm();
    [GeneratedRegex(@"^(?:Enamel Wash|Weathering Powder) - | - [0-9]+ml\z", RegexOptions.CultureInvariant)] private static partial Regex AroundUnnumbered();
    [GeneratedRegex(@" - (?:Gloss|Matt|Satin|Metallics|Metal Cote)\z", RegexOptions.CultureInvariant)] private static partial Regex Finish();
}
