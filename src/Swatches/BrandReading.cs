using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>What the charts of one brand have brought so far.</summary>
public sealed class BrandReading(string slug, DataFolder data, Downloads downloads, TextWriter log)
{
    private const int Shown = 10; // lines of each kind that the log shows; a wrong chart fills them all

    private readonly Dictionary<string, SwatchEntry> found = new(StringComparer.Ordinal);
    private readonly OutputFiles files = new(data.Root);
    private readonly List<string> differences = [], unusable = [];

    public string Slug => slug;
    public DataFolder Data => data;
    public Downloads Downloads => downloads;
    public PaintIndex Paints { get; } = new(data.Brands.FirstOrDefault(brand => brand.BrandSlug == slug)?.Paints ?? []);

    /// <summary>What earlier runs have written.</summary>
    public IReadOnlyDictionary<string, SwatchEntry> Committed { get; } = data.Swatches.GetValueOrDefault(slug) ?? new Dictionary<string, SwatchEntry>(StringComparer.Ordinal);

    /// <summary>The paint that the harvest found on this page, for a shop without numbers.</summary>
    public Paint? OnPage(string? url) => url is not null && Pages.TryGetValue(url, out var paint) ? paint : null;

    private Dictionary<string, Paint> Pages => field ??= PagesOf(data.Harvests.GetValueOrDefault(slug) ?? new());

    private Dictionary<string, Paint> PagesOf(HarvestFile harvest) =>
        harvest.Enrich.Select(known => (Url: known.Value.SourceUrl, Key: PaintKey.Parse(known.Key)))
            .Concat(harvest.Additions.Select(paint => (Url: (string?)paint.SourceUrl, Key: new PaintKey(paint.Name, paint.Set, paint.ProductCode))))
            .Where(paint => paint.Url is not null && Paints.Meant(paint.Key) is not null)
            .GroupBy(paint => paint.Url!, StringComparer.Ordinal).Where(page => page.Count() == 1) // several on one page: it does not say which
            .ToDictionary(page => page.Key, page => Paints.Meant(page.Single().Key)!, StringComparer.Ordinal);

    public void Log(string line) => log.WriteLine($"{slug}{line}");

    /// <summary>Notes a reading or a file that gave no colour.</summary>
    public void Refuse(Chart chart, string why) => unusable.Add($"{chart.Id}: {why}");

    /// <summary>Notes a chart that shows a paint in another colour than the catalog has. That is for a person to judge.</summary>
    public void Differ(Chart chart, Paint paint, Rgb shown) => differences.Add($"{chart.Id}: {PaintKey.Of(paint)} is {shown.Hex} here and {paint.Details.Hex} in the catalog");

    /// <summary>Of two charts that show one paint, the first wins.</summary>
    public void Add(PaintKey paint, SwatchEntry entry) => found.TryAdd(paint.ToString(), entry);

    /// <summary>A source states a colour alone, so the run that a picture gave the paint in an earlier run stays.</summary>
    public void AddStated(PaintKey paint, SwatchEntry entry)
    {
        var earlier = Committed.GetValueOrDefault(paint.ToString());
        Add(paint, entry with { Gradient = earlier?.Gradient, HasSheen = earlier?.HasSheen });
    }

    /// <summary>
    /// Gives a paint that has its colour the run from its shadow to its light, if the colour is in it, or notes that this chart
    /// has none. An entry that it has keeps all else.
    /// </summary>
    public void AddSheen(Paint paint, Reading reading, SwatchEntry entry)
    {
        if (!Sheen.IsOn(paint) || paint.Details.Gradient is not null) return;
        var key = PaintKey.Of(paint).ToString();
        var earlier = found.GetValueOrDefault(key);
        if (earlier?.Gradient is not null) return;
        var held = earlier ?? Committed.GetValueOrDefault(key) ?? entry with { Hex = null };
        found[key] = Sheen.Fits(reading, paint) ? held with { Gradient = entry.Gradient, HasSheen = null } : held with { Gradient = null, HasSheen = false };
    }

    /// <summary>Gives a paint that has its colour the hues that it shifts through. They are many, so the colour need not be one of them.</summary>
    public void AddShift(Paint paint, SwatchEntry entry)
    {
        if (entry.Gradient is null || paint.Details.Gradient is not null) return;
        var key = PaintKey.Of(paint).ToString();
        if (found.GetValueOrDefault(key)?.Gradient is null) found[key] = (Committed.GetValueOrDefault(key) ?? entry with { Hex = null }) with { Gradient = entry.Gradient };
    }

    /// <summary>The picture of this metal or pearl may still have a sheen to give.</summary>
    public bool WantsSheen(Paint paint) =>
        Sheen.IsOn(paint) && paint.Details.Gradient is null && Committed.GetValueOrDefault(PaintKey.Of(paint).ToString())?.HasSheen != false;

    /// <param name="part">For a chart with several sheets, which one this is.</param>
    public void AddSheet(Chart chart, byte[] sheet, string part = "") => files.Bytes($"{DataFolder.SwatchReviewFolder}/{slug}-{chart.Id}{part}.jpg", sheet);

    public void AddReport(Chart chart, CalibrationReport report) => files.Yaml($"{DataFolder.SwatchReviewFolder}/{slug}-{chart.Id}-calibration.yaml", report, CalibrationReport.Header);

    public void Save()
    {
        var entries = SwatchFiles.WithOlder(found, Committed, Paints.Paints, data.Rosters.GetValueOrDefault(slug)?.Releases ?? []);
        if (entries.Count > 0) files.YamlUnderSlug(DataFolder.SwatchesFolder, slug, entries, SwatchFiles.Header);
        files.Save();
        Log($": {entries.Count} colours, {entries.Keys.Count(key => !Committed.ContainsKey(key))} of them new");
        Tell("other colours than in the catalog", differences);
        Tell("readings not usable", unusable);
    }

    private void Tell(string what, List<string> lines)
    {
        if (lines.Count == 0) return;
        Log($": {lines.Count} {what}");
        foreach (var line in lines.Take(Shown)) log.WriteLine($"  {line}");
    }
}
