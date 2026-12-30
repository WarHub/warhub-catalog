using WarHub.Catalog.Core;
using static WarHub.Catalog.Paints.Tests.Small;

namespace WarHub.Catalog.Paints.Tests;

public class EquivalencesTests
{
    private const string Grey = "#808080", AlmostGrey = "#828282", DarkerGrey = "#737373", Black = "#000000";

    [Fact]
    public void The_nearest_paint_of_each_other_brand_is_named_and_the_nearest_brand_first()
    {
        // The brown one is as light as the grey one, and yet farther from it.
        var found = Run(Of("a", ("Grey", Grey)), Of("b", ("Dark", DarkerGrey), ("Brown", "#8A7E76"), ("Almost", AlmostGrey), ("Black", Black)), Of("c", ("Same", Grey)), Of("d", ("Black", Black)));
        Assert.Equal(["c/Same 0 Close", "b/Almost 0.75 Close"], found["a/Grey"]);
        Assert.Equal(["a/Grey 5.13 Substitute", "c/Same 5.13 Substitute"], found["b/Dark"]);
        Assert.Equal(["b/Black 0 Close"], found["d/Black"]);
    }

    [Fact]
    public void What_is_written_as_5_may_be_a_little_more_and_is_not_close() =>
        Assert.Equal(["b/Green 5 Substitute"], Run(Of("a", ("Grey", Grey)), Of("b", ("Green", "#757E7D")))["a/Grey"]);

    [Fact]
    public void A_colour_far_away_is_no_substitute_and_a_paint_without_one_has_no_entry()
    {
        var found = Run(Of("a", ("Grey", Grey), ("Black", Black)), Of("b", ("Darker", "#6A6A6A"), ("Bright", "#A0A0A0"), ("White", "#FFFFFF")));
        Assert.Equal(["b/Darker 8.75 Substitute"], found["a/Grey"]);
        Assert.False(found.ContainsKey("a/Black"));
        Assert.False(found.ContainsKey("b/Bright"));
    }

    [Fact]
    public void Among_dark_colours_a_large_difference_in_lightness_is_a_small_one()
    {
        // 13.2 in lightness, and the nearer one comes after a farther one.
        var found = Run(Of("a", ("Black", Black)), Of("b", ("Ash", "#262626"), ("Soot", "#222222")));
        Assert.Equal(["b/Soot 8.03 Substitute"], found["a/Black"]);
    }

    [Fact]
    public void Of_two_that_are_equally_near_the_brand_order_and_then_the_name_decides()
    {
        var found = Run(Of("z", ("Grey", Grey)), Of("b", ("Two", AlmostGrey), ("One", AlmostGrey)), Of("a", ("Grey", AlmostGrey)));
        Assert.Equal(["b/One 0.75 Close", "a/Grey 0.75 Close"], found["z/Grey"]);
    }

    [Fact]
    public void A_difference_below_a_billionth_is_none_because_each_system_has_its_own_last_digits()
    {
        // 6.98699354995 and 6.98699354990 away from the source.
        const string Brown = "#804020", Farther = "#884504", Nearer = "#8B290F";
        foreach (var (one, two) in ((string, string)[])[(Nearer, Farther), (Farther, Nearer)])
            Assert.Equal(["b/One 6.99 Substitute"], Run(Of("a", ("Brown", Brown)), Of("b", ("Two", two), ("One", one)))["a/Brown"]);
        Assert.Equal(["b/Paint 6.99 Substitute", "c/Paint 6.99 Substitute"], Run(Of("a", ("Brown", Brown)), Of("b", ("Paint", Farther)), Of("c", ("Paint", Nearer)))["a/Brown"]);
    }

    [Fact]
    public void Only_the_five_nearest_brands_are_named()
    {
        var found = Run([Of("a", ("Grey", Grey)), Of("far", ("Grey", DarkerGrey)), .. "bcdef".Select(name => Of(name.ToString(), ("Grey", AlmostGrey)))]);
        Assert.Equal(["b/Grey 0.75 Close", "c/Grey 0.75 Close", "d/Grey 0.75 Close", "e/Grey 0.75 Close", "f/Grey 0.75 Close"], found["a/Grey"]);
    }

    [Fact]
    public void A_metal_a_wash_and_a_paint_that_covers_never_stand_in_for_each_other()
    {
        static BrandFile Kinds(string slug, params string[] glazes) => With(Of(slug, ("Cover", Grey), ("Brown Glaze", Grey), ("Clear Red", Grey), ("Metal", Grey)), paint => paint with
        {
            Details = paint.Details with { Type = glazes.Contains(paint.Name, StringComparer.Ordinal) ? "Glaze" : "Standard", Effects = paint.Name == "Metal" ? [Effect.Metallic] : [] },
        });
        var found = Run(Kinds("a", "Brown Glaze"), Kinds("b", "Brown Glaze", "Metal"));
        Assert.Equal(["b/Cover 0 Close"], found["a/Cover"]);
        Assert.Equal(["b/Brown Glaze 0 Close"], found["a/Clear Red"]);
        Assert.Equal(["b/Metal 0 Close"], found["a/Metal"]);
    }

