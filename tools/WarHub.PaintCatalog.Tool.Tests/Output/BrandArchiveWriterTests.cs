using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Output;

namespace WarHub.PaintCatalog.Tool.Tests.Output;

public class BrandArchiveWriterTests
{
    private static PaintRecord R(string name, string set = "Base", string? code = "0605",
        string hex = "#000000", string? ean = "5011921027330", string? firstSeen = "2026-07-07") => new()
    {
        Name = name, Category = "paint", Status = "current", Availability = "unknown",
        FirstSeen = firstSeen, ProductCode = code, Ean = ean, ImageUrl = null,
        Details = new PaintDetails
        {
            Set = set, R = 0, G = 0, B = 0, Hex = hex,
            VolumeMl = 12, Container = "pot", Type = "Base", Finish = "Matte",
        },
    };

    private static string NewTempDir() =>
        Path.Combine(Path.GetTempPath(), "warhub-paint-test", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Write_QuotesNumericEanAndProductCode()
    {
        var archive = new BrandArchive
        {
            Brand = "Citadel",
            BrandSlug = "citadel-colour",
            Paints = [R("Abaddon Black")],
        };
        string dir = NewTempDir();
        try
        {
            await BrandArchiveWriter.WriteAsync(archive, dir, TestContext.Current.CancellationToken);
            string yaml = await File.ReadAllTextAsync(Path.Combine(dir, "brands", "citadel-colour.yaml"), TestContext.Current.CancellationToken);
            Assert.Contains("ean: '5011921027330'", yaml);
            Assert.Contains("productCode: '0605'", yaml);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task WriteThenLoad_RoundTrips()
    {
        var archive = new BrandArchive
        {
            Brand = "Citadel",
            BrandSlug = "citadel-colour",
            Paints = [R("Abaddon Black"), R("Mephiston Red", hex: "#7d1719", code: "0606", ean: "5011921027331")],
        };
        string dir = NewTempDir();
        try
        {
            await BrandArchiveWriter.WriteAsync(archive, dir, TestContext.Current.CancellationToken);
            string filePath = Path.Combine(dir, "brands", "citadel-colour.yaml");

            IReadOnlyList<PaintRecord> loaded = await BrandArchiveWriter.LoadAsync(filePath, TestContext.Current.CancellationToken);

            Assert.Equal(2, loaded.Count);
            Assert.Contains(loaded, p => p.Name == "Abaddon Black" && p.Ean == "5011921027330");
            Assert.Contains(loaded, p => p.Name == "Mephiston Red" && p.Ean == "5011921027331");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// `role` is a scalar, so the IReadOnlyList trap below cannot bite it -- but every new
    /// top-level property still has to be proven to come back through LoadAsync, in its place
    /// beside `colourless`, before the regeneration stamps it on 8,521 records.
    /// </summary>
    [Fact]
    public async Task WriteThenLoad_RoundTripsRoleBesideColourless()
    {
        var archive = new BrandArchive
        {
            Brand = "Citadel",
            BrandSlug = "citadel-colour",
            Paints =
            [
                R("Abaddon Black") with { Role = "colour" },
                R("'Ardcoat", hex: "", code: "0607", ean: "5011921027332") with { Colourless = true, Role = "varnish" },
            ],
        };
        string dir = NewTempDir();
        try
        {
            await BrandArchiveWriter.WriteAsync(archive, dir, TestContext.Current.CancellationToken);
            string filePath = Path.Combine(dir, "brands", "citadel-colour.yaml");
            string yaml = (await File.ReadAllTextAsync(filePath, TestContext.Current.CancellationToken)).Replace("\r\n", "\n");
            Assert.Contains("  colourless: true\n  role: varnish\n  firstSeen:", yaml);
            Assert.Contains("  availability: unknown\n  role: colour\n  firstSeen:", yaml);

            IReadOnlyList<PaintRecord> loaded = await BrandArchiveWriter.LoadAsync(filePath, TestContext.Current.CancellationToken);

            Assert.Equal("colour", loaded.Single(p => p.Name == "Abaddon Black").Role);
            PaintRecord varnish = loaded.Single(p => p.Name == "'Ardcoat");
            Assert.Equal("varnish", varnish.Role);
            Assert.True(varnish.Colourless);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// The stored id is written right after `name`, so `- name:` stays each record's first line,
    /// and comes back through LoadArchiveAsync with the brand's retired ids -- a list, so it gets
    /// the round trip the IReadOnlyList trap below demands of every list property.
    /// </summary>
    [Fact]
    public async Task WriteThenLoad_RoundTripsTheIdAfterTheName_AndTheRetiredIds()
    {
        var archive = new BrandArchive
        {
            Brand = "Citadel",
            BrandSlug = "citadel-colour",
            RetiredIds = ["citadel-colour/ghost-ash", "citadel-colour/old-pot"],
            Paints = [R("Abaddon Black") with { Id = "citadel-colour/abaddon-black" }],
        };
        string dir = NewTempDir();
        try
        {
            await BrandArchiveWriter.WriteAsync(archive, dir, TestContext.Current.CancellationToken);
            string filePath = Path.Combine(dir, "brands", "citadel-colour.yaml");
            string yaml = (await File.ReadAllTextAsync(filePath, TestContext.Current.CancellationToken)).Replace("\r\n", "\n");
            Assert.Contains(
                "license: MIT\nretiredIds:\n- citadel-colour/ghost-ash\n- citadel-colour/old-pot\npaints:\n"
                + "- name: Abaddon Black\n  id: citadel-colour/abaddon-black\n  category: paint\n", yaml);

            BrandArchive? loaded = await BrandArchiveWriter.LoadArchiveAsync(filePath, TestContext.Current.CancellationToken);

            Assert.NotNull(loaded);
            Assert.Equal(["citadel-colour/ghost-ash", "citadel-colour/old-pot"], loaded.RetiredIds);
            Assert.Equal("citadel-colour/abaddon-black", Assert.Single(loaded.Paints).Id);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// Every #252 release field, written and read back -- not just written, for the reason the
    /// AdditionalEans docstring gives -- including the nested SKU list and gradient, and the
    /// brand's own lifecycle on the envelope. A code that looks like a number stays a string.
    /// </summary>
    [Fact]
    public async Task WriteThenLoad_RoundTripsTheReleaseFields_AndTheBrandLifecycle()
    {
        PaintRecord baal = R("Baal Red", set: "Contrast", code: "99189960259", hex: "#8a1a1a", ean: "5011921262489") with
        {
            Id = "warhammer-colour/baal-red",
            Status = "suspected-discontinued",
            StatusBasis = "absent-from-gw-storefront",
            StatusDate = "2026-11-02",
            Introduced = "2026-09-25",
            ReleaseKey = "gw:29-67/contrast/18ml",
            Lineage = "gw:29-67",
            FormerNames = ["Baal Red Wash"],
            AdditionalEans = ["5011921263196"],
            Skus =
            [
                new PaintSku { Code = "56189960259", Ean = "5011921263196", Region = "JUC" },
                new PaintSku { Code = "99189960259", Ean = "5011921262489", Region = "ROW", Introduced = "2026-09-25", Withdrawn = "2026-12-01" },
            ],
        };
        baal = baal with
        {
            Details = baal.Details with
            {
                Gradient = new PaintGradient
                {
                    Axis = "vertical",
                    Stops = [new GradientStop { Pos = 0, Hex = "#c0392b" }, new GradientStop { Pos = 0.125, Hex = "#8a1a1a" }, new GradientStop { Pos = 1, Hex = "#3d0a0a" }],
                },
                ColourFamily = "Red",
                ColourGroup = "Doombull Brown",
                Tone = 3,
            },
        };
        var archive = new BrandArchive
        {
            Brand = "Citadel Colour",
            BrandSlug = "citadel-colour",
            Status = "former",
            RenamedOn = "2026-03-06",
            SucceededBy = "warhammer-colour",
            Paints = [baal],
        };
        string dir = NewTempDir();
        try
        {
            await BrandArchiveWriter.WriteAsync(archive, dir, TestContext.Current.CancellationToken);
            string filePath = Path.Combine(dir, "brands", "citadel-colour.yaml");
            string yaml = (await File.ReadAllTextAsync(filePath, TestContext.Current.CancellationToken)).Replace("\r\n", "\n");
            Assert.Contains("brandSlug: citadel-colour\nstatus: former\nrenamedOn: '2026-03-06'\nsucceededBy: warhammer-colour\n", yaml);
            Assert.Contains("- code: '56189960259'\n", yaml);

            BrandArchive loaded = (await BrandArchiveWriter.LoadArchiveAsync(filePath, TestContext.Current.CancellationToken))!;
            Assert.Equal(("former", "2026-03-06", "warhammer-colour"), (loaded.Status, loaded.RenamedOn, loaded.SucceededBy));
            PaintRecord back = Assert.Single(loaded.Paints);
            Assert.Equal(
                (baal.Status, baal.StatusBasis, baal.StatusDate, baal.Introduced, baal.ReleaseKey, baal.Lineage),
                (back.Status, back.StatusBasis, back.StatusDate, back.Introduced, back.ReleaseKey, back.Lineage));
            Assert.Equal(baal.FormerNames, back.FormerNames);
            Assert.Equal(baal.Skus, back.Skus);
            Assert.Equal(baal.Details.Gradient.Axis, back.Details.Gradient!.Axis);
            Assert.Equal(baal.Details.Gradient.Stops, back.Details.Gradient.Stops);
            Assert.Equal((baal.Details.ColourFamily, baal.Details.ColourGroup, baal.Details.Tone),
                (back.Details.ColourFamily, back.Details.ColourGroup, back.Details.Tone));

            // A second write of what was loaded is byte-identical: nothing was dropped on the way in.
            string again = NewTempDir();
            try
            {
                await BrandArchiveWriter.WriteAsync(loaded, again, TestContext.Current.CancellationToken);
                Assert.Equal(
                    await File.ReadAllTextAsync(filePath, TestContext.Current.CancellationToken),
                    await File.ReadAllTextAsync(Path.Combine(again, "brands", "citadel-colour.yaml"), TestContext.Current.CancellationToken));
            }
            finally
            {
                Directory.Delete(again, recursive: true);
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// STRICT LOADING. A key the model has no property for used to be dropped on load and so
    /// erased by the next write (IgnoreUnmatchedProperties); now the load refuses, naming the file
    /// and the key, wherever the key sits -- on a record, in its details, or on the envelope.
    /// </summary>
    [Theory]
    [InlineData("- name: Abaddon Black\n", "  shade: dark\n", "shade")]
    [InlineData("    set: Base\n", "    sheen: low\n", "sheen")]
    [InlineData("brandSlug: citadel-colour\n", "motto: none\n", "motto")]
    public async Task Load_AnUnknownKey_Throws_NamingTheFileAndTheKey(string anchor, string extra, string key)
    {
        string dir = NewTempDir();
        try
        {
            await BrandArchiveWriter.WriteAsync(
                new BrandArchive { Brand = "Citadel", BrandSlug = "citadel-colour", Paints = [R("Abaddon Black")] },
                dir, TestContext.Current.CancellationToken);
            string filePath = Path.Combine(dir, "brands", "citadel-colour.yaml");
            string yaml = (await File.ReadAllTextAsync(filePath, TestContext.Current.CancellationToken)).Replace("\r\n", "\n");
            Assert.Contains(anchor, yaml);
            await File.WriteAllTextAsync(filePath, yaml.Replace(anchor, anchor + extra), TestContext.Current.CancellationToken);

            InvalidDataException ex = await Assert.ThrowsAsync<InvalidDataException>(
                () => BrandArchiveWriter.LoadArchiveAsync(filePath, TestContext.Current.CancellationToken));
            Assert.Contains("citadel-colour.yaml", ex.Message);
            Assert.Contains($"'{key}'", ex.Message);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task WriteThenLoad_RoundTripsListFields()
    {
        // The archive is read back on the NEXT run by the same serializer that wrote it. A list
        // property typed as IReadOnlyList<string> serializes fine and then makes LoadAsync throw
        // ("no node deserializer was able to deserialize the node into type IReadOnlyList<String>"),
        // i.e. the tool writes a file it can never read again. That bug was latent while no archive
        // carried a list; it fires the first run after one does.
        PaintRecord source = R("Hexwraith Flame", set: "Contrast", code: "99189960060", ean: null) with
        {
            AdditionalEans = ["5011921175291", "5011921175383"],
            Supersedes = ["citadel-colour/hexwraith-flame-technical"],
            SupersededBy = null,
            PriceGbp = 3.30m,
            PriceCad = 7.25m,
        };
        var archive = new BrandArchive
        {
            Brand = "Citadel",
            BrandSlug = "citadel-colour",
            Paints = [source, R("Old Pot", set: "Technical", code: null) with { SupersededBy = "citadel-colour/hexwraith-flame-contrast" }],
        };
        string dir = NewTempDir();
        try
        {
            await BrandArchiveWriter.WriteAsync(archive, dir, TestContext.Current.CancellationToken);
            IReadOnlyList<PaintRecord> loaded =
                await BrandArchiveWriter.LoadAsync(Path.Combine(dir, "brands", "citadel-colour.yaml"), TestContext.Current.CancellationToken);

            PaintRecord back = loaded.Single(p => p.Name == "Hexwraith Flame");
            Assert.Equal(["5011921175291", "5011921175383"], back.AdditionalEans);
            Assert.Equal(["citadel-colour/hexwraith-flame-technical"], back.Supersedes);
            Assert.Equal(3.30m, back.PriceGbp);
            Assert.Equal(7.25m, back.PriceCad);
            Assert.Null(back.PriceUsd);
            Assert.Equal("citadel-colour/hexwraith-flame-contrast", loaded.Single(p => p.Name == "Old Pot").SupersededBy);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task WriteThenLoad_RoundTripsWeightG()
    {
        // Round-trip, not just write. `AdditionalEans` (see the docstring on PaintRecord) is the
        // standing reminder that this archive has shipped a shape it could not read back: the file
        // serialized fine and then blew up on the next LoadAsync, invisibly until a record actually
        // gained the key. `weightG` gains its first two records the next time the paint tool runs,
        // so it is proved here before that happens rather than after.
        //
        // Three claims at once: the value survives; a weight-sold record writes NO `volumeMl` and
        // NO `container` key at all (the shared serializer omits nulls, so absence is how the
        // archive says "not measured that way"); and an absent `weightG` still reads back null
        // rather than 0, which is what keeps the other 8,545 records byte-identical.
        PaintRecord tub = R("Foam Primer and Coat - Black 250gr", set: "Primer", code: "5723",
            hex: "", ean: "8435646530833") with
        {
            Details = new PaintDetails
            {
                Set = "Primer", R = 0, G = 0, B = 0, Hex = "",
                VolumeMl = null, WeightG = 250, Container = null, Type = "Standard", Finish = "Matte",
            },
        };
        var archive = new BrandArchive
        {
            Brand = "Green Stuff World",
            BrandSlug = "green-stuff-world",
            Paints = [tub, R("Matt Black Primer 60ml", set: "Primer", code: "1742", ean: "8436574501018")],
        };
        string dir = NewTempDir();
        try
        {
            await BrandArchiveWriter.WriteAsync(archive, dir, TestContext.Current.CancellationToken);
            string filePath = Path.Combine(dir, "brands", "green-stuff-world.yaml");
            string yaml = await File.ReadAllTextAsync(filePath, TestContext.Current.CancellationToken);

            Assert.Contains("weightG: 250", yaml);

            IReadOnlyList<PaintRecord> loaded = await BrandArchiveWriter.LoadAsync(filePath, TestContext.Current.CancellationToken);

            PaintRecord back = loaded.Single(p => p.Name.StartsWith("Foam Primer"));
            Assert.Equal(250, back.Details.WeightG);
            Assert.Null(back.Details.VolumeMl);
            Assert.Null(back.Details.Container);

            PaintRecord bottle = loaded.Single(p => p.Name == "Matt Black Primer 60ml");
            Assert.Null(bottle.Details.WeightG);
            Assert.Equal(12, bottle.Details.VolumeMl);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Load_MissingFile_ReturnsEmpty()
    {
        string dir = NewTempDir();
        try
        {
            string filePath = Path.Combine(dir, "brands", "does-not-exist.yaml");
            IReadOnlyList<PaintRecord> loaded = await BrandArchiveWriter.LoadAsync(filePath, TestContext.Current.CancellationToken);
            Assert.Empty(loaded);
        }
        finally
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Write_SortsByIdentityKey()
    {
        // Inserted out of identity order: "Zandri Dust" sorts before "Abaddon Black" only by name,
        // but identity key is set|name|code|hex, so pick names that are clearly out of order.
        var archive = new BrandArchive
        {
            Brand = "Citadel",
            BrandSlug = "citadel-colour",
            Paints =
            [
                R("Zandri Dust", set: "Base", code: "0602", hex: "#7d6b4f", ean: "5011921027332"),
                R("Abaddon Black", set: "Base", code: "0605", hex: "#000000", ean: "5011921027330"),
            ],
        };
        string dir = NewTempDir();
        try
        {
            await BrandArchiveWriter.WriteAsync(archive, dir, TestContext.Current.CancellationToken);
            string filePath = Path.Combine(dir, "brands", "citadel-colour.yaml");

            IReadOnlyList<PaintRecord> loaded = await BrandArchiveWriter.LoadAsync(filePath, TestContext.Current.CancellationToken);

            Assert.Equal(2, loaded.Count);
            Assert.Equal("Abaddon Black", loaded[0].Name);
            Assert.Equal("Zandri Dust", loaded[1].Name);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>
    /// The file order ignores the release key (adopting a record into a roster release does not
    /// move it in the file), and two records that agree on everything else are ordered by it.
    /// </summary>
    [Fact]
    public async Task Write_OrdersByTheCompositeKey_ThenTheReleaseKey()
    {
        var archive = new BrandArchive
        {
            Brand = "Citadel Colour",
            BrandSlug = "citadel-colour",
            Paints =
            [
                R("Nuln Oil", set: "Shade", code: null, hex: "", ean: null) with { ReleaseKey = "gw:24-12/shade/24ml", Id = "citadel-colour/nuln-oil" },
                R("Zandri Dust", set: "Base", code: "0602", ean: "5011921027332") with { ReleaseKey = "gw:00-00/base/12ml" },
                R("Nuln Oil", set: "Shade", code: null, hex: "", ean: null) with { ReleaseKey = "gw:24-12/shade/18ml", Id = "citadel-colour/nuln-oil-18ml" },
                R("Abaddon Black", set: "Base", code: "0605", ean: "5011921027330") with { ReleaseKey = "gw:99-99/base/12ml" },
            ],
        };
        string dir = NewTempDir();
        try
        {
            await BrandArchiveWriter.WriteAsync(archive, dir, TestContext.Current.CancellationToken);
            IReadOnlyList<PaintRecord> loaded = await BrandArchiveWriter.LoadAsync(Path.Combine(dir, "brands", "citadel-colour.yaml"), TestContext.Current.CancellationToken);

            Assert.Equal(["gw:99-99/base/12ml", "gw:00-00/base/12ml", "gw:24-12/shade/18ml", "gw:24-12/shade/24ml"], loaded.Select(p => p.ReleaseKey));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
