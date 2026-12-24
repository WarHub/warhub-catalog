using WarHub.PaintCatalog.Tool.Configuration;

namespace WarHub.PaintCatalog.Tool.Tests.Configuration;

public class BrandRegistryTests
{
    [Theory]
    [InlineData("Vallejo.md")]
    [InlineData("Citadel_Colour.md")]
    [InlineData("Army_Painter.md")]
    [InlineData("AK.md")]
    [InlineData("Scale75.md")]
    [InlineData("Monument.md")]
    [InlineData("KimeraKolors.md")]
    [InlineData("TurboDork.md")]
    [InlineData("Reaper.md")]
    [InlineData("Tamiya.md")]
    [InlineData("Mig.md")]
    public void IsMiniatureBrand_KnownBrand_ReturnsTrue(string fileName)
    {
        Assert.True(BrandRegistry.IsMiniatureBrand(fileName));
    }

    [Theory]
    [InlineData("Pantone.md")]
    [InlineData("RAL.md")]
    [InlineData("Golden.md")]
    [InlineData("Liquitex.md")]
    [InlineData("FolkArt.md")]
    public void IsMiniatureBrand_CraftBrand_ReturnsFalse(string fileName)
    {
        Assert.False(BrandRegistry.IsMiniatureBrand(fileName));
    }

    [Fact]
    public void GetByFileName_Vallejo_ReturnsCorrectInfo()
    {
        BrandInfo? info = BrandRegistry.GetByFileName("Vallejo.md");

        Assert.NotNull(info);
        Assert.Equal("Vallejo", info.DisplayName);
        Assert.Equal("vallejo", info.Slug);
    }

    [Fact]
    public void GetByFileName_CitadelColour_ReturnsCorrectInfo()
    {
        BrandInfo? info = BrandRegistry.GetByFileName("Citadel_Colour.md");

        Assert.NotNull(info);
        Assert.Equal("Citadel Colour", info.DisplayName);
        Assert.Equal("citadel-colour", info.Slug);
    }

    [Fact]
    public void GetByFileName_Mig_ReturnsCorrectInfo()
    {
        BrandInfo? info = BrandRegistry.GetByFileName("Mig.md");

        Assert.NotNull(info);
        Assert.Equal("AMMO by Mig Jimenez", info.DisplayName);
        Assert.Equal("ammo-mig", info.Slug);
    }

    [Fact]
    public void GetByFileName_UnknownBrand_ReturnsNull()
    {
        BrandInfo? info = BrandRegistry.GetByFileName("UnknownBrand.md");

        Assert.Null(info);
    }

    [Fact]
    public void IsExcluded_CraftBrand_ReturnsTrue()
    {
        Assert.True(BrandRegistry.IsExcluded("Pantone.md"));
        Assert.True(BrandRegistry.IsExcluded("RAL.md"));
    }

    [Fact]
    public void IsExcluded_MiniatureBrand_ReturnsFalse()
    {
        Assert.False(BrandRegistry.IsExcluded("Vallejo.md"));
        Assert.False(BrandRegistry.IsExcluded("Mig.md"));
    }

    [Fact]
    public void AllBrands_HasExpectedCount()
    {
        // We expect at least 15 miniature brands
        IReadOnlyList<BrandInfo> brands = BrandRegistry.AllBrands;
        Assert.True(brands.Count >= 15, $"Expected at least 15 brands, got {brands.Count}");
    }

    [Fact]
    public void AllBrands_SlugsAreUnique()
    {
        IReadOnlyList<BrandInfo> brands = BrandRegistry.AllBrands;
        var slugs = brands.Select(b => b.Slug).ToList();
        Assert.Equal(slugs.Count, slugs.Distinct().Count());
    }

    /// <summary>
    /// The two GW brands of spec #252: Citadel Colour is the former label, renamed on 2026-03-06
    /// and succeeded by Warhammer Colour, which has no Arcturus file at all.
    /// </summary>
    [Fact]
    public void TheGwBrands_CitadelIsFormer_AndWarhammerHasNoArcturusFile()
    {
        BrandInfo citadel = BrandRegistry.GetBySlug("citadel-colour")!;
        Assert.Equal(("former", "2026-03-06", "warhammer-colour"), (citadel.Status, citadel.RenamedOn, citadel.SucceededBy));
        Assert.Equal("Citadel_Colour.md", citadel.ArcturusFile);

        BrandInfo warhammer = BrandRegistry.GetBySlug("warhammer-colour")!;
        Assert.Equal("Warhammer Colour", warhammer.DisplayName);
        Assert.Null(warhammer.ArcturusFile);
        Assert.Equal((null, null, null), (warhammer.Status, warhammer.RenamedOn, warhammer.SucceededBy));
        Assert.Same(warhammer, BrandRegistry.GetByDisplayName("warhammer colour"));

        Assert.True(BrandRegistry.IsGw("citadel-colour"));
        Assert.True(BrandRegistry.IsGw("warhammer-colour"));
        Assert.False(BrandRegistry.IsGw("vallejo"));
    }

    [Fact]
    public void ABrandUpstreamDoesNotList_HasNoArcturusFile()
    {
        BrandInfo brand = BrandRegistry.GetByDisplayName("Two Thin Coats")!;
        Assert.Equal(("two-thin-coats", null), (brand.Slug, brand.ArcturusFile));
    }

    /// <summary>Every brand states its lifecycle whole or not at all, and a successor is a registered brand.</summary>
    [Fact]
    public void EveryLifecycle_IsWhole_AndNamesARegisteredSuccessor()
    {
        foreach (BrandInfo brand in BrandRegistry.AllBrands)
        {
            if (brand.Status is null)
            {
                Assert.Equal((null, null), (brand.RenamedOn, brand.SucceededBy));
                continue;
            }
            Assert.Equal("former", brand.Status);
            Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", brand.RenamedOn!);
            Assert.NotNull(BrandRegistry.GetBySlug(brand.SucceededBy!));
            Assert.NotEqual(brand.Slug, brand.SucceededBy);
        }
    }

    [Fact]
    public void AllBrands_AreKeyedBySlug()
    {
        foreach ((string key, BrandInfo brand) in BrandRegistry.GetAll())
            Assert.Equal(key, brand.Slug);
    }
}