    [Fact]
    public void A_neon_a_mirror_and_a_pearl_stand_in_for_their_like_and_what_shifts_glitters_or_glows_for_nothing()
    {
        static BrandFile Looks(string slug) => With(Of(slug, ("Neon", Grey), ("Mirror", Grey), ("Pearl", Grey), ("Shift", Grey), ("Flakes", Grey), ("Glow", Grey)), paint => paint with
        {
            Details = paint.Details with
            {
                Effects = paint.Name switch
                {
                    "Neon" => [Effect.Metallic, Effect.Fluorescent],
                    "Mirror" => [Effect.Metallic, Effect.Chrome],
                    "Pearl" => [Effect.Pearl],
                    "Shift" => [Effect.ColourShift],
                    "Flakes" => [Effect.Metallic, Effect.Glitter],
                    _ => [Effect.Fluorescent, Effect.Glow],
                },
            },
        });
        var found = Run(Looks("a"), Looks("b"));
        Assert.Equal(["a/Mirror", "a/Neon", "a/Pearl", "b/Mirror", "b/Neon", "b/Pearl"], found.Keys.Order(StringComparer.Ordinal), StringComparer.Ordinal);
        foreach (var name in (string[])["Neon", "Mirror", "Pearl"]) Assert.Equal([$"b/{name} 0 Close"], found[$"a/{name}"]);
    }

    [Fact]
    public void A_paint_for_artists_stands_in_only_for_another_and_a_dye_for_nothing()
    {
        static BrandFile For(string slug, MadeFor? use, string type = "Standard") => With(Of(slug, ("Grey", Grey)), paint => paint with { MadeFor = use, Details = paint.Details with { Type = type } });
        var both = With(Of("both", ("Grey", AlmostGrey), ("Oil", Grey)), paint => paint with { MadeFor = paint.Name == "Oil" ? MadeFor.Art : null });
        var found = Run(For("a", null), For("b", MadeFor.Art), both, For("c", MadeFor.Craft), For("dye", null, "Dye"));
        Assert.Equal(["both/Grey 0.75 Close"], found["a/Grey"]);
        Assert.Equal(["a/Grey 0 Close", "both/Oil 0 Close"], found["b/Grey"]);
        Assert.Equal(["a/Grey 0 Close", "both/Grey 0.75 Close"], found["c/Grey"]);
        Assert.False(found.ContainsKey("dye/Grey"));
    }

    [Fact]
    public void A_paint_under_a_new_label_is_no_substitute_for_itself()
    {
        var found = Run(With(Of("a", ("Grey", Grey), ("Other", Grey)), paint => paint with { Lineage = paint.Name == "Grey" ? "n1" : null }), With(Of("b", ("Grey", Grey)), paint => paint with { Lineage = "n1" }));
        Assert.Equal(["a/Other"], found.Keys.Where(key => key.StartsWith("a/", StringComparison.Ordinal)).ToList());
        Assert.Equal(["a/Other 0 Close"], found["b/Grey"]);
    }

    [Fact]
    public void A_medium_is_left_out_whatever_colour_it_shows()
    {
        var found = Run(Of("a", ("Grey", Grey)), With(Of("b", ("Medium", Grey)), paint => paint with { Colourless = true }));
        Assert.Empty(found);
    }

    [Fact]
    public void An_estimated_colour_is_too_rough_to_compare()
    {
        var found = Run(Of("a", ("Grey", Grey)), With(Of("b", ("Primer", Grey)), paint => paint with { Details = paint.Details with { HexBasis = HexBasis.Estimate } }));
        Assert.Empty(found);
    }

    private static BrandFile Of(string slug, params (string Name, string Hex)[] paints) =>
        new() { Brand = slug, BrandSlug = slug, Source = "", License = "", Paints = [.. paints.Select(paint => Was($"{slug}/{paint.Name}", paint.Name, hex: paint.Hex))] };

    private static BrandFile With(BrandFile brand, Func<Paint, Paint> change) => brand with { Paints = [.. brand.Paints.Select(change)] };

    /// <summary>By paint, its substitutes in their order.</summary>
    private static Dictionary<string, IReadOnlyList<string>> Run(params BrandFile[] brands)
    {
        var makers = brands.ToDictionary(brand => brand.BrandSlug, brand => Makers()["acme"], StringComparer.Ordinal);
        return Equivalences.Run(brands, makers).GroupBy(pair => pair.Paint, StringComparer.Ordinal)
            .ToDictionary(paint => paint.Key, IReadOnlyList<string> (paint) => [.. paint.Select(pair => FormattableString.Invariant($"{pair.Other} {pair.DeltaE} {pair.Tier}"))], StringComparer.Ordinal);
    }
}
