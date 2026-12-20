using System.Text.Json;
using WarHub.Catalog.Publish;

namespace WarHub.Catalog.Publish.Tests;

/// <summary>
/// What the publisher refuses in the paint release model (#252): a lineage link that names no
/// paint, several paints or the record itself; two directions that disagree; a SKU barcode no
/// barcode lookup would find; a gradient that is not one; and a brand lifecycle that does not hold
/// together. Each one fails the build instead of publishing a guess. The fixture-wide happy path
/// is in <see cref="PublishTests"/>.
/// </summary>
public sealed class PaintReleaseModelTests
{
    private static PaintYaml Paint(string id, string name, string set, string? code = null) => new()
    {
        Name = name,
        Id = id,
        ProductCode = code,
        Category = "paint",
        Status = "current",
        Availability = "unknown",
        Details = new PaintDetailsYaml { Set = set, Hex = "#102030" },
    };

    private static BrandFile Brand(string slug, params PaintYaml[] paints) =>
        new() { BrandSlug = slug, Brand = slug, Paints = [.. paints] };

    private static InvalidOperationException Refused(params BrandFile[] brands) =>
        Assert.Throws<InvalidOperationException>(() => PaintBuilder.Assemble(brands, null));

    /// <summary>Publishes into a scratch directory and returns paints.json plus the partition files.</summary>
    private static (JsonElement Paints, Dictionary<string, JsonElement> Partitions) Publish(params BrandFile[] brands)
    {
        string dist = Path.Combine(Path.GetTempPath(), "warhub-paint-release", Guid.NewGuid().ToString("N"));
        try
        {
            var writer = new CatalogWriter(dist, SchemaValidator.LoadFrom(Path.Combine(AppContext.BaseDirectory, "schema")));
            var prov = new Provenance { Version = "release-test", GeneratedAt = "2026-12-20T00:00:00Z", Repo = "WarHub/warhub-catalog" };
            PaintBuilder.Build(brands, null, prov, writer);
            JsonElement paints = JsonDocument.Parse(File.ReadAllText(Path.Combine(dist, "paints.json"))).RootElement.Clone();
            string byBrand = Path.Combine(dist, "paints", "by-brand");
            var partitions = (Directory.Exists(byBrand) ? Directory.GetFiles(byBrand) : [])
                .ToDictionary(
                    f => Path.GetFileNameWithoutExtension(f),
                    f => JsonDocument.Parse(File.ReadAllText(f)).RootElement.Clone());
            return (paints, partitions);
        }
        finally
        {
            if (Directory.Exists(dist))
                Directory.Delete(dist, recursive: true);
        }
    }

    // ---- lineage --------------------------------------------------------------------------

    [Fact]
    public void A_cross_brand_pair_and_a_transitional_same_brand_pair_both_publish_as_ids()
    {
        PaintYaml technical = Paint("citadel-colour/hexwraith-flame", "Hexwraith Flame", "Technical");
        technical.SupersededBy = "Hexwraith Flame|Contrast";           // transitional form
        PaintYaml contrast = Paint("citadel-colour/hexwraith-flame-contrast", "Hexwraith Flame", "Contrast");
        contrast.Supersedes = ["Hexwraith Flame|Technical"];
        contrast.SupersededBy = "warhammer-colour/hexwraith-flame";     // an id, across brands
        PaintYaml relabel = Paint("warhammer-colour/hexwraith-flame", "Hexwraith Flame", "Contrast");
        relabel.Supersedes = ["citadel-colour/hexwraith-flame-contrast"];

        PaintAssembly assembly = PaintBuilder.Assemble(
            [Brand("citadel-colour", technical, contrast), Brand("warhammer-colour", relabel)], null);
        Dictionary<string, PaintRecord> byId = assembly.Records.ToDictionary(r => r.Id);

        Assert.Equal("citadel-colour/hexwraith-flame-contrast", byId["citadel-colour/hexwraith-flame"].SupersededBy);
        Assert.Equal(["citadel-colour/hexwraith-flame"], byId["citadel-colour/hexwraith-flame-contrast"].Supersedes);
        Assert.Equal("warhammer-colour/hexwraith-flame", byId["citadel-colour/hexwraith-flame-contrast"].SupersededBy);
        Assert.Equal(["citadel-colour/hexwraith-flame-contrast"], byId["warhammer-colour/hexwraith-flame"].Supersedes);
    }

