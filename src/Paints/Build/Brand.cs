using System.Collections.ObjectModel;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>One brand's share of the inputs, and what its build says is wrong or worth knowing.</summary>
internal sealed class Brand
{
    private readonly PaintInputs inputs;

    public Brand(string slug, PaintInputs inputs)
    {
        (Slug, this.inputs) = (slug, inputs);
        Maker = inputs.Makers[slug];
        Published = inputs.Archive.FirstOrDefault(brand => brand.BrandSlug == slug);
        Decisions = new(inputs.Overrides, slug);
        Archive = [.. (Published?.Paints ?? []).Where(paint => !IsRetracted(paint))];
        Entries = Harvest.Enrich.ToDictionary(entry => PaintKey.Parse(entry.Key), entry => entry.Value);
        Swatches = (inputs.Swatches.GetValueOrDefault(slug)?.Colours ?? ReadOnlyDictionary<string, SwatchEntry>.Empty).ToDictionary(entry => PaintKey.Parse(entry.Key), entry => entry.Value);
    }

    public List<Problem> Problems { get; } = [];
    public List<Problem> Notices { get; } = [];

    public string Slug { get; }
    public PaintMaker Maker { get; }
    public BrandFile? Published { get; }
    /// <summary>The published paints without those that people took back.</summary>
    public IReadOnlyList<Paint> Archive { get; }
    public Decisions Decisions { get; }
    /// <summary>What the harvest says of the paints that the archive had.</summary>
    public IReadOnlyDictionary<PaintKey, Enrichment> Entries { get; }
    public IReadOnlyDictionary<PaintKey, SwatchEntry> Swatches { get; }

    public IEnumerable<ColourStandard> Standards => inputs.Standards.Values;
    public RosterFile? Roster => inputs.Rosters.GetValueOrDefault(Slug);
    public HarvestFile Harvest => inputs.Harvests.GetValueOrDefault(Slug) ?? new();
    public string? UpstreamList => Maker.Arcturus is { } name ? inputs.Arcturus.GetValueOrDefault(name) : null;
    public IReadOnlyDictionary<PaintKey, PaintOverride> Overrides => Of(inputs.Overrides.Brands, ReadOnlyDictionary<PaintKey, PaintOverride>.Empty);
    public Renames Aliases => Of(inputs.Overrides.Aliases, new([]));
    public IReadOnlySet<RecordKey> Retracted => Of(inputs.Overrides.Retract, ReadOnlySet<RecordKey>.Empty);
    public IReadOnlyList<PaintAddition> Additions => Of(inputs.Overrides.Additions, []);
    public IReadOnlyDictionary<PaintName, string> Adoptions => Of(inputs.Overrides.Adopt, ReadOnlyDictionary<PaintName, string>.Empty);
    public IReadOnlyDictionary<string, string?> FormerIds => inputs.Overrides.FormerIds.GetValueOrDefault(Slug) ?? new(StringComparer.Ordinal);

    public bool IsRetracted(Paint paint) => Retracted.Contains(RecordKey.Of(paint));

    public void Fault(string message) => Problems.Add(new(FileOf(Slug), null, message));

    public void Note(string message) => Notices.Add(new(FileOf(Slug), null, message));

    public static string FileOf(string slug) => $"data/{DataFolder.BrandsFolder}/{slug}.yaml";

    private T Of<T>(IReadOnlyDictionary<string, T> section, T otherwise) => section.TryGetValue(Slug, out var own) ? own : otherwise;
}
