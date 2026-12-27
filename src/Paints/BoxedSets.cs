using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// Which paints each boxed set holds. A box prints codes or names, and each has to mean exactly one paint of the maker's
/// brands. What does not is kept with the reason, because a set that silently lacks a paint looks complete.
/// </summary>
public static partial class BoxedSets
{
    private const string ByStatedName = "statedName";

    /// <summary>By maker, for those whose products state contents.</summary>
    public static IReadOnlyDictionary<string, SetContentsFile> Run(
        IReadOnlyList<Product> products, IReadOnlyList<BrandFile> brands, IReadOnlyDictionary<string, PaintMaker> makers, SetRefs refs, Review review)
    {
        var files = new Dictionary<string, SetContentsFile>(StringComparer.Ordinal);
        foreach (var boxes in products.Where(product => product.Contents.Count > 0).GroupBy(product => product.Manufacturer, StringComparer.Ordinal))
        {
            var shelf = new Shelf([.. brands.Where(brand => makers[brand.BrandSlug].BoxesOf.Contains(boxes.Key, StringComparer.Ordinal))]);
            if (shelf.Brands.Length == 0)
                review.Notices.Add(new("data/paints/makers", null, $"the products of {boxes.Key} state contents, and no brand's boxesOf names it"));
            else
                files.Add(boxes.Key, Counted(new(boxes.ToDictionary(box => box.Id, box => Resolve(box, shelf, refs.Ranges.GetValueOrDefault(box.Manufacturer)?.FirstOrDefault(rule => rule.IsAbout(box)), PrintedBy(box, refs), refs.Corrections.GetValueOrDefault(box.Id)), StringComparer.Ordinal), StringComparer.Ordinal)));
        }
        return files;
    }

    private static SetContentsFile Counted(SortedDictionary<string, BoxedSet> sets)
    {
        var members = sets.Values.SelectMany(set => set.Members).ToList();
        var unresolved = sets.Values.Sum(set => set.Unresolved.Count);
        return new()
        {
            Counts = new(sets.Count, members.Count + unresolved, members.Count, unresolved, members.Count(member => member.Quantity is not null)),
            Sets = sets,
        };
    }

    private static List<PrintedInBox> PrintedBy(Product box, SetRefs refs) =>
        [.. refs.Printed.GetValueOrDefault(box.Manufacturer, []).Where(printed => printed.NameMatches is null || DataPattern.Find(printed.NameMatches, ignoreCase: true).IsMatch(box.Name))];

    /// <summary>What an item is called, and the range that is printed with it.</summary>
    private static (string? Name, string? Set) Read(string? item, IReadOnlyList<PrintedInBox> forms)
    {
        foreach (var form in item is null ? [] : forms)
            if (DataPattern.Whole(form.Item, ignoreCase: true).Match(item!) is { Success: true } printed)
                return (form.NamedAs.Replace("{name}", printed.Groups["name"].Value, StringComparison.Ordinal), form.Set);
        return (item, null);
    }

    private static BoxedSet Resolve(Product box, Shelf shelf, RangeOrder? ranges, IReadOnlyList<PrintedInBox> forms, IReadOnlyDictionary<string, string>? corrections)
    {
        var (members, unresolved, printed) = (new List<SetMember>(), new List<UnresolvedMember>(), new HashSet<string>(StringComparer.Ordinal));
        foreach (var item in box.Contents)
        {
            var stated = item.Code ?? item.Name!;
            // One box prints one code for two paints. The first has it, and only its name tells the second.
            var isRepeated = item.Code is not null && !printed.Add(item.Code);
            var (name, set) = Read(item.Name, forms);
            var found = corrections?.GetValueOrDefault(stated) is { } meant ? shelf.Corrected(meant, ranges)
                : item.Code is { } code && !isRepeated ? shelf.ByCode(code)
                : shelf.ByName(name, set, ranges, isRepeated);

            if (found.Hits is not [var (brand, paint)])
                unresolved.Add(new(stated, found.Hits.Count == 0 ? found.WhenNone : shelf.WhenSeveral(found)));
            else if (found.ResolvedBy == ByStatedName && members.Any(member => IsOf(member, brand, paint)))
                unresolved.Add(new(stated, $"{Quoted(item.Name!)} names a paint already in this set"));
            else
                members.Add(new()
                {
                    Ref = stated, Brand = brand, Paint = PaintIndex.KeyOf(paint), ProductCode = paint.ProductCode ?? "", Quantity = item.Quantity,
                    ResolvedBy = found.ResolvedBy, StatedName = found.ResolvedBy == ByStatedName ? item.Name : null,
                });
        }
        return new() { Name = box.Name, Brand = shelf.Brands, From = box.ContentsFrom ?? ContentsFrom.Stated, Members = members, Unresolved = unresolved };
    }

    private static bool IsOf(SetMember member, string brand, Paint paint) =>
        (member.Brand, member.Paint, member.ProductCode) == (brand, PaintIndex.KeyOf(paint), paint.ProductCode ?? "");

