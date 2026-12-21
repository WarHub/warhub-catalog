using WarHub.PaintCatalog.Tool.Enrichment;
using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Tests.Enrichment;

public class SwatchApplierTests
{
    private static readonly IReadOnlyList<Paint> SamplePaints =
    [
        // Two same-name TMM variants, both colour-less (the case the 3-part key exists for).
        new Paint { Name = "Sterling Silver", Set = "True Metallic Metal", ProductCode = "77.101", R = 0, G = 0, B = 0, Hex = "" },
        new Paint { Name = "Sterling Silver", Set = "True Metallic Metal", ProductCode = "77.141", R = 0, G = 0, B = 0, Hex = "" },
        // Already has a colour: must never be touched.
        new Paint { Name = "Dead White", Set = "Game Color", ProductCode = "72.001", R = 255, G = 255, B = 255, Hex = "#FFFFFF" },
    ];

    private static string WriteSwatchDir(string yaml)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"swatches-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "vallejo.yaml"), yaml);
        return dir;
    }

    [Fact]
    public void Apply_FillsEmptyHexPerCodedVariant_AndRecomputesRgb()
    {
        string dir = WriteSwatchDir("""
            vallejo:
              "Sterling Silver|True Metallic Metal|77.101":
                hex: "#8A8D91"
                code: "77.101"
                method: pdf-chart
                confidence: medium
              "Sterling Silver|True Metallic Metal|77.141":
                hex: "#3D3D3E"
                code: "77.141"
                method: pdf-chart
                confidence: medium
              "Dead White|Game Color|72.001":
                hex: "#EEEEEE"
                code: "72.001"
            """);
        try
        {
            var swatches = SwatchApplier.Load(dir);
            IReadOnlyList<Paint> result = SwatchApplier.Apply(SamplePaints, "vallejo", swatches);

            Paint baseVariant = result.Single(p => p.ProductCode == "77.101");
            Assert.Equal("#8A8D91", baseVariant.Hex);
            Assert.Equal((138, 141, 145), (baseVariant.R, baseVariant.G, baseVariant.B));

            Paint darkVariant = result.Single(p => p.ProductCode == "77.141");
            Assert.Equal("#3D3D3E", darkVariant.Hex); // each variant got ITS chart colour

            Paint deadWhite = result.Single(p => p.Name == "Dead White");
            Assert.Equal("#FFFFFF", deadWhite.Hex); // non-empty hex untouched
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void Apply_NoBrandEntries_ReturnsOriginal()
    {
        Assert.Same(
            SamplePaints,
            SwatchApplier.Apply(
                SamplePaints, "vallejo",
                new Dictionary<string, IReadOnlyDictionary<string, SwatchApplier.SwatchEntry>>()));
    }

    [Fact]
    public void Load_MalformedFile_IsSkippedNotFatal()
    {
        string dir = WriteSwatchDir(": not [ yaml");
        try
        {
            Assert.Empty(SwatchApplier.Load(dir));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Theory]
    [InlineData("#8A8D91", true, 138, 141, 145)]
    [InlineData("8A8D91", true, 138, 141, 145)]
    [InlineData("", false, 0, 0, 0)]
    [InlineData("#FFF", false, 0, 0, 0)]
    [InlineData("#GGGGGG", false, 0, 0, 0)]
    public void TryParseHex_Cases(string hex, bool ok, int r, int g, int b)
    {
        Assert.Equal(ok, SwatchApplier.TryParseHex(hex, out int pr, out int pg, out int pb));
        if (ok)
            Assert.Equal((r, g, b), (pr, pg, pb));
    }

    /// <summary>
    /// A record a roster built is keyed by its release (the gw-tiles chart reads the roster, not
    /// the archive's names): a tile's hex fills with its basis, a gradient fills a record that has
    /// none, and a colourless release takes neither. The same paint without a release key is keyed
    /// by name, set and code, and finds no entry.
    /// </summary>
    [Fact]
    public void Apply_ARosterRecord_IsKeyedByItsRelease_AndTakesTheTilesHexBasisAndGradient()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"swatches-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "warhammer-colour.yaml"), WarHub.PaintCatalog.Tool.Tests.Integration.GwRosterFixture.WarhammerSwatches);
        try
        {
            PaintGradient own = new() { Axis = "horizontal", Stops = [new GradientStop { Pos = 0, Hex = "#000000" }, new GradientStop { Pos = 1, Hex = "#FFFFFF" }] };
            IReadOnlyList<Paint> paints =
            [
                new Paint { Name = "Baal Red", Set = "Contrast", ProductCode = "99189960259", ReleaseKey = "gw:29-67/contrast/18ml", R = 0, G = 0, B = 0, Hex = "" },
                new Paint { Name = "Gnarlwood 1", Set = "Tone Pro", ProductCode = "99189961216", ReleaseKey = "gw:20-021/tone-pro/12ml", R = 0, G = 0, B = 0, Hex = "" },
                new Paint { Name = "Baal Red", Set = "Contrast", ProductCode = "99189960259", R = 0, G = 0, B = 0, Hex = "" },
                new Paint { Name = "Blending Medium", Set = "Tone Pro", ReleaseKey = "gw:20-021/tone-pro/12ml", R = 0, G = 0, B = 0, Hex = "", Colourless = true },
                new Paint { Name = "Baal Red", Set = "Contrast", ReleaseKey = "gw:29-67/contrast/18ml", R = 0, G = 0, B = 0, Hex = "", Gradient = own },
            ];

            IReadOnlyList<Paint> result = SwatchApplier.Apply(paints, "warhammer-colour", SwatchApplier.Load(dir));

            Assert.Equal(("", null), (result[0].Hex, result[0].HexBasis));   // a gradient tile has no calibrated hex
            Assert.Equal("vertical", result[0].Gradient!.Axis);
            Assert.Equal([(0.0, "#D23A3A"), (0.5, "#A01C22"), (1.0, "#5A0A10")], result[0].Gradient!.Stops.Select(s => (s.Pos, s.Hex)));
            Assert.Equal(("#5A3A22", 90, 58, 34, "gw-tile"), (result[1].Hex, result[1].R, result[1].G, result[1].B, result[1].HexBasis));
            Assert.Same(paints[2], result[2]);
            Assert.Same(paints[3], result[3]);
            Assert.Same(own, result[4].Gradient);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Theory]
    [InlineData("gw-tile", "gw-tile")]
    [InlineData("svg-fill", "svg-fill")]
    [InlineData("pdf-chart", "chart")]
    [InlineData("image-crop", "chart")]
    [InlineData(null, "chart")]
    public void BasisOf_IsTheEntrysOwnMethod_OrChart(string? method, string basis)
        => Assert.Equal(basis, SwatchApplier.BasisOf(method));

    [Fact]
    public void Apply_AChartFill_RecordsTheChartBasis()
    {
        string dir = WriteSwatchDir("""
            vallejo:
              "Sterling Silver|True Metallic Metal|77.101":
                hex: "#8a8d91"
                method: pdf-chart
            """);
        try
        {
            Paint filled = SwatchApplier.Apply(SamplePaints, "vallejo", SwatchApplier.Load(dir)).Single(p => p.ProductCode == "77.101");
            Assert.Equal(("#8A8D91", "chart"), (filled.Hex, filled.HexBasis));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    /// <summary>A gradient the publisher would refuse fills nothing; a good one is spelled the archive's way.</summary>
    [Theory]
    [InlineData("diagonal", "0:#D23A3A,1:#5A0A10", false)]
    [InlineData("vertical", "0:#D23A3A", false)]
    [InlineData("vertical", "0.6:#D23A3A,0.4:#5A0A10", false)]
    [InlineData("vertical", "0:#D23A3A,1.2:#5A0A10", false)]
    [InlineData("vertical", "0:#D23A3A,1:not-a-hex", false)]
    [InlineData("vertical", "0:d23a3a,0.33333:#a01c22,1:#5A0A10", true)]
    public void ToGradient_TakesOnlyWhatThePublisherAccepts(string axis, string stops, bool accepted)
    {
        var gradient = new SwatchApplier.SwatchGradient
        {
            Axis = axis,
            Stops = [.. stops.Split(',').Select(s => s.Split(':')).Select(s => new SwatchApplier.SwatchStop { Pos = double.Parse(s[0], System.Globalization.CultureInfo.InvariantCulture), Hex = s[1] })],
        };

        PaintGradient? result = SwatchApplier.ToGradient(gradient);

        Assert.Equal(accepted, result is not null);
        if (accepted)
            Assert.Equal([(0.0, "#D23A3A"), (0.333, "#A01C22"), (1.0, "#5A0A10")], result!.Stops.Select(s => (s.Pos, s.Hex)));
    }
}
