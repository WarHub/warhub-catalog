using WarHub.PaintCatalog.Tool.Enrichment;
using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Tests.Enrichment;

public class HarvestApplierTests
{
    private static readonly IReadOnlyList<Paint> SamplePaints =
    [
        new Paint { Name = "Dead White", Set = "Game Color", ProductCode = "72.001", R = 255, G = 255, B = 255, Hex = "#FFFFFF" },
        new Paint { Name = "Black", Set = "Model Color", ProductCode = "70.950", R = 35, G = 29, B = 29, Hex = "#231D1D", Ean = "8429551709507", ImageUrl = "https://existing/img.jpg" },
    ];

    private static string WriteHarvestDir(string yaml, string fileName = "vallejo.yaml")
    {
        string dir = Path.Combine(Path.GetTempPath(), $"harvest-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, fileName), yaml);
        return dir;
    }

    [Fact]
    public void Load_MissingDirectory_ReturnsEmpty()
    {
        Assert.Empty(HarvestApplier.Load(null));
        Assert.Empty(HarvestApplier.Load(Path.Combine(Path.GetTempPath(), "nope-" + Guid.NewGuid())));
    }

    [Fact]
    public void Load_MalformedFile_IsSkippedNotFatal()
    {
        string dir = WriteHarvestDir(": not [ yaml");
        try
        {
            Assert.Empty(HarvestApplier.Load(dir));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void ApplyEnrichment_FillsBlankEanAndImageUrl_NeverOverwrites()
    {
        string dir = WriteHarvestDir("""
            vallejo:
              enrich:
                "Dead White|Game Color":
                  imageUrl: "https://acrylicosvallejo.com/img/72001.jpg"
                  sku: "72.001"
                  source: mfr-vallejo
                "Black|Model Color":
                  ean: "9999999999999"
                  imageUrl: "https://acrylicosvallejo.com/img/70950.jpg"
            """);
        try
        {
            var harvests = HarvestApplier.Load(dir);
            IReadOnlyList<Paint> result = HarvestApplier.ApplyEnrichment(SamplePaints, "vallejo", harvests);

            Paint deadWhite = result.Single(p => p.Name == "Dead White");
            Assert.Equal("https://acrylicosvallejo.com/img/72001.jpg", deadWhite.ImageUrl);
            Assert.Null(deadWhite.Ean); // entry had no ean; sku must never touch ProductCode/Ean
            Assert.Equal("72.001", deadWhite.ProductCode);

            Paint black = result.Single(p => p.Name == "Black");
            Assert.Equal("8429551709507", black.Ean); // existing value wins over harvest
            Assert.Equal("https://existing/img.jpg", black.ImageUrl);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void ApplyEnrichment_CarriesTheMakersWordThatItWithdrewAPaintAndWhatReplacedIt()
    {
        string dir = WriteHarvestDir("""
            vallejo:
              enrich:
                "Dead White|Game Color":
                  status: discontinued
                  supersededBy: "Dead White|Game Color 2"
            """);
        try
        {
            IReadOnlyList<Paint> result = HarvestApplier.ApplyEnrichment(SamplePaints, "vallejo", HarvestApplier.Load(dir));

            Paint deadWhite = result.Single(p => p.Name == "Dead White");
            Assert.Equal(("discontinued", true, "Dead White|Game Color 2"), (deadWhite.Status, deadWhite.IsDiscontinued, deadWhite.SupersededBy));
            Paint black = result.Single(p => p.Name == "Black");
            Assert.Equal((null, false, null), (black.Status, black.IsDiscontinued, black.SupersededBy));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void ApplyEnrichment_UnknownBrand_ReturnsOriginal()
    {
        string dir = WriteHarvestDir("""
            vallejo:
              enrich:
                "Dead White|Game Color": { imageUrl: "x" }
            """);
        try
        {
            var harvests = HarvestApplier.Load(dir);
            Assert.Same(SamplePaints, HarvestApplier.ApplyEnrichment(SamplePaints, "turbo-dork", harvests));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void AppendAdditions_AddsNewPaint_WithEmptyHexAndSkipsExistingIdentity()
    {
        string dir = WriteHarvestDir("""
            vallejo:
              additions:
                - name: Old Copper
                  set: True Metallic Metal
                  productCode: "77.703"
                  imageUrl: "https://acrylicosvallejo.com/img/77703.jpg"
                  source: mfr-vallejo
                - name: Dead White
                  set: Game Color
                  productCode: "72.001"
                - name: ""
                  set: True Metallic Metal
            """);
        try
        {
            var harvests = HarvestApplier.Load(dir);
            IReadOnlyList<Paint> result = HarvestApplier.AppendAdditions(SamplePaints, "vallejo", harvests);

            Assert.Equal(3, result.Count); // 2 existing + Old Copper; duplicate + nameless skipped
            Paint added = result.Single(p => p.Name == "Old Copper");
            Assert.Equal("True Metallic Metal", added.Set);
            Assert.Equal("77.703", added.ProductCode);
            Assert.Equal("", added.Hex);
            Assert.Equal(0, added.R);
            Assert.Equal("https://acrylicosvallejo.com/img/77703.jpg", added.ImageUrl);
            Assert.Single(result, p => p.Name == "Dead White"); // not duplicated
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void AppendAdditions_CarriesEveryArticleNumberAndWhatReplacedThePaint()
    {
        string dir = WriteHarvestDir("""
            vallejo:
              additions:
                - name: Old Copper
                  set: True Metallic Metal
                  productCode: "77.703"
                  itemNumber: AB0012
                  additionalItemNumbers: [AB0012EP]
                  status: discontinued
                  supersededBy: "Copper|Game Color"
            """);
        try
        {
            Paint added = HarvestApplier.AppendAdditions(SamplePaints, "vallejo", HarvestApplier.Load(dir)).Single(p => p.Name == "Old Copper");

            Assert.Equal(["AB0012", "AB0012EP"], added.Skus!.Select(s => s.Code));
            Assert.Equal(("discontinued", true, "Copper|Game Color"), (added.Status, added.IsDiscontinued, added.SupersededBy));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void AJarSoldByItsWeight_HasNoVolume()
    {
        var harvests = new Dictionary<string, HarvestApplier.BrandHarvest>
        {
            ["vallejo"] = new()
            {
                Enrich = new() { ["Dead White|Game Color"] = new() { WeightG = 145, Container = "jar" } },
                Additions = [new() { Name = "Black Lava", Set = "Diorama FX", ProductCode = "26.214", WeightG = 290, Container = "jar" }],
            },
        };

        Paint enriched = HarvestApplier.ApplyEnrichment([SamplePaints[0] with { VolumeMl = 18, Packaging = "dropper" }], "vallejo", harvests).Single();
        Assert.Equal((null, 145, "jar"), (enriched.VolumeMl, enriched.WeightG, enriched.Packaging));

        Paint added = HarvestApplier.AppendAdditions([], "vallejo", harvests).Single();
        Assert.Equal((null, 290, "jar"), (added.VolumeMl, added.WeightG, added.Packaging));
    }

    [Fact]
    public void AnAddedPaintItsMakerDropped_IsSuspected()
    {
        var harvests = new Dictionary<string, HarvestApplier.BrandHarvest>
        {
            ["reaper"] = new()
            {
                Additions =
                [
                    new() { Name = "Rose Gold", Set = "Core Colors", ProductCode = "9337", Status = "suspected-discontinued" },
                    new() { Name = "Black Indigo", Set = "Core Colors", ProductCode = "9328" },
                ],
            },
        };

        Assert.Equal(
            [("suspected-discontinued", true), (null, false)],
            HarvestApplier.AppendAdditions([], "reaper", harvests).Select(p => (p.Status, p.IsDiscontinued)));
    }

    [Fact]
    public void AppendAdditions_KeepsSameNameVariantsWithDistinctCodes()
    {
        // Variant ranges reuse one colour name across coded variants (TMM ships each colour
        // as 4 codes) — the skip key must include the code or 3 of these 4 vanish.
        string dir = WriteHarvestDir("""
            vallejo:
              additions:
                - { name: Sterling Silver, set: True Metallic Metal, productCode: "77.101" }
                - { name: Sterling Silver, set: True Metallic Metal, productCode: "77.121" }
                - { name: Sterling Silver, set: True Metallic Metal, productCode: "77.141" }
                - { name: Sterling Silver, set: True Metallic Metal, productCode: "77.161" }
                - { name: Sterling Silver, set: True Metallic Metal, productCode: "77.161" }
            """);
        try
        {
            var harvests = HarvestApplier.Load(dir);
            IReadOnlyList<Paint> result = HarvestApplier.AppendAdditions(SamplePaints, "vallejo", harvests);
            Assert.Equal(4, result.Count(p => p.Name == "Sterling Silver")); // exact dupe skipped
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void AppendAdditions_NoHarvestForBrand_ReturnsOriginal()
    {
        Assert.Same(SamplePaints, HarvestApplier.AppendAdditions(
            SamplePaints, "vallejo", new Dictionary<string, HarvestApplier.BrandHarvest>()));
    }

    [Fact]
    public void Enrichment_on_an_ambiguous_key_lands_only_on_the_paint_its_sku_names()
    {
        // `{Name}|{Set}` is not unique -- identity is set|name|productCode|hex. Applying to every
        // match put one store photo on both Vallejo "Bloody Red|Game Air" paints (35 such keys).
        IReadOnlyList<Paint> paints =
        [
            new Paint { Name = "Bloody Red", Set = "Game Air", ProductCode = "72.710", R = 205, G = 50, B = 48, Hex = "#CD3230" },
            new Paint { Name = "Bloody Red", Set = "Game Air", ProductCode = "76.010", R = 212, G = 28, B = 28, Hex = "#D41C1C" },
        ];
        var harvests = new Dictionary<string, HarvestApplier.BrandHarvest>
        {
            ["vallejo"] = new HarvestApplier.BrandHarvest
            {
                Enrich = new Dictionary<string, HarvestApplier.HarvestEntry>
                {
                    ["Bloody Red|Game Air"] = new() { ImageUrl = "https://example/76-010.jpg", Sku = "76.010" },
                },
            },
        };

        IReadOnlyList<Paint> result = HarvestApplier.ApplyEnrichment(paints, "vallejo", harvests);

        Assert.Null(result.Single(p => p.ProductCode == "72.710").ImageUrl);
        Assert.Equal("https://example/76-010.jpg", result.Single(p => p.ProductCode == "76.010").ImageUrl);
    }

    /// <summary>
    /// The harvest files paints that share a name under their code. The barcode of a pair is worth
    /// nothing unless each lands on its own paint, whatever the shop calls the code (`C20` for 20).
    /// </summary>
    [Fact]
    public void Enrichment_keyed_by_code_reaches_each_of_the_paints_that_share_a_name()
    {
        IReadOnlyList<Paint> paints =
        [
            new Paint { Name = "Light Blue", Set = "Mr Color", ProductCode = "20", R = 0, G = 0, B = 0, Hex = "#000000" },
            new Paint { Name = "Light Blue", Set = "Mr Color", ProductCode = "323", R = 0, G = 0, B = 0, Hex = "#000000" },
        ];
        var harvests = new Dictionary<string, HarvestApplier.BrandHarvest>
        {
            ["mr-hobby"] = new()
            {
                Enrich = new()
                {
                    ["Light Blue|Mr Color|20"] = new() { Ean = "4973028535792", Sku = "C20" },
                    ["Light Blue|Mr Color|323"] = new() { Ean = "4973028717518", Sku = "C323" },
                },
            },
        };

        Assert.Equal(["4973028535792", "4973028717518"],
            HarvestApplier.ApplyEnrichment(paints, "mr-hobby", harvests).Select(p => p.Ean));
    }

    /// <summary>A size the maker states travels with the paint, new or known, and beats the size of its range.</summary>
    [Fact]
    public void A_stated_size_is_carried_and_beats_the_ranges_own()
    {
        var harvests = new Dictionary<string, HarvestApplier.BrandHarvest>
        {
            ["ak-interactive"] = new()
            {
                Enrich = new() { ["Grey Primer|Primer (3rd Gen)"] = new() { VolumeMl = 100, Container = "bottle" } },
                Additions = [new() { Name = "Medium", Set = "Quick Gen", ProductCode = "AK17081", VolumeMl = 60, Container = "bottle" }],
            },
        };
        IReadOnlyList<Paint> known =
            [new Paint { Name = "Grey Primer", Set = "Primer (3rd Gen)", R = 0, G = 0, B = 0, Hex = "#000000", VolumeMl = 18, Packaging = "dropper" }];

        IReadOnlyList<Paint> result = HarvestApplier.ApplyEnrichment(
            HarvestApplier.AppendAdditions(known, "ak-interactive", harvests), "ak-interactive", harvests);

        Assert.Equal([("Grey Primer", 100m, "bottle"), ("Medium", 60m, "bottle")],
            result.Select(p => (p.Name, (decimal)p.VolumeMl!, p.Packaging!)));
    }

    [Fact]
    public void Enrichment_on_an_ambiguous_key_the_sku_cannot_resolve_is_skipped_entirely()
    {
        // Guessing which of two paints a photo belongs to is worse than leaving both blank.
        IReadOnlyList<Paint> paints =
        [
            new Paint { Name = "Black", Set = "Game Color", ProductCode = "72.051", R = 0, G = 0, B = 0, Hex = "#000000" },
            new Paint { Name = "Black", Set = "Game Color", ProductCode = "72.094", R = 0, G = 0, B = 0, Hex = "#000000" },
        ];
        var harvests = new Dictionary<string, HarvestApplier.BrandHarvest>
        {
            ["vallejo"] = new HarvestApplier.BrandHarvest
            {
                Enrich = new Dictionary<string, HarvestApplier.HarvestEntry>
                {
                    ["Black|Game Color"] = new() { ImageUrl = "https://example/black.jpg", Sku = "99.999" },
                },
            },
        };

        Assert.All(HarvestApplier.ApplyEnrichment(paints, "vallejo", harvests), p => Assert.Null(p.ImageUrl));
    }

    [Fact]
    public void An_addition_says_whether_the_maker_sells_it_on_its_own()
    {
        var harvests = new Dictionary<string, HarvestApplier.BrandHarvest>
        {
            ["mr-hobby"] = new()
            {
                Additions =
                [
                    new() { Name = "Pale Orange", Set = "Mr Color Bome Flesh Set", ProductCode = "BC01", SoldSeparately = false },
                    new() { Name = "Rosy Peach", Set = "Mr Color Lascivus", ProductCode = "CL07" },
                ],
            },
        };

        Assert.Equal([false, null], HarvestApplier.AppendAdditions([], "mr-hobby", harvests).Select(p => p.SoldSeparately));
    }

    [Fact]
    public void A_paint_with_no_code_gets_the_one_its_makers_shop_states()
    {
        Paint P(string name, string? code = null) => new() { Name = name, Set = "Base", ProductCode = code, R = 1, G = 1, B = 1, Hex = "#010101" };
        IReadOnlyList<Paint> paints = [P("Ivory"), P("Umber"), P("Coal", "C-3"), P("Slate"), P("Moss"), P("Rust"), P("Sand", "C-9")];
        HarvestApplier.HarvestEntry E(string sku, string source = "mfr-shop") => new() { Sku = sku, Source = source };
        var harvests = new Dictionary<string, HarvestApplier.BrandHarvest>
        {
            ["brand"] = new()
            {
                Enrich = new Dictionary<string, HarvestApplier.HarvestEntry>
                {
                    ["Ivory|Base"] = E("C-1"),
                    ["Umber|Base"] = E("R-2", "retailer"),  // not the maker's
                    ["Coal|Base"] = E("C-4"),               // has one
                    ["Slate|Base"] = E("C-5"),              // one code, two paints
                    ["Moss|Base"] = E("c-5"),
                    ["Rust|Base"] = E("C-9"),               // another paint's
                },
            },
        };

        Assert.Equal(["C-1", null, "C-3", null, null, null, "C-9"],
            HarvestApplier.FillCodes(paints, "brand", harvests).Select(p => p.ProductCode));
        Assert.Same(paints, HarvestApplier.FillCodes(paints, "other", harvests));
    }

    [Fact]
    public void An_article_number_is_a_sku_and_a_second_barcode_stays_beside_the_first()
    {
        string dir = WriteHarvestDir("""
            tamiya:
              enrich:
                "Flat black|Acrylics Mini Flat":
                  sku: XF-1
                  itemNumber: "81701"
                  ean: "4950344995684"
                  additionalEans: ["4950344069507"]
              additions:
              - name: Flat black
                set: Acrylics Flat
                productCode: XF-1
                itemNumber: "81301"
                ean: "49376210"
            """, "tamiya.yaml");
        try
        {
            var harvests = HarvestApplier.Load(dir);
            Paint[] archive = [new Paint { Name = "Flat black", Set = "Acrylics Mini Flat", ProductCode = "XF-1", R = 43, G = 43, B = 43, Hex = "#2B2B2B" }];
            IReadOnlyList<Paint> result = HarvestApplier.AppendAdditions(
                HarvestApplier.ApplyEnrichment(archive, "tamiya", harvests), "tamiya", harvests);

            Paint mini = result.Single(p => p.Set == "Acrylics Mini Flat");
            Assert.Equal("XF-1", mini.ProductCode);
            Assert.Equal("81701", Assert.Single(mini.Skus!).Code);
            Assert.Equal("4950344995684", mini.Ean);
            Assert.Equal(["4950344069507"], mini.AdditionalEans);

            Paint jar = result.Single(p => p.Set == "Acrylics Flat");
            Assert.Equal("81301", Assert.Single(jar.Skus!).Code);
            Assert.Equal("49376210", jar.Ean); // 8 digits, as printed
            Assert.Null(jar.AdditionalEans);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