    /// <param name="ResolvedBy">Null when the box's own code led there.</param>
    /// <param name="WhenNone">Why there is no hit.</param>
    private sealed record Lookup(IReadOnlyList<(string Brand, Paint Paint)> Hits, string? ResolvedBy, string WhenNone);

    /// <summary>The paints that the boxes of one maker may hold.</summary>
    private sealed partial class Shelf(IReadOnlyList<BrandFile> brands)
    {
        private readonly (string Brand, PaintIndex Paints)[] indexes = [.. brands.Select(brand => (brand.BrandSlug, new PaintIndex(brand.Paints)))];

        public string Brands { get; } = string.Join(", ", brands.Select(brand => brand.BrandSlug));

        public Lookup ByCode(string code) => new(WithCode(code), null,
            $"no paint in brand(s) '{Brands}' carries this product code -- either it has not been acquired yet (fix the source), "
            + "or the manufacturer makes it only for this set and lists it nowhere, in which case mint it in data/paints/overrides.yaml `additions:` with `soldSeparately: false` rather than leaving it refused forever");

        /// <param name="set">The only range where it can be, if the box says that.</param>
        public Lookup ByName(string? name, string? set, RangeOrder? ranges, bool isRepeated) => new(
            set is null ? WithName(name, ranges) : InPots(Search(paints => paints.WithName(name).Where(paint => paint.Details.Set == set)), ranges), ByStatedName,
            (isRepeated ? "this set lists the same product code more than once, and " : "")
            + (name is null ? "no name is printed beside it" : $"no paint in brand(s) '{Brands}' is called {Quoted(name)}{(set is null ? "" : $" in {set}")}"));

        public Lookup Corrected(string meant, RangeOrder? ranges) => new(
            WithCode(meant) is { Count: > 0 } hits ? hits : WithName(meant, ranges), "correction",
            $"set-refs.yaml corrects this to {Quoted(meant)}, which names no paint in '{Brands}'");

        public string WhenSeveral(Lookup found) => $"{found.Hits.Count} paints in brand(s) '{Brands}' {(found.ResolvedBy is null ? "carry this product code" : "answer to this")}: "
            + string.Join(", ", found.Hits.Select(hit => $"{hit.Brand}/{PaintIndex.KeyOf(hit.Paint)}").Order(StringComparer.Ordinal));

        /// <summary>As printed, or without its leading zeros, or as the article number of one of its pots.</summary>
        private IReadOnlyList<(string Brand, Paint Paint)> WithCode(string code)
        {
            var hits = Search(paints => paints.WithCode(code) is var asPrinted && asPrinted.Any() ? asPrinted
                : paints.WithCode(code.TrimStart('0')) is var short_ && short_.Any() ? short_ : paints.WithSku(code));
            // A paint that goes on under another name kept its code, and a box means the one of today.
            return [.. hits.Where(hit => hit.Paint.SupersededBy is not { } newer || hits.All(other => other.Paint.Id != newer))];
        }

        /// <summary>Of several, those of the first range in the order that has any. Some makers print a finish after the name.</summary>
        private IReadOnlyList<(string Brand, Paint Paint)> WithName(string? name, RangeOrder? ranges)
        {
            var hits = InPots(Search(paints => paints.WithName(name)), ranges);
            if (hits.Count > 1)
                return (ranges?.Order ?? []).Select(range => hits.Where(hit => hit.Paint.Details.Set == range).ToList()).FirstOrDefault(within => within.Count > 0) ?? hits;
            return hits.Count == 0 && name is not null && FinishAtEnd().Replace(name, "") is var bare && bare != name ? WithName(bare, ranges) : hits;
        }

        /// <summary>Of several, those in the pots that the box has. A maker may give one paint a new pot, which is another product.</summary>
        private static IReadOnlyList<(string Brand, Paint Paint)> InPots(IReadOnlyList<(string Brand, Paint Paint)> hits, RangeOrder? ranges) =>
            hits.Count > 1 && ranges is { PotsMl.Count: > 0 }
                && hits.Where(hit => ranges.PotsMl.TryGetValue(hit.Paint.Details.Set, out var size) && hit.Paint.Details.VolumeMl == size).ToList() is { Count: > 0 } inPots ? inPots : hits;

        private List<(string Brand, Paint Paint)> Search(Func<PaintIndex, IEnumerable<Paint>> search) =>
            [.. indexes.SelectMany(index => search(index.Paints).Select(paint => (index.Brand, paint)))];

        [GeneratedRegex(@" \((gloss|metallic|satin)\)\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex FinishAtEnd();
    }

    /// <summary>As the texts that were published quote a name.</summary>
    private static string Quoted(string name) =>
        name.Contains('\'', StringComparison.Ordinal) && !name.Contains('"', StringComparison.Ordinal) ? $"\"{name}\""
            : $"'{name.Replace("'", @"\'", StringComparison.Ordinal)}'";
}
