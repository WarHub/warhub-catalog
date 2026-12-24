using WarHub.PaintCatalog.Tool.Enrichment;
using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;

namespace WarHub.PaintCatalog.Tool.Tests.Enrichment;

public class OverrideApplierTests
{
    private static readonly IReadOnlyList<Paint> SamplePaints =
    [
        new Paint
        {
            Name = "Mephiston Red",
            Set = "Base",
            R = 154, G = 14, B = 5,
            Hex = "#9A0E05"
        },
        new Paint
        {
            Name = "Abaddon Black",
            Set = "Base",
            R = 0, G = 0, B = 0,
            Hex = "#000000"
        }
    ];

    [Fact]
    public void Apply_NoOverridesFile_ReturnsOriginal()
    {
        IReadOnlyList<Paint> result = OverrideApplier.Apply(SamplePaints, "citadel-colour", null);

        Assert.Equal(SamplePaints.Count, result.Count);
        Assert.Equal(SamplePaints[0].Name, result[0].Name);
    }

    [Fact]
    public void Apply_NonExistentFile_ReturnsOriginal()
    {
        IReadOnlyList<Paint> result = OverrideApplier.Apply(SamplePaints, "citadel-colour", "/nonexistent/path.yaml");

        Assert.Equal(SamplePaints.Count, result.Count);
    }