    [Theory]
    [InlineData("warhammer-colour/nothing", "lineage id 'warhammer-colour/nothing' names no paint")]
    [InlineData("Nothing At All|Contrast", "lineage 'Nothing At All|Contrast' names no paint in 'citadel-colour'")]
    [InlineData("citadel-colour/ghost-ash", "names the record itself")]
    public void A_lineage_link_that_names_no_other_paint_fails_the_build(string successor, string expected)
    {
        // Until 2026-12 an unresolvable link was dropped and the record published without it.
        // Consumers dereference these ids, so the build now refuses rather than hiding the fault.
        PaintYaml ghost = Paint("citadel-colour/ghost-ash", "Ghost Ash", "Technical", code: "C3");
        ghost.SupersededBy = successor;

        InvalidOperationException ex = Refused(Brand("citadel-colour", ghost));

        Assert.Contains("paints/brands/citadel-colour.yaml: 'Ghost Ash' [Technical] C3", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void An_ambiguous_transitional_key_fails_the_build()
    {
        // `{Name}|{Set}` omits code and hex, so two variants of one colour share it.
        PaintYaml successor = Paint("vallejo/grey", "Grey", "Model Color", code: "70.001");
        successor.Supersedes = ["Old Grey|Model Color"];
        PaintYaml old = Paint("vallejo/old-grey", "Old Grey", "Model Color", code: "70.002");
        old.SupersededBy = "Grey|Model Color";
        PaintYaml twin = Paint("vallejo/grey-70-003", "Grey", "Model Color", code: "70.003");

        InvalidOperationException ex = Refused(Brand("vallejo", successor, old, twin));

        Assert.Contains("lineage 'Grey|Model Color' names more than one paint in 'vallejo'; name it by id", ex.Message);
    }

    [Fact]
    public void A_successor_that_does_not_list_its_predecessor_fails_the_build()
    {
        PaintYaml old = Paint("citadel-colour/mephiston-red", "Mephiston Red", "Base");
        old.SupersededBy = "warhammer-colour/mephiston-red";
        PaintYaml relabel = Paint("warhammer-colour/mephiston-red", "Mephiston Red", "Base");

        InvalidOperationException ex = Refused(Brand("citadel-colour", old), Brand("warhammer-colour", relabel));

        Assert.Contains("superseded by 'warhammer-colour/mephiston-red', which does not list 'citadel-colour/mephiston-red'", ex.Message);
    }

    [Fact]
    public void A_predecessor_that_points_elsewhere_fails_the_build()
    {
        PaintYaml old = Paint("citadel-colour/mephiston-red", "Mephiston Red", "Base");
        PaintYaml relabel = Paint("warhammer-colour/mephiston-red", "Mephiston Red", "Base");
        relabel.Supersedes = ["citadel-colour/mephiston-red"];

        InvalidOperationException ex = Refused(Brand("citadel-colour", old), Brand("warhammer-colour", relabel));

        Assert.Contains("supersedes 'citadel-colour/mephiston-red', whose supersededBy is 'absent', not 'warhammer-colour/mephiston-red'", ex.Message);
    }

    [Fact]
    public void Every_broken_pair_is_reported_in_one_refusal()
    {
        // Until 2026-12-20 the build stopped at the first broken pair, so a maintainer fixed one,
        // re-ran and met the next. The rule the paint tool shares (PaintLineage) reports them all.
        PaintYaml mephiston = Paint("citadel-colour/mephiston-red", "Mephiston Red", "Base");
        PaintYaml mephistonRelabel = Paint("warhammer-colour/mephiston-red", "Mephiston Red", "Base");
        mephistonRelabel.Supersedes = ["citadel-colour/mephiston-red"];
        PaintYaml khorne = Paint("citadel-colour/khorne-red", "Khorne Red", "Base");
        khorne.SupersededBy = "warhammer-colour/khorne-red";
        PaintYaml khorneRelabel = Paint("warhammer-colour/khorne-red", "Khorne Red", "Base");

        InvalidOperationException ex = Refused(
            Brand("citadel-colour", mephiston, khorne), Brand("warhammer-colour", mephistonRelabel, khorneRelabel));

        Assert.Equal(
        [
            "paints/brands/citadel-colour.yaml: 'Khorne Red' [Base]: superseded by 'warhammer-colour/khorne-red', "
                + "which does not list 'citadel-colour/khorne-red' in its supersedes",
            "paints/brands/warhammer-colour.yaml: 'Mephiston Red' [Base]: supersedes 'citadel-colour/mephiston-red', "
                + "whose supersededBy is 'absent', not 'warhammer-colour/mephiston-red'",
        ], ex.Message.Split(Environment.NewLine));
    }

    // ---- skus and gradients ---------------------------------------------------------------

    [Fact]
    public void A_sku_barcode_must_also_be_a_record_barcode()
    {
        PaintYaml good = Paint("warhammer-colour/baal-red", "Baal Red", "Contrast", code: "99189960259");
        good.Ean = "5011921262489";
        good.AdditionalEans = ["5011921263196"];
        good.Skus =
        [
            new PaintSkuYaml { Code = "99189960259", Ean = "5011921262489", Region = "ROW", Introduced = "2026-09-25" },
            new PaintSkuYaml { Code = "56189960259", Ean = "5011921263196", Region = "JUC" },
        ];
        PaintAssembly assembly = PaintBuilder.Assemble([Brand("warhammer-colour", good)], null);
        // Published ordered by code, whatever order the archive holds them in.
        Assert.Equal(["56189960259", "99189960259"], assembly.Records.Single().Skus!.Select(s => s.Code));

        PaintYaml bad = Paint("warhammer-colour/baal-red", "Baal Red", "Contrast", code: "99189960259");
        bad.Ean = "5011921262489";
        bad.Skus = [new PaintSkuYaml { Code = "56189960259", Ean = "5011921263196" }];
        InvalidOperationException ex = Refused(Brand("warhammer-colour", bad));
        Assert.Contains("SKU 56189960259's barcode 5011921263196 is in neither ean nor additionalEans", ex.Message);
    }

    [Theory]
    [InlineData("", "a SKU without a code")]
    [InlineData("99189960259", "SKU 99189960259 is listed twice")]
    public void A_sku_needs_a_unique_code(string secondCode, string expected)
    {
        PaintYaml paint = Paint("warhammer-colour/baal-red", "Baal Red", "Contrast");
        paint.Skus = [new PaintSkuYaml { Code = "99189960259" }, new PaintSkuYaml { Code = secondCode }];

        Assert.Contains(expected, Refused(Brand("warhammer-colour", paint)).Message);
    }

    [Theory]
    [InlineData("diagonal", "0,1", "axis 'diagonal' is neither horizontal nor vertical")]
    [InlineData("vertical", "0", "needs at least two stops")]
    [InlineData("vertical", "0.6,0.4", "out of order")]
    [InlineData("horizontal", "0,1.2", "outside 0..1")]
    public void A_gradient_that_is_not_one_fails_the_build(string axis, string positions, string expected)
    {
        PaintYaml paint = Paint("warhammer-colour/baal-red", "Baal Red", "Contrast");
        paint.Details.Gradient = new PaintGradientYaml
        {
            Axis = axis,
            Stops = [.. positions.Split(',').Select(p => new GradientStopYaml
            {
                Pos = double.Parse(p, System.Globalization.CultureInfo.InvariantCulture),
                Hex = "#AA0000",
            })],
        };

        Assert.Contains(expected, Refused(Brand("warhammer-colour", paint)).Message);
    }

    // ---- hexBasis -------------------------------------------------------------------------

    /// <summary>
    /// The basis of a hex publishes beside it, validates against the schema enum, and is omitted
    /// where the record has no hex (a basis of no colour describes nothing) or none was recorded.
    /// </summary>
    [Fact]
    public void A_hex_basis_publishes_beside_its_hex_and_only_with_one()
    {
        PaintYaml tile = Paint("warhammer-colour/baal-red", "Baal Red", "Contrast");
        tile.Details.HexBasis = "gw-tile";
        PaintYaml hexless = Paint("warhammer-colour/nuln-oil", "Nuln Oil", "Shade");
        hexless.Details.Hex = "";
        hexless.Details.HexBasis = "chart";
        PaintYaml unknown = Paint("warhammer-colour/abaddon-black", "Abaddon Black", "Base");

        (JsonElement paints, _) = Publish(Brand("warhammer-colour", tile, hexless, unknown));
        Dictionary<string, JsonElement> byId = paints.GetProperty("paints").EnumerateArray()
            .ToDictionary(p => p.GetProperty("id").GetString()!);

        Assert.Equal("gw-tile", byId["warhammer-colour/baal-red"].GetProperty("hexBasis").GetString());
        string[] keys = [.. byId["warhammer-colour/baal-red"].EnumerateObject().Select(p => p.Name)];
        Assert.Equal(Array.IndexOf(keys, "hex") + 1, Array.IndexOf(keys, "hexBasis"));
        Assert.False(byId["warhammer-colour/nuln-oil"].TryGetProperty("hexBasis", out _));
        Assert.False(byId["warhammer-colour/abaddon-black"].TryGetProperty("hexBasis", out _));
    }

    [Fact]
    public void A_hex_basis_outside_the_vocabulary_fails_the_build()
    {
        PaintYaml paint = Paint("warhammer-colour/baal-red", "Baal Red", "Contrast");
        paint.Details.HexBasis = "guess";

        Assert.Contains("hexBasis 'guess' is not one of chart, gw-tile, override, svg-fill",
            Refused(Brand("warhammer-colour", paint)).Message);
    }

    [Fact]
    public void A_status_outside_the_four_values_fails_schema_validation()
    {
        // `delisted` was a fifth value the tool's merge still ratchets on; nothing writes it,
        // and the published enum now refuses it rather than letting a consumer meet it.
        PaintYaml paint = Paint("vallejo/black", "Black", "Model Color");
        paint.Status = "delisted";

        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => Publish(Brand("vallejo", paint)));
        Assert.Contains("paints.json", ex.Message);
    }

    // ---- brands ---------------------------------------------------------------------------

    public static TheoryData<string, string?, string?, string> BrokenLifecycles => new()
    {
        // status, renamedOn, succeededBy, expected message fragment
        { "retired", "2026-03-06", "warhammer-colour", "brand status 'retired' is neither 'former' nor absent" },
        { "former", null, "warhammer-colour", "a former brand states both renamedOn and succeededBy" },
        { "former", "2026-03-06", null, "a former brand states both renamedOn and succeededBy" },
        { "", null, "warhammer-colour", "a former brand states both renamedOn and succeededBy" },
        { "former", "6 March 2026", "warhammer-colour", "renamedOn '6 March 2026' is not a YYYY-MM-DD date" },
        { "former", "2026-03-06", "citadel-colour", "the brand is succeeded by itself" },
        { "former", "2026-03-06", "games-workshop", "succeeded by 'games-workshop', which is not a loaded brand" },
    };

    [Theory]
    [MemberData(nameof(BrokenLifecycles))]
    public void A_brand_lifecycle_that_does_not_hold_together_fails_the_build(
        string status, string? renamedOn, string? succeededBy, string expected)
    {
        BrandFile citadel = Brand("citadel-colour", Paint("citadel-colour/abaddon-black", "Abaddon Black", "Base"));
        citadel.Status = status.Length == 0 ? null : status;
        citadel.RenamedOn = renamedOn;
        citadel.SucceededBy = succeededBy;

        InvalidOperationException ex = Refused(
            citadel, Brand("warhammer-colour", Paint("warhammer-colour/abaddon-black", "Abaddon Black", "Base")));

        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void A_succession_loop_fails_the_build()
    {
        BrandFile a = Brand("a", Paint("a/x", "X", "S"));
        (a.Status, a.RenamedOn, a.SucceededBy) = ("former", "2026-01-01", "b");
        BrandFile b = Brand("b", Paint("b/x", "X", "S"));
        (b.Status, b.RenamedOn, b.SucceededBy) = ("former", "2026-02-01", "a");

        Assert.Contains("brand succession loops: a -> b -> a", Refused(a, b).Message);
    }

    [Fact]
    public void Two_files_with_one_brand_slug_fail_the_build()
    {
        Assert.Contains("two brand files declare brandSlug 'vallejo'", Refused(
            Brand("vallejo", Paint("vallejo/black", "Black", "Model Color")),
            Brand("vallejo", Paint("vallejo/white", "White", "Model Color"))).Message);
    }

    [Fact]
    public void Partitions_group_by_the_id_prefix_not_the_display_name()
    {
        // Two brand files that share a display label used to be merged into ONE partition named
        // after whichever came first; the id prefix is the key every consumer joins on.
        BrandFile first = Brand("army-painter", Paint("army-painter/black", "Black", "Warpaints"));
        BrandFile second = Brand("army-painter-fanatic", Paint("army-painter-fanatic/black", "Black", "Fanatic"));
        first.Brand = second.Brand = "The Army Painter";

        (JsonElement paints, Dictionary<string, JsonElement> partitions) = Publish(first, second);

        Assert.Equal(["army-painter", "army-painter-fanatic"], partitions.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["army-painter-fanatic/black"],
            partitions["army-painter-fanatic"].GetProperty("paints").EnumerateArray().Select(p => p.GetProperty("id").GetString()));
        Assert.Equal("The Army Painter", partitions["army-painter-fanatic"].GetProperty("brand").GetProperty("label").GetString());
        Assert.Equal(2, paints.GetProperty("counts").GetProperty("brands").GetInt32());
    }

    [Fact]
    public void No_brand_files_publish_no_brands_list()
    {
        // An empty list is never published; the consolidated document simply has no brands.
        (JsonElement paints, Dictionary<string, JsonElement> partitions) = Publish();

        Assert.False(paints.TryGetProperty("brands", out _));
        Assert.Empty(partitions);
    }
}
