using System.Collections.ObjectModel;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>Everything the paint catalog is made from.</summary>
public sealed record PaintInputs
{
    /// <summary>The brands in the order of the files. It decides between paints whose colours are equally near.</summary>
    public required IReadOnlyList<string> BrandOrder { get; init; }
    public required IReadOnlyDictionary<string, PaintMaker> Makers { get; init; }
    /// <summary>The colour lists of the project miniature-paints, by the name a maker's file gives.</summary>
    public required IReadOnlyDictionary<string, string> Arcturus { get; init; }
    public required IReadOnlyDictionary<string, RosterFile> Rosters { get; init; }
    public required IReadOnlyDictionary<string, HarvestFile> Harvests { get; init; }
    public required IReadOnlyDictionary<string, SwatchFile> Swatches { get; init; }
    public IReadOnlyDictionary<string, ColourStandard> Standards { get; init; } = ReadOnlyDictionary<string, ColourStandard>.Empty;
    public required PaintOverrides Overrides { get; init; }
    /// <summary>By brand, the shops whose pages were found one by one.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<PageShop>> Pages { get; init; } = ReadOnlyDictionary<string, IReadOnlyList<PageShop>>.Empty;
    /// <summary>The catalog as it was published. No paint ever leaves it, and it alone knows the ids.</summary>
    public required IReadOnlyList<BrandFile> Archive { get; init; }
    /// <summary>Left out by a check: it counts runs, and a check is none.</summary>
    public LivenessFile? Liveness { get; init; }

    /// <param name="harvests">What this run has read; else what the last one did.</param>
    public static PaintInputs Of(DataFolder data, IReadOnlyDictionary<string, HarvestFile>? harvests = null) => new()
    {
        BrandOrder = data.BrandOrder,
        Makers = data.PaintMakers,
        Arcturus = data.Arcturus,
        Rosters = data.Rosters,
        Harvests = harvests ?? PaintHarvest.Last(HarvestInputs.Of(data)),
        Swatches = data.Swatches,
        Standards = data.ColourStandards,
        Overrides = data.PaintOverrides,
        Pages = data.PaintPages,
        Archive = data.Brands,
    };
}

/// <summary>What the build makes. With a problem in it nothing may be written.</summary>
/// <param name="Problems">Each names the file of its brand.</param>
public sealed record PaintCatalog(IReadOnlyList<BrandFile> Brands, LivenessFile? Liveness, IReadOnlyList<Problem> Problems);