    [Fact]
    public void Apply_OverridesName_MovesTheIdentityBeforeReconciliation()
    {
        // The point of the field: a base-sourced record whose UPSTREAM NAME is misspelled could
        // not be corrected at all before this. `aliases:` alone cannot do it -- the base
        // re-asserts the misspelling every run, CatalogReconciler seeds `consumed` with it, and
        // the alias is refused (CatalogReconciler.cs:38-46, :83-86), so the run mints a duplicate.
        // Rewriting the name HERE vacates the old key, exactly as the productCode correction
        // above does, and the paired alias then stitches the rename to its existing record.
        string overridesYaml = """
            citadel-colour:
              "Mephiston Red|Base":
                name: "Mephiston Scarlet"
            """;
        string path = WriteTempOverrides(overridesYaml);

        try
        {
            IReadOnlyList<Paint> result = OverrideApplier.Apply(SamplePaints, "citadel-colour", path);

            Assert.Equal("Mephiston Scarlet", result[0].Name);
            Assert.Equal("Base", result[0].Set);          // untouched
            Assert.Equal("#9A0E05", result[0].Hex);       // the rename carries the colour
            Assert.Equal("Abaddon Black", result[1].Name);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Apply_OverridesSet_Applies()
    {
        string overridesYaml = """
            citadel-colour:
              "Mephiston Red|Base":
                set: "Base (2012)"
            """;
        string path = WriteTempOverrides(overridesYaml);

        try
        {
            IReadOnlyList<Paint> result = OverrideApplier.Apply(SamplePaints, "citadel-colour", path);

            Assert.Equal("Base (2012)", result[0].Set);
            Assert.Equal("Mephiston Red", result[0].Name);
            Assert.Equal("Base", result[1].Set);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Apply_KeyedOnTheNameTheBaseEmits_NotTheCorrectedOne()
    {
        // The trap this pins: the lookup key is `{Name}|{Set}` as the base supplies it, so a
        // renaming block MUST keep the misspelling as its own key. Tidying the key to the
        // corrected name makes the block match nothing -- a silent no-op that reads like a
        // completed correction.
        string overridesYaml = """
            citadel-colour:
              "Mephiston Scarlet|Base":
                name: "Mephiston Scarlet"
            """;
        string path = WriteTempOverrides(overridesYaml);

        try
        {
            IReadOnlyList<Paint> result = OverrideApplier.Apply(SamplePaints, "citadel-colour", path);

            Assert.Equal("Mephiston Red", result[0].Name);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Apply_OverridesProductCode_Applies()
    {
        string overridesYaml = """
            citadel-colour:
              "Mephiston Red|Base":
                productCode: "99189950005"
            """;
        string path = WriteTempOverrides(overridesYaml);

        try
        {
            IReadOnlyList<Paint> result = OverrideApplier.Apply(SamplePaints, "citadel-colour", path);

            Assert.Equal("99189950005", result[0].ProductCode);
            Assert.Null(result[1].ProductCode); // Abaddon Black not overridden
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Apply_OverridesHex_Applies()
    {
        string overridesYaml = """
            citadel-colour:
              "Mephiston Red|Base":
                hex: "#AA1100"
            """;
        string path = WriteTempOverrides(overridesYaml);

        try
        {
            IReadOnlyList<Paint> result = OverrideApplier.Apply(SamplePaints, "citadel-colour", path);

            Assert.Equal("#AA1100", result[0].Hex);
            // RGB must be recomputed to stay in sync with the overridden hex
            Assert.Equal(0xAA, result[0].R);
            Assert.Equal(0x11, result[0].G);
            Assert.Equal(0x00, result[0].B);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// A hand-set hex records its basis as `override` -- including over a chart fill, whose basis
    /// it replaces -- so the swatch generator reads it as a reference. An override that leaves the
    /// hex alone leaves the basis alone, and `colourless` clears the basis with the colour.
    /// </summary>
    [Fact]
    public void Apply_HexBasis_OverrideRecordsItsOwn_ColourlessClearsIt_OtherwiseUntouched()
    {
        string path = WriteTempOverrides("""
            citadel-colour:
              "Mephiston Red|Base":
                hex: "#AA1100"
              "Abaddon Black|Base":
                productCode: "21-25"
              "Lahmian Medium|Technical":
                colourless: true
            """);
        IReadOnlyList<Paint> paints =
        [
            SamplePaints[0] with { HexBasis = HexBases.Chart },
            SamplePaints[1] with { HexBasis = HexBases.Chart },
            new Paint { Name = "Lahmian Medium", Set = "Technical", R = 1, G = 2, B = 3, Hex = "#010203", HexBasis = HexBases.GwTile },
        ];

        try
        {
            IReadOnlyList<Paint> result = OverrideApplier.Apply(paints, "citadel-colour", path);

            Assert.Equal(("#AA1100", "override"), (result[0].Hex, result[0].HexBasis));
            Assert.Equal("chart", result[1].HexBasis);
            Assert.Equal(("", null), (result[2].Hex, result[2].HexBasis));
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// `colourless: true` is an assertion with a CONSEQUENCE, and the consequence is the whole
    /// point: a varnish that keeps its #FFFFFF stand-in is still a node in the equivalence graph
    /// no matter what the flag says. That is what published a clear brush-on sealer as a deltaE 0
    /// match for five white paints across 310 rows. So the clearing is the behaviour under test,
    /// not the flag.
    ///
    /// Nothing else covers it. The two test edits that came with the field are both mechanical --
    /// a positional record ctor the compiler forced, and a name added to an ordered property list
    /// -- so reverting these four lines to `Hex = newHex, R = newR, ...` left the entire C# suite
    /// green, and the regression would not surface until the next regeneration quietly returned 94
    /// stand-in greys.
    /// </summary>
    [Fact]
    public void Apply_Colourless_ClearsTheColourAndOutranksAnExplicitHex()
    {
        string overridesYaml = """
            citadel-colour:
              "Mephiston Red|Base":
                colourless: true
              "Abaddon Black|Base":
                colourless: true
                hex: "#AA1100"
            """;
        string path = WriteTempOverrides(overridesYaml);

        try
        {
            IReadOnlyList<Paint> result = OverrideApplier.Apply(SamplePaints, "citadel-colour", path);

            Assert.True(result[0].Colourless);
            Assert.Equal("", result[0].Hex);
            Assert.Equal(0, result[0].R);
            Assert.Equal(0, result[0].G);
            Assert.Equal(0, result[0].B);

            // A `hex:` in the same block is a contradiction, and colourless wins it. Stated in the
            // applier's own comment; pinned here so the precedence cannot drift silently.
            Assert.True(result[1].Colourless);
            Assert.Equal("", result[1].Hex);
            Assert.Equal(0, result[1].R);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// The other half: an ordinary paint keeps its colour, and `Colourless` stays null rather than
    /// becoming a written `false`. Null means unstated -- nothing in the pipeline writes false --
    /// and an over-eager `Colourless = over.Colourless ?? false` would blank nothing but would
    /// publish the flag on all 8,354 records.
    /// </summary>
    [Fact]
    public void Apply_WithoutColourless_LeavesTheColourAndTheFlagAlone()
    {
        string overridesYaml = """
            citadel-colour:
              "Mephiston Red|Base":
                productCode: "22-02"
            """;
        string path = WriteTempOverrides(overridesYaml);

        try
        {
            IReadOnlyList<Paint> result = OverrideApplier.Apply(SamplePaints, "citadel-colour", path);

            Assert.Null(result[0].Colourless);
            Assert.Equal("#9A0E05", result[0].Hex);
            Assert.Equal(154, result[0].R);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Apply_OverridesEan_Applies()
    {
        string overridesYaml = """
            citadel-colour:
              "Mephiston Red|Base":
                ean: "5011921153770"
            """;
        string path = WriteTempOverrides(overridesYaml);

        try
        {
            IReadOnlyList<Paint> result = OverrideApplier.Apply(SamplePaints, "citadel-colour", path);

            Assert.Equal("5011921153770", result[0].Ean);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Apply_DifferentBrand_DoesNotAffect()
    {
        string overridesYaml = """
            vallejo:
              "Black|Model Color":
                ean: "8429551709507"
            """;
        string path = WriteTempOverrides(overridesYaml);

        try
        {
            IReadOnlyList<Paint> result = OverrideApplier.Apply(SamplePaints, "citadel-colour", path);

            // No overrides for citadel-colour, so no changes
            Assert.Null(result[0].Ean);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Apply_EmptyOverrides_ReturnsOriginal()
    {
        string overridesYaml = "{}";
        string path = WriteTempOverrides(overridesYaml);

        try
        {
            IReadOnlyList<Paint> result = OverrideApplier.Apply(SamplePaints, "citadel-colour", path);

            Assert.Equal(SamplePaints.Count, result.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Apply_OverridesPrices_Applies()
    {
        string path = WriteTempOverrides("""
            citadel-colour:
              "Mephiston Red|Base":
                priceGbp: 3.10
                priceUsd: 5.20
                priceEur: 4.05
                priceCad: 6.75
            """);

        try
        {
            IReadOnlyList<Paint> result = OverrideApplier.Apply(SamplePaints, "citadel-colour", path);

            Assert.Equal(3.10m, result[0].PriceGbp);
            Assert.Equal(5.20m, result[0].PriceUsd);
            Assert.Equal(4.05m, result[0].PriceEur);
            Assert.Equal(6.75m, result[0].PriceCad);
            Assert.Null(result[1].PriceGbp);
            // Availability deliberately does not travel with price.
            Assert.Null(result[0].SupersededBy);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Apply_RetractSection_DoesNotDisableFieldOverrides()
    {
        // `retract:` is a per-brand LIST, so it does not fit the brand-keyed override shape. A
        // single typed parse of the whole document threw on it and silently dropped EVERY field
        // override in the file; sections must bind independently.
        string path = WriteTempOverrides("""
            retract:
              citadel-colour:
                - "some|identity|key"
            citadel-colour:
              "Mephiston Red|Base":
                ean: "5011921153770"
            """);

        try
        {
            IReadOnlyList<Paint> result = OverrideApplier.Apply(SamplePaints, "citadel-colour", path);

            Assert.Equal("5011921153770", result[0].Ean);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Apply_PreservesLeadingZeroScalars()
    {
        // Each section is bound from a re-emitted node, so a numeric-looking STRING has to survive
        // that round trip with its quoting intact -- an EAN or product code that came back as an
        // integer would silently lose its leading zeros.
        string path = WriteTempOverrides("""
            citadel-colour:
              "Mephiston Red|Base":
                ean: '0011921153770'
                productCode: '0605'
            """);

        try
        {
            IReadOnlyList<Paint> result = OverrideApplier.Apply(SamplePaints, "citadel-colour", path);

            Assert.Equal("0011921153770", result[0].Ean);
            Assert.Equal("0605", result[0].ProductCode);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AppendAdditions_MintsColourlessPaint()
    {
        string path = WriteTempOverrides("""
            additions:
              citadel-colour:
                - name: Hexwraith Flame
                  set: Contrast
                  productCode: '99189960060'
                  source: GW trade announcement
            """);

        try
        {
            IReadOnlyList<Paint> result = OverrideApplier.AppendAdditions(SamplePaints, "citadel-colour", path);

            Assert.Equal(SamplePaints.Count + 1, result.Count);
            Paint minted = result[^1];
            Assert.Equal("Hexwraith Flame", minted.Name);
            Assert.Equal("Contrast", minted.Set);
            Assert.Equal("99189960060", minted.ProductCode);
            Assert.Equal("", minted.Hex);   // colour-less until a swatch/override lands
            Assert.Equal(0, minted.R);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AppendAdditions_IsIdempotentAndBrandScoped()
    {
        string path = WriteTempOverrides("""
            additions:
              citadel-colour:
                - name: Mephiston Red
                  set: Base
              vallejo:
                - name: Black
                  set: Model Color
            """);

        try
        {
            IReadOnlyList<Paint> once = OverrideApplier.AppendAdditions(SamplePaints, "citadel-colour", path);
            IReadOnlyList<Paint> twice = OverrideApplier.AppendAdditions(once, "citadel-colour", path);

            // Already present under the same {Name}|{Set}|{ProductCode}: not minted again, and the
            // other brand's addition never leaks in.
            Assert.Equal(SamplePaints.Count, once.Count);
            Assert.Equal(SamplePaints.Count, twice.Count);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AppendAdditions_TakesTheStatedStatus()
    {
        string path = WriteTempOverrides("""
            additions:
              vallejo:
                - name: Pinkish White
                  set: Model Air
                  status: suspected-discontinued
            """);

        try
        {
            Paint minted = Assert.Single(OverrideApplier.AppendAdditions([], "vallejo", path));

            Assert.Equal("suspected-discontinued", PaintRecordMapper.ToRecord(minted).Status);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AppendAdditions_TakesTheBottlesOwnSize()
    {
        string path = WriteTempOverrides("""
            additions:
              vallejo:
                - name: White 60 ml
                  set: Surface Primer
                  productCode: '73.600'
                  volumeMl: 60
                  packaging: bottle
                - name: White
                  set: Surface Primer
                  productCode: '70.600'
            """);
        try
        {
            IReadOnlyList<Paint> added = OverrideApplier.AppendAdditions([], "vallejo", path);
            Assert.Equal([(60, "bottle"), (null, null)], added.Select(p => (p.VolumeMl, p.Packaging)));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Apply_AKeyWithTheCode_NamesOneOfTheMakersNamesakes()
    {
        // Vallejo has sold two Game Air paints as "Bone White", 72.734 and 76.034.
        string path = WriteTempOverrides("""
            vallejo:
              "Bone White|Game Air|76.034":
                hex: "#D4C9A9"
              "Black|Game Air":
                ean: "8429551760515"
              "Black|Game Air|76.051":
                hex: "#010101"
            """);
        Paint Bottle(string name, string code) => new() { Name = name, Set = "Game Air", ProductCode = code, R = 195, G = 184, B = 156, Hex = "#C3B89C" };
        try
        {
            IReadOnlyList<Paint> result = OverrideApplier.Apply(
                [Bottle("Bone White", "72.734"), Bottle("Bone White", "76.034"), Bottle("Black", "76.051"), Bottle("Black", "72.751")], "vallejo", path);
            Assert.Equal(["#C3B89C", "#D4C9A9", "#010101", "#C3B89C"], result.Select(p => p.Hex));
            // The entry for the one bottle is the whole of what is said about it.
            Assert.Equal([null, null, null, "8429551760515"], result.Select(p => p.Ean));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AppendAdditions_ThenApply_LetsFieldOverridesWin()
    {
        string path = WriteTempOverrides("""
            additions:
              citadel-colour:
                - name: Hexwraith Flame
                  set: Contrast
                  productCode: '99189960060'
            citadel-colour:
              "Hexwraith Flame|Contrast":
                hex: "#1E7A2C"
            """);

        try
        {
            IReadOnlyList<Paint> minted = OverrideApplier.AppendAdditions(SamplePaints, "citadel-colour", path);
            IReadOnlyList<Paint> result = OverrideApplier.Apply(minted, "citadel-colour", path);

            Paint contrast = result.Single(p => p.Set == "Contrast");
            Assert.Equal("#1E7A2C", contrast.Hex);
            Assert.Equal(0x1E, contrast.R);   // RGB recomputed from the overridden hex
        }
        finally { File.Delete(path); }
    }

    /// <summary>
    /// The sections LineageLinker and RosterAdoption read: a brand's declared successors (the one
    /// declared lineage direction; the linker derives the reverse, see LineageLinkerTests), its
    /// `adopt:` entries, and how many `additions:` a roster brand leaves unminted. `adopt` is a
    /// section, not a brand, so field overrides are never read from it.
    /// </summary>
    [Fact]
    public void DeclaredSuccessors_Adoptions_And_AdditionCount_ReadTheirOwnSections()
    {
        string path = WriteTempOverrides("""
            additions:
              citadel-colour:
                - name: Hexwraith Flame
                  set: Contrast
            adopt:
              citadel-colour:
                "Abaddon Black|Base": "gw:21-25/base/12ml"
            citadel-colour:
              "Hexwraith Flame|Technical":
                supersededBy: " Hexwraith Flame|Contrast "
                isDiscontinued: true
              "Mephiston Red|Base":
                isDiscontinued: true
            """);

        try
        {
            Assert.Equal(new Dictionary<string, string> { ["Hexwraith Flame|Technical"] = "Hexwraith Flame|Contrast" },
                OverrideApplier.DeclaredSuccessors(path, "citadel-colour"));
            Assert.Empty(OverrideApplier.DeclaredSuccessors(path, "vallejo"));
            Assert.Empty(OverrideApplier.DeclaredSuccessors(path, "adopt"));

            Assert.Equal(new Dictionary<string, string> { ["Abaddon Black|Base"] = "gw:21-25/base/12ml" },
                OverrideApplier.Adoptions(path, "citadel-colour"));
            Assert.Empty(OverrideApplier.Adoptions(path, "warhammer-colour"));
            Assert.Empty(OverrideApplier.Adoptions(null, "citadel-colour"));

            Assert.Equal(1, OverrideApplier.AdditionCount(path, "citadel-colour"));
            Assert.Equal(0, OverrideApplier.AdditionCount(path, "warhammer-colour"));

            // The adopt section is not a brand: nothing in it applies as a field override.
            Assert.Same(SamplePaints, OverrideApplier.Apply(SamplePaints, "adopt", path));
        }
        finally { File.Delete(path); }
    }

    /// <summary>A gradient is a colour too: `colourless: true` clears it with the hex.</summary>
    [Fact]
    public void Apply_Colourless_ClearsTheGradientWithTheHex()
    {
        string path = WriteTempOverrides("citadel-colour:\n  Mephiston Red|Base:\n    colourless: true\n");
        try
        {
            var gradient = new PaintGradient
            {
                Axis = "vertical",
                Stops = [new GradientStop { Pos = 0, Hex = "#000000" }, new GradientStop { Pos = 1, Hex = "#FFFFFF" }],
            };
            List<Paint> paints = [.. SamplePaints.Select(p => p with { Gradient = gradient })];

            List<Paint> result = [.. OverrideApplier.Apply(paints, "citadel-colour", path)];

            Assert.Null(result.Single(p => p.Name == "Mephiston Red").Gradient);
            Assert.All(result.Where(p => p.Name != "Mephiston Red"), p => Assert.Same(gradient, p.Gradient));
        }
        finally { File.Delete(path); }
    }

    private static string WriteTempOverrides(string yaml)
    {
        string path = Path.GetTempFileName();
        File.WriteAllText(path, yaml);
        return path;
    }

    [Fact]
    public void Override_can_retire_a_paint_the_source_still_lists()
    {
        // Discontinuation is an ABSENCE -- the upstream source just stops listing a paint -- so
        // nothing in an Arcturus-built brand can assert it. A researched decision recorded here is
        // the only route.
        string path = WriteTempOverrides("citadel-colour:\n  Mephiston Red|Base:\n    isDiscontinued: true\n");

        IReadOnlyList<Paint> result = OverrideApplier.Apply(SamplePaints, "citadel-colour", path);

        Assert.True(result.Single(p => p.Name == "Mephiston Red").IsDiscontinued);
        Assert.False(result.Single(p => p.Name == "Abaddon Black").IsDiscontinued);
    }

    [Fact]
    public void Override_settles_a_suspected_discontinuation()
    {
        // Citadel's Glazes: GW's evidence says only that its storefront does not list them.
        string path = WriteTempOverrides("citadel-colour:\n  Mephiston Red|Base:\n    isDiscontinued: true\n");
        Paint suspected = SamplePaints[0] with
        {
            IsDiscontinued = true, Status = "suspected-discontinued", StatusBasis = "absent-from-gw-storefront",
            StatusDate = "2026-12-20", Availability = "unknown",
        };

        Paint result = OverrideApplier.Apply([suspected], "citadel-colour", path).Single();
        Assert.Equal(("discontinued", "override", null, "out_of_stock"),
            (result.Status, result.StatusBasis, result.StatusDate, result.Availability));

        // A brand with no status evidence of its own has no basis to replace.
        Paint noBasis = OverrideApplier.Apply([suspected with { StatusBasis = null }], "citadel-colour", path).Single();
        Assert.Equal(("discontinued", null), (noBasis.Status, noBasis.StatusBasis));
    }

    [Fact]
    public void Override_can_also_contradict_a_retirement_the_source_asserted()
    {
        // Authoritative both ways. `bool?` distinguishes an absent key from an explicit `false`,
        // so writing `false` is a deliberate claim that the source is wrong -- the same contract
        // every other overridable field has.
        IReadOnlyList<Paint> retired = [SamplePaints[0] with { IsDiscontinued = true }];
        string path = WriteTempOverrides("citadel-colour:\n  Mephiston Red|Base:\n    isDiscontinued: false\n");

        Assert.False(OverrideApplier.Apply(retired, "citadel-colour", path).Single().IsDiscontinued);
    }

    [Fact]
    public void A_weight_assertion_retires_the_volume_and_container_the_table_wrote()
    {
        // The live case: `Foam Primer and Coat - Black 250gr|Primer` in data/paints/overrides.yaml.
        // By the time Apply runs, VolumeEnricher has already stamped Green Stuff World's brand-wide
        // 17 ml dropper onto the record (PaintCatalogApp.cs:223), so this is the only mechanism in
        // the pipeline that can withdraw a volume -- an override cannot write `volumeMl: null`,
        // because YamlDotNet cannot tell that from the key being absent.
        IReadOnlyList<Paint> stamped =
            [SamplePaints[0] with { VolumeMl = 17, Packaging = "dropper" }];
        string path = WriteTempOverrides("citadel-colour:\n  Mephiston Red|Base:\n    weightG: 250\n");

        try
        {
            Paint result = OverrideApplier.Apply(stamped, "citadel-colour", path).Single();

            Assert.Equal(250, result.WeightG);
            Assert.Null(result.VolumeMl);
            Assert.Null(result.Packaging);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_volume_assertion_still_behaves_exactly_as_it_did_before_weightG_existed()
    {
        // 63 `volumeMl:` lines in the committed overrides file depend on this, including the 15
        // Green Stuff World per-record figures the mixed sets need. A volume override replaces the
        // volume, keeps the container it says nothing about, and leaves no mass behind.
        IReadOnlyList<Paint> stamped =
            [SamplePaints[0] with { VolumeMl = 17, Packaging = "dropper" }];
        string path = WriteTempOverrides("citadel-colour:\n  Mephiston Red|Base:\n    volumeMl: 60\n");

        try
        {
            Paint result = OverrideApplier.Apply(stamped, "citadel-colour", path).Single();

            Assert.Equal(60, result.VolumeMl);
            Assert.Equal("dropper", result.Packaging);
            Assert.Null(result.WeightG);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// `role:` is the per-record last word over RoleClassifier, which has already run by the
    /// time Apply does. It changes nothing else, and a record the block does not mention keeps
    /// the classifier's answer.
    /// </summary>
    [Fact]
    public void Apply_Role_OutranksTheClassifier_AndTouchesNothingElse()
    {
        IReadOnlyList<Paint> classified =
            [SamplePaints[0] with { Role = "colour" }, SamplePaints[1] with { Role = "colour" }];
        string path = WriteTempOverrides("citadel-colour:\n  Mephiston Red|Base:\n    role: tool\n");

        try
        {
            IReadOnlyList<Paint> result = OverrideApplier.Apply(classified, "citadel-colour", path);

            Assert.Equal("tool", result[0].Role);
            Assert.Equal("#9A0E05", result[0].Hex);
            Assert.Null(result[0].Colourless);
            Assert.Equal("colour", result[1].Role);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// The vocabulary is closed, and the file is hand-edited: a misspelled role must stop the
    /// run rather than publish. Bind() would otherwise accept any string.
    /// </summary>
    /// <summary>Monument's AdeptiCon paints reach the tool filed with its primers. Corrected to their own range they are colours.</summary>
    [Fact]
    public void Apply_ThatMovesAPaint_ReadsItsRoleAgain()
    {
        string path = Path.GetTempFileName();
        File.WriteAllText(path, """
            monument-pro-acryl:
              Red Oxide|Monument Pro Acrylic Primer:
                set: Monument Pro Signature Series
              PRIME Black|Monument Pro Acrylic Primer:
                ean: '655368004032'
            """);
        try
        {
            Paint[] paints = [.. new[] { "Red Oxide", "PRIME Black" }.Select(name => new Paint
            {
                Name = name, Set = "Monument Pro Acrylic Primer", R = 1, G = 1, B = 1, Hex = "#010101", Role = RoleClassifier.Primer,
            })];

            Assert.Equal([RoleClassifier.Colour, RoleClassifier.Primer],
                OverrideApplier.Apply(paints, "monument-pro-acryl", path).Select(p => p.Role));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Apply_RoleOutsideTheVocabulary_FailsTheRun()
    {
        string path = WriteTempOverrides("citadel-colour:\n  Mephiston Red|Base:\n    role: varnsh\n");

        try
        {
            var ex = Assert.Throws<InvalidOperationException>(
                () => OverrideApplier.Apply(SamplePaints, "citadel-colour", path));
            Assert.Contains("role 'varnsh' is not in the vocabulary", ex.Message);
            Assert.Contains("Mephiston Red|Base", ex.Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static PaintRecord Archived(string name, string hex = "#FFFFFF", string status = "current",
        string availability = "unknown", string? role = "colour") => new()
    {
        Name = name, Category = "paint", Status = status, Availability = availability,
        FirstSeen = "2026-01-15", ProductCode = "X-22", Ean = "4950344000227", Role = role,
        Details = new PaintDetails
        {
            Set = "Acrylics Mini Gloss", R = 255, G = 255, B = 255, Hex = hex,
            VolumeMl = 10, Container = "jar", Type = "Standard", Finish = "Gloss",
        },
    };

    /// <summary>
    /// The archived path: the same overrides land on a record no source asserted, and the three
    /// fields the working shape cannot hold -- firstSeen, status, availability -- come through
    /// untouched. A colourless override clears the stand-in hex in place, exactly as on the
    /// fresh path; a role override lands; a record the file does not mention is returned as is.
    /// </summary>
    [Fact]
    public void ApplyToArchived_LandsTheFieldOverrides_AndKeepsWhatTheWorkingShapeCannotHold()
    {
        string path = WriteTempOverrides("""
            tamiya:
              "Clear|Acrylics Mini Gloss":
                colourless: true
              "Flat red|Acrylics Mini Gloss":
                role: primer
                volumeMl: 23
              "Gone|Acrylics Mini Gloss":
                isDiscontinued: true
            """);

        try
        {
            IReadOnlyList<PaintRecord> result = OverrideApplier.ApplyToArchived(
            [
                Archived("Clear", status: "suspected-discontinued", availability: "unknown", role: "varnish"),
                Archived("Flat red", hex: "#B41E14"),
                Archived("Gone", hex: "#010101"),
                Archived("Untouched", hex: "#020202"),
            ], "tamiya", path);

            PaintRecord clear = result[0];
            Assert.True(clear.Colourless);
            Assert.Equal("", clear.Details.Hex);
            Assert.Equal(0, clear.Details.R);
            Assert.Equal("varnish", clear.Role);
            Assert.Equal("2026-01-15", clear.FirstSeen);                    // never on the working shape
            Assert.Equal("suspected-discontinued", clear.Status);           // would collapse to "discontinued" through the mapper
            Assert.Equal("unknown", clear.Availability);

            PaintRecord flatRed = result[1];
            Assert.Equal("primer", flatRed.Role);
            Assert.Equal(23, flatRed.Details.VolumeMl);
            Assert.Equal("#B41E14", flatRed.Details.Hex);
            Assert.Equal("2026-01-15", flatRed.FirstSeen);
            Assert.Equal("current", flatRed.Status);

            // The one override that legitimately rewrites status: the mapper's reading wins.
            Assert.Equal("discontinued", result[2].Status);
            Assert.Equal("out_of_stock", result[2].Availability);

            Assert.Equal(Archived("Untouched", hex: "#020202"), result[3]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ApplyToArchived_WithoutAFile_ReturnsTheRecordsUntouched()
    {
        IReadOnlyList<PaintRecord> records = [Archived("Clear")];
        Assert.Same(records, OverrideApplier.ApplyToArchived(records, "tamiya", null));
        Assert.Same(records, OverrideApplier.ApplyToArchived(records, "tamiya", "/nonexistent/overrides.yaml"));
    }

    /// <summary>
    /// Mr Hobby's Gundam colours were one name out of step upstream. Correcting them gives a paint the
    /// very name and code the source uses for its neighbour, so each must be known by what the source
    /// called it, and corrected once.
    /// </summary>
    [Fact]
    public void CorrectIdentities_MovesNeighbouringNames_AndApplyStillFindsEachOverride()
    {
        string path = WriteTempOverrides("""
            mr-hobby:
              "MS Blue|Gundam":
                name: MS White
                ean: '111'
              "MS Yellow|Gundam":
                name: MS Blue
                productCode: UG2
                ean: '222'
              "White|Modulation|C38":
                set: Mr Color
            """);
        static Paint P(string name, string set, string code) =>
            new() { Name = name, Set = set, ProductCode = code, R = 0, G = 0, B = 0, Hex = "#000000" };
        IReadOnlyList<Paint> upstream =
            [P("MS Blue", "Gundam", "UG1"), P("MS Yellow", "Gundam", "UG3"), P("White", "Modulation", "C38"), P("White", "Modulation", "C39")];

        try
        {
            IReadOnlyList<Paint> corrected = OverrideApplier.CorrectIdentities(upstream, "mr-hobby", path);
            IReadOnlyList<Paint> withAdded = OverrideApplier.CorrectIdentities([.. corrected, P("MS Green", "Gundam", "UG6")], "mr-hobby", path);
            IReadOnlyList<Paint> result = OverrideApplier.Apply(withAdded, "mr-hobby", path);

            (string, string, string?)[] expected =
                [("MS White", "Gundam", "UG1"), ("MS Blue", "Gundam", "UG2"), ("White", "Mr Color", "C38"), ("White", "Modulation", "C39"), ("MS Green", "Gundam", "UG6")];
            Assert.Equal(expected, withAdded.Select(p => (p.Name, p.Set, p.ProductCode)));
            Assert.Equal(expected, result.Select(p => (p.Name, p.Set, p.ProductCode)));
            Assert.Equal(["111", "222", null, null, null], result.Select(p => p.Ean));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
