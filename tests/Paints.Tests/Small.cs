using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints.Tests;

/// <summary>
/// A catalog of a few paints: the brand <c>acme</c>, built from a list, and the two labels <c>old</c> and <c>new</c> of one
/// maker, built from rosters. What a test does not decide is empty.
/// </summary>
internal sealed class Small
{
    public static readonly DateOnly Yesterday = new(2026, 12, 24), Today = new(2026, 12, 25);

    private readonly Review review = new();
    private PaintCatalog? made;

    /// <summary>What people know of <c>acme</c> besides its ranges.</summary>
    public string Maker { get; init; } = "";
    /// <summary>The rows of its list, each <c>Name|Code|Set|#RRGGBB</c>.</summary>
    public string[] Upstream { get; init; } = [];
    public string Enrich { get; init; } = "{}";
    public string Additions { get; init; } = "[]";
    /// <summary>Further additions, each <c>Name|Set</c> or <c>Name|Set|Code</c>.</summary>
    public string[] Added { get; init; } = [];
    public string Swatches { get; init; } = "{}";
    public string Standards { get; init; } = "{}";
    /// <summary>The paints of one shop whose pages were found one by one.</summary>
    public string? Found { get; init; }
    /// <summary>The whole of <c>overrides.yaml</c>.</summary>
    public string Overrides { get; init; } = "{}";
    public Paint[] Published { get; init; } = [];
    public string[] RetiredIds { get; init; } = [];
    public LivenessFile? Liveness { get; init; }
    /// <summary>What the makers' files state of the paints of <c>new</c> and of <c>old</c>. Null: the brand has no roster.</summary>
    public Release[]? New { get; init; }
    public Release[]? Old { get; init; }

    public PaintCatalog Catalog => made ??= PaintBuild.Run(Inputs, Today, review);

    public IReadOnlyList<Paint> Paints => [.. Catalog.Brands.SelectMany(brand => brand.Paints)];

    /// <summary>The only one.</summary>
    public Paint Paint => Assert.Single(Paints);

    public Paint this[string id] => Paints.Single(paint => paint.Id == id);

    public IReadOnlyList<string> Ids => [.. Paints.Select(paint => paint.Id)];

    /// <summary>What stops the build, without the name of the file.</summary>
    public IReadOnlyList<string> Faults => [.. Catalog.Problems.Select(problem => problem.Message)];

    public IReadOnlyList<string> Notices { get { _ = Catalog; return [.. review.Notices.Select(notice => notice.Message)]; } }

    public PaintInputs Inputs => new()
    {
        BrandOrder = ["acme", "new", "old"],
        Makers = Makers(Maker),
        Arcturus = new Dictionary<string, string>(StringComparer.Ordinal) { ["Acme"] = $"# Acme\n\n|Name|Code|Set|R|G|B|Hex|\n|---|---|---|---|---|---|---|\n{string.Join('\n', Upstream.Select(Row))}\n" },
        Rosters = new[] { ("new", New), ("old", Old) }.Where(roster => roster.Item2 is not null)
            .ToDictionary(roster => roster.Item1, roster => new RosterFile { Brand = roster.Item1, BrandSlug = roster.Item1, Releases = roster.Item2! }, StringComparer.Ordinal),
        Harvests = Yaml.Parse<Dictionary<string, HarvestFile>>($"acme:\n  enrich: {Indented(Enrich)}\n  additions: {Indented(Additions)}", "harvest").ToDictionary(brand => brand.Key, brand => brand.Value with { Additions = [.. brand.Value.Additions, .. Added.Select(ToAddition)] }, StringComparer.Ordinal),
        Swatches = Yaml.Parse<Dictionary<string, SwatchFile>>($"acme:\n  colours: {Indented(Swatches)}", "swatches"),
        Standards = Yaml.Parse<Dictionary<string, ColourStandard>>(Standards, "standards.yaml"),
        Overrides = Yaml.Parse<PaintOverrides>(Overrides, "overrides.yaml"),
        Pages = Found is null ? new(StringComparer.Ordinal) : Yaml.Parse<Dictionary<string, IReadOnlyList<PageShop>>>($"acme: [{{shop: A shop, read: '2026-12-25', paints: {Found}}}]", "pages"),
        Archive = [.. Published.GroupBy(paint => paint.Id.Split('/')[0], StringComparer.Ordinal).Select(brand => new BrandFile { Brand = brand.Key, BrandSlug = brand.Key, Source = "", License = "", RetiredIds = brand.Key == "acme" ? RetiredIds : [], Paints = [.. brand] })],
        Liveness = Liveness,
    };

    public static Dictionary<string, PaintMaker> Makers(string acme = "") => Yaml.Parse<Dictionary<string, PaintMaker>>($"""
        acme:
          name: Acme
          maker: acme-works
          boxesOf: [acme-works]
          arcturus: Acme
          {Indented(acme)}
        """ + """

          ranges:
            Base: {type: Standard}
            Base Two: {type: Standard}
            Sized: {type: Standard, volumeMl: 10, container: pot}
            Inks: {type: Ink}
            Glazes: {type: Glaze, hasMetallics: true}
            Metals: {type: Metallic}
            Oils: {type: Standard, typeIsFixed: true}
            Primers: {type: Primer, role: primer}
            Sprays: {type: Spray, finish: Satin}
            Markers: {type: Marker, container: marker}
            Covers: {type: Base}
            Grounds: {type: Technical}
            Shifts: {type: Colorshift}
            Lights: {type: Standard, effects: [glow]}
            Veils: {type: Standard, opacity: semi-opaque}
            Ended: {type: Standard, isClosed: true}
            Boxed: {type: Standard, onlyInBoxes: true}
        new: {name: New, maker: big, ranges: {Base: {type: Base, typeIsFixed: true, container: pot}, Layer: {type: Layer}}}
        old: {name: Old, maker: big, former: {renamedOn: 2026-03-06, succeededBy: new}, ranges: {Base: {type: Base, typeIsFixed: true, container: pot}}}
        """, "makers");

    /// <summary>A paint as an earlier build left it.</summary>
    public static Paint Was(string id, string name, string set = "Base", string? code = null, string hex = "", string? ean = null) => new()
    {
        Id = id, Name = name, Status = Status.Current, Role = Role.Colour, FirstSeen = Yesterday, ProductCode = code, Ean = ean,
        Details = new() { Set = set, Hex = hex, Type = "Standard" },
    };

    /// <summary>A release whose key ends in its size. Its code is made up.</summary>
    public static Release Release(string key, string name, string set = "Base", string code = "99100000001", string? ean = null) => new()
    {
        ReleaseKey = key, Lineage = key.Split('/')[0], Name = name, NameSource = NameSource.Storefront, Set = set, VolumeMl = 12, Status = Status.Current, StatusBasis = StatusBasis.GwStorefront,
        ProductCode = code, Ean = ean, Skus = [new() { Code = code, Ean = ean, Listed = true }],
    };

    private static Addition ToAddition(string paint) => paint.Split('|') is [var name, var set, .. var code] ? new() { Name = name, Set = set, ProductCode = code.SingleOrDefault(), Source = "s", SourceUrl = "https://a" } : throw new ArgumentException(paint);

    private static string Row(string row) => row.Split('|') is [var name, var code, var set, var hex] ? $"|{name}|{code}|{set}|1|2|3|![{hex}](https://a/b.png) `{hex}`|" : row;

    private static string Indented(string text) => text.ReplaceLineEndings("\n  ");
}
