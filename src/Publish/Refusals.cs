using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Publish;

/// <summary>
/// What may not be published although every file can be read: links that lead nowhere, and ids that would mislead those who
/// keep them. Nothing here asks the two catalogs to agree. What a single value may look like is said by the schemas.
/// </summary>
public static partial class Refusals
{
    private const string Former = "former";

    public static IEnumerable<Problem> Of(PublishInputs inputs) =>
    [
        .. inputs.Products.SelectMany(product => UnknownWords(product, inputs.Taxonomy)),
        .. RepeatedBrands(inputs.Brands),
        .. inputs.Brands.SelectMany(brand => LifeOf(brand, inputs.Brands)),
        .. inputs.Brands.SelectMany(Ids),
        .. inputs.Brands.SelectMany(brand => brand.Paints.SelectMany(paint => FaultsOf(paint).Select(fault => Fault(brand, $"{paint.Id}: {fault}")))),
        .. Succession(inputs.Brands),
        .. inputs.SetContents.SelectMany(file => Counts(file.Key, file.Value)),
    ];

    private static IEnumerable<Problem> UnknownWords(Product product, Taxonomy words) =>
        product.GameSystems.Where(game => !words.Games.ContainsKey(game)).Select(game => $"game '{game}'")
            .Concat(product.Settings.Where(setting => !words.Settings.ContainsKey(setting)).Select(setting => $"setting '{setting}'"))
            .Concat(product.Faction is { } faction && !words.Factions.ContainsKey(faction) ? [$"faction '{faction}'"] : [])
            .Select(word => new Problem($"data/{DataFolder.ProductsFolder}", null, $"{product.Id}: the taxonomy has no {word}"));

    private static IEnumerable<Problem> RepeatedBrands(IReadOnlyList<BrandFile> brands) =>
        brands.GroupBy(brand => brand.BrandSlug, StringComparer.Ordinal).Where(same => same.Count() > 1).Select(same => Fault(same.First(), "two files have this brandSlug"));

    /// <summary>A former brand says when it was renamed and to what; a current one says neither.</summary>
    private static IEnumerable<Problem> LifeOf(BrandFile brand, IReadOnlyList<BrandFile> all)
    {
        if (brand.Status is not (null or Former)) yield return Fault(brand, $"the status of a brand is '{Former}' or absent, not '{brand.Status}'");
        if ((brand.Status is null) != (brand.RenamedOn is null) || (brand.Status is null) != (brand.SucceededBy is null))
            yield return Fault(brand, "status, renamedOn and succeededBy belong together: a former brand has all three, a current one none");
        BrandFile? Successor(BrandFile of) => all.FirstOrDefault(other => other.BrandSlug == of.SucceededBy);
        if (brand.SucceededBy is not null && Successor(brand) is null) yield return Fault(brand, $"it is succeeded by '{brand.SucceededBy}', which is no brand");
        var chain = new List<BrandFile> { brand };
        while (Successor(chain[^1]) is { } next)
        {
            if (chain.Contains(next))
            {
                yield return Fault(brand, $"the brands succeed each other in a circle: {string.Join(", ", chain.Select(link => link.BrandSlug))}");
                break;
            }
            chain.Add(next);
        }
    }

    /// <summary>Readers keep an id for good, so it is published as it is stored.</summary>
    private static IEnumerable<Problem> Ids(BrandFile brand)
    {
        foreach (var paint in brand.Paints.Where(paint => !PaintId().IsMatch(paint.Id) || !paint.Id.StartsWith($"{brand.BrandSlug}/", StringComparison.Ordinal)))
            yield return Fault(brand, $"'{paint.Name}' [{paint.Details.Set}] has the id '{paint.Id}'; an id is '{brand.BrandSlug}/' and then a-z, 0-9 and hyphens");
        foreach (var same in brand.Paints.GroupBy(paint => paint.Id, StringComparer.Ordinal).Where(same => same.Count() > 1))
            yield return Fault(brand, $"{same.Key}: {same.Count()} paints have this id");
        foreach (var same in brand.Paints.GroupBy(paint => (paint.Name, paint.Details.Set, paint.ProductCode, paint.Details.Hex)).Where(same => same.Count() > 1))
            yield return Fault(brand, $"{string.Join(" and ", same.Select(paint => paint.Id))} have the same name, set, code and colour");
    }

    private static IEnumerable<string> FaultsOf(Paint paint)
    {
        if (paint.Skus.Any(sku => sku.Code.Length == 0)) yield return "a SKU has no code";
        foreach (var same in paint.Skus.GroupBy(sku => sku.Code, StringComparer.Ordinal).Where(same => same.Count() > 1)) yield return $"the SKU {same.Key} stands twice";
        foreach (var sku in paint.Skus.Where(sku => sku.Ean is not null && !paint.Barcodes.Contains(sku.Ean, StringComparer.Ordinal)))
            yield return $"the barcode {sku.Ean} of the SKU {sku.Code} is neither ean nor in additionalEans, where people look for it";
        if (paint.Details.Gradient is { } gradient && !gradient.Stops.Select(stop => stop.Pos).SequenceEqual(gradient.Stops.Select(stop => stop.Pos).Order()))
            yield return "the stops of the gradient are out of order";
    }

    /// <summary>Two paints that follow each other both say so, and a paint that follows one that is not there never can.</summary>
    private static IEnumerable<Problem> Succession(IReadOnlyList<BrandFile> brands)
    {
        var paints = brands.SelectMany(brand => brand.Paints.Select(paint => (Brand: brand, Paint: paint))).ToList();
        var saidByOld = paints.Where(entry => entry.Paint.SupersededBy is not null).Select(entry => (Old: entry.Paint.Id, New: entry.Paint.SupersededBy!)).ToHashSet();
        var saidByNew = paints.SelectMany(entry => entry.Paint.Supersedes.Select(old => (Old: old, New: entry.Paint.Id))).ToHashSet();
        foreach (var (brand, paint) in paints)
        {
            if (paint.SupersededBy is { } next && !saidByNew.Contains((paint.Id, next))) yield return Fault(brand, $"{paint.Id}: no paint {next} lists it in supersedes");
            foreach (var old in paint.Supersedes.Where(old => !saidByOld.Contains((old, paint.Id)))) yield return Fault(brand, $"{paint.Id}: no paint {old} names it in supersededBy");
            if (paint.SupersededBy == paint.Id) yield return Fault(brand, $"{paint.Id}: it supersedes itself");
        }
    }

    /// <summary>A file that was cut short or edited by hand no longer holds what it says it holds.</summary>
    private static IEnumerable<Problem> Counts(string maker, SetContentsFile file)
    {
        var members = file.Sets.Values.SelectMany(set => set.Members).ToList();
        var unresolved = file.Sets.Values.Sum(set => set.Unresolved.Count);
        var held = new SetCounts(file.Sets.Count, members.Count + unresolved, members.Count, unresolved, members.Count(member => member.Quantity is not null));
        if (held != file.Counts) yield return new($"data/{DataFolder.SetContentsFolder}/{maker}.yaml", null,
            $"its counts are not those of what it holds: {held.Sets} sets, {held.Refs} refs, {held.Members} members, {held.Unresolved} unresolved, {held.Quantified} quantified");
    }

    private static Problem Fault(BrandFile brand, string message) => new($"data/{DataFolder.BrandsFolder}/{brand.BrandSlug}.yaml", null, message);

    [GeneratedRegex(@"^[a-z0-9-]+/[a-z0-9-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex PaintId();
}
