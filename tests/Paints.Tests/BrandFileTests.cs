using WarHub.Catalog.Core;
using static WarHub.Catalog.Paints.Tests.Small;

namespace WarHub.Catalog.Paints.Tests;

public class BrandFileTests
{
    [Fact]
    public void A_file_says_whose_paints_it_has_and_which_of_three_sources_they_come_from()
    {
        var small = new Small { Upstream = ["Red|A1|Base|#FF0000"], New = [Release("n1/12ml", "Red")] };
        var alone = new Small { Additions = "[{name: Red, set: Base, source: mfr-acme, sourceUrl: https://a}]" }.Inputs;
        var withoutList = PaintBuild.Run(alone with { Makers = new Dictionary<string, PaintMaker>(alone.Makers, StringComparer.Ordinal) { ["acme"] = alone.Makers["acme"] with { Arcturus = null } } }, Today, new Review());
        BrandFile[] files = [.. small.Catalog.Brands, .. withoutList.Brands];
        Assert.Equal(["Acme acme MIT", "New new Scraped", "Acme acme Scraped"], files.Select(file => $"{file.Brand} {file.BrandSlug} {file.License}").ToList());
        Assert.Distinct(files.Select(file => file.Source), StringComparer.Ordinal);
    }

    [Fact]
    public void Paints_stand_by_set_and_name_then_by_release_and_last_by_id()
    {
        // Neither the order of the sources nor that of the archive counts, or a file would change where no paint does.
        var small = new Small
        {
            Published =
            [
                Was("acme/b", "Red"), Was("acme/a", "Red"), Was("acme/c", "Red", hex: "#FF0000"), Was("acme/d", "Zinc", "Base"), Was("acme/e", "Blue", "Inks"),
                Was("new/z", "Blue") with { ReleaseKey = "n2/12ml", Lineage = "n2" },
            ],
            New = [Release("n1/12ml", "Zinc"), Release("n3/12ml", "Blue"), Release("n2/12ml", "Blue")],
        };
        Assert.Equal(["acme/a", "acme/b", "acme/c", "acme/d", "acme/e"], small.Catalog.Brands[0].Paints.Select(paint => paint.Id).ToList());
        Assert.Equal(["n2/12ml", "n3/12ml", "n1/12ml"], small.Catalog.Brands[1].Paints.Select(paint => paint.ReleaseKey).ToList());
    }

    [Fact]
    public void The_list_of_brands_says_which_have_codes()
    {
        var small = new Small { Upstream = ["Red||Base|#FF0000"], New = [Release("n1/12ml", "Red")] };
        Assert.Equal([new("Acme", "acme", HasProductCodes: false), new ManifestBrand("New", "new", HasProductCodes: true)], PaintBuild.ManifestOf(small.Catalog.Brands).Brands);
    }
}
