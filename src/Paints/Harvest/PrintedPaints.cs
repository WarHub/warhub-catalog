using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>What the colour list that a maker prints adds to its shop: the paints that the shop lacks, and those that are gone.</summary>
internal static class PrintedPaints
{
    /// <summary>The paints of the list, as additions.</summary>
    public static IReadOnlyList<Addition> Of(BrandReading brand) =>
        [.. from range in brand.List?.Ranges ?? []
            from paint in range.Paints
            select brand.Placed(new Addition
            {
                Name = paint.Name,
                Set = range.Set,
                ProductCode = paint.Number ?? paint.Code,
                ItemNumber = paint.Number is null ? null : paint.Code,
                Ean = Barcode.Canonical(paint.Barcode),
                AdditionalEans = [.. paint.OtherBarcodes.Select(Barcode.Canonical).OfType<string>()],
                Status = range.Status,
                SourceUrl = range.Url ?? PageOf(brand.List!),
                Source = brand.List!.Source,
                VolumeMl = paint.VolumeMl ?? range.VolumeMl,
                WeightG = paint.WeightG ?? range.WeightG,
                Container = paint.Container ?? range.Container,
                Type = paint.Type ?? range.Type,
                Finish = paint.Finish ?? brand.List!.Finishes.FirstOrDefault(given => given.Value.Contains(paint.Number ?? paint.Code, StringComparer.Ordinal)).Key,
                Metallic = paint.Metallic,
                Opacity = paint.Opacity,
                SoldSeparately = range.SoldSeparately,
                ImageUrl = paint.ImageUrl,
                StatedBy = paint.StatedBy ?? range.StatedBy,
                IsNumberReused = range.NumbersReused,
            }, range.Set)];

    /// <summary>Where a reader finds the list: the list itself, or the page that shows it when it is a picture.</summary>
    private static string PageOf(MakerList list) => list.Lists[0] is { Page: { } page } picture && picture.Url.EndsWith(".png", StringComparison.Ordinal) ? page : list.Lists[0].Url;

    /// <summary>
    /// Adds the paints that the maker's shop does not have: by their code or item number, or by their name where the maker prints neither.
    /// A number or a name that the list has in two ranges, as where a tube and its fluid sister share it, is two paints.
    /// </summary>
    public static void Add(BrandReading brand)
    {
        foreach (var paint in brand.Listed)
        {
            if (!brand.Added.Any(entry => IsSame(entry.Paint, paint))) brand.Add(paint);
            if (brand.AsPublished(paint).Name is var name && name != paint.Name)
                brand.Refuse(paint.Name, paint.ProductCode, paint.SourceUrl, paint.Source, $"the paint of this code is published as {name}. If this is its name now, say so under `aliases` in data/paints/overrides.yaml");
        }
    }

    /// <summary>The finish that the list gives for a code is that of every paint of the code: one paint is sold in jars of two sizes.</summary>
    public static void GiveFinishes(BrandReading brand)
    {
        if (brand.List is not { } list) return;
        foreach (var (finish, codes) in list.Finishes)
            foreach (var code in codes)
            {
                var entries = brand.Added.Where(entry => entry.Paint.ProductCode == code).Concat(brand.Archive.WithCode(code).Select(brand.EntryOf)).Distinct().ToList();
                if (entries.Count == 0) brand.Refuse(null, code, PageOf(list), list.Source, $"the list says that it is {finish}, and no paint has the code");
                foreach (var entry in entries)
                    entry.Paint = entry.Paint.Or(new() { Name = "", Set = "", ProductCode = code, SourceUrl = PageOf(list), Source = list.Source }) with { Finish = finish, Metallic = null };
            }
    }

    /// <summary>A name alone is a paint of its range only.</summary>
    private static bool IsSame(Addition added, Addition paint) =>
        paint.ItemNumber is { } item ? added.ItemNumber == item
        : paint.ProductCode is { } code ? added.ProductCode == code && (added.Source != paint.Source || added.Set == paint.Set) && MayBe(added.Name, paint)
        : added.Set == paint.Set && IsNamed(added.Name, paint);

    /// <summary>Whether a page with the number of a listed paint can be of that paint.</summary>
    public static bool MayBe(string name, Addition listed) => !listed.IsNumberReused || IsNamed(name, listed);

    public static bool IsNamed(string name, Addition paint) => NameKey.Identity(name) == NameKey.Identity(paint.Name);

    /// <summary>
    /// Gives a status to the paints of the archive that the list calls gone and the maker's shop does not sell: replaced or
    /// withdrawn ones are discontinued; of those that the list just does not have any more, it is only a suspicion.
    /// </summary>
    public static void MarkGone(BrandReading brand)
    {
        if (brand.List is not { } list) return;
        var word = new Addition { Name = "", Set = "", SourceUrl = PageOf(list), Source = list.Source };
        var absent = list.AbsentPaints.Values.SelectMany(codes => codes).ToHashSet(StringComparer.Ordinal);
        var successors = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var (code, old) in list.Replaces) successors[old] = brand.Archive.WithCode(code).FirstOrDefault()?.Id ?? NameOf(brand, code);
        foreach (var range in list.Ranges)
            foreach (var paint in range.Paints.Where(paint => paint.Previous is not null)) successors[paint.Previous!] = $"{paint.Name}|{range.Set}";
        foreach (var paint in brand.Archive.Paints.Where(paint => !brand.IsOnSale(paint)))
        {
            var (code, set) = (paint.ProductCode ?? "", paint.Details.Set);
            var successor = successors.GetValueOrDefault(code)
                ?? ((list.Withdrawn.GetValueOrDefault(set) ?? list.Absent.GetValueOrDefault(set)) is { } newSet ? brand.Archive.Named(paint.Name, newSet)?.Id : null);
            // In this order: a code that the list leaves out; a set that was withdrawn, or a paint that has a successor; and a set
            // that the list leaves out, unless it says that another code replaced this one and we do not know that code.
            Status? status = absent.Contains(code) ? Status.SuspectedDiscontinued
                : list.Withdrawn.ContainsKey(set) || successors.GetValueOrDefault(code) is not null ? Status.Discontinued
                : list.Absent.ContainsKey(set) && !successors.ContainsKey(code) ? Status.SuspectedDiscontinued : null;
            if (status is null) continue;
            var entry = brand.EntryOf(paint);
            entry.Paint = entry.Paint.Or(word with { Status = status, SupersededBy = successor, ProductCode = paint.ProductCode });
        }
        foreach (var (code, old) in list.Replaces.Where(pair => !absent.Contains(pair.Value)))
            if (!brand.Archive.WithCode(old).Any() || successors[old] is null)
                brand.Refuse(null, old, word.SourceUrl, word.Source, $"the old reference of {code}, by a code alone: the catalogue does not name it");
    }

    /// <summary>How a paint is named that only this harvest has. A name that the archive has too would mean two paints.</summary>
    private static string? NameOf(BrandReading brand, string code) =>
        brand.AddedWith(code)?.Paint is { } paint && !brand.Archive.WithNameAndSet(new(paint.Name, paint.Set, null)).Any() ? $"{paint.Name}|{paint.Set}" : null;
}
