using WarHub.Catalog.Core;
using static WarHub.Catalog.Products.Tests.Small;

namespace WarHub.Catalog.Products.Tests;

public class ListingsTests
{
    /// <summary>Its check digit is wrong.</summary>
    private static readonly string NoBarcode = Ean(1)[..12] + (Ean(1)[12] == '0' ? '1' : '0');

    [Theory]
    [InlineData("King&#39;s  Men &amp; Co", "King's Men & Co")]
    [InlineData("Infantry ( box of 36 )", "Infantry (box of 36)")]
    [InlineData("Red\u0096Blue &#150; Green", "Red–Blue – Green")] // the dash that Windows has there
    [InlineData("Kni\u200B\u0081ght\uFFFC", "Knight")]
    [InlineData("Knight - IW-001", "Knight")] // the shop adds the code, its own name and the maker's
    [InlineData("Iron Works: Knight by Shop", "Knight")]
    [InlineData("by Shop", "by Shop")]
    [InlineData("Knight - IW-001 - by Shopkeeper BY SHOP", "Knight - IW-001 - by Shopkeeper BY SHOP")] // only at its place, and as the shop writes it
    [InlineData("[SOLD OUT] Knight", "Knight")]
    [InlineData("Pre-Order: Knight - Mar 2026 Pre-Order", "Knight")]
    [InlineData("Knight (Sold Out) [Limited Availability]", "Knight")]
    [InlineData("Knight [Special Issue – Sold Out for 2026]", "Knight [Special Issue]")]
    [InlineData("Knight - Discontinuted [Pre-Orders ended on Friday] - Pre-Order (Wave 2) (New Version Available) *Early Access* First Restock", "Knight")]
    [InlineData("Knight - On Sale - Clearance - Freeze Warning - Out of Stock - Not Available - Store Only - UK Only", "Knight")]
    [InlineData("Out of Stockholm", "Out of Stockholm")]
    [InlineData("Dragon Sale", "Dragon Sale")] // no "on sale"
    [InlineData("Sold Out", "Sold Out")]
    [InlineData("Knight (Englisch)", "Knight (English)")]
    [InlineData("Knight (Ding & Dent)", "Knight")]
    public void A_name_keeps_what_belongs_to_the_product(string listed, string name)
    {
        var small = new Small { Rows = [Row("shop:1", listed, "IW-001")] };
        small.Sources["shop"] = small.Sources["shop"] with { TitleAdds = ["^Iron Works: ", "by Shop"] };
        Assert.Equal(name, small.Product.Name);
    }

    [Fact]
    public void A_barcode_that_no_till_reads_is_none() => Assert.Null(new Small { Rows = [Row("shop:1", "Knight", "IW-001", NoBarcode)] }.Product.Ean);

    [Fact]
    public void The_price_and_stock_of_a_damaged_copy_are_not_the_products()
    {
        var product = new Small { Rows = [Row("shop:1", "Knight (Ding and Dent)", "IW-001") with { PriceGbp = 5, Availability = "in_stock" }] }.Product;
        Assert.Null(product.PriceGbp);
        Assert.Null(product.Availability);
    }

    [Theory]
    [InlineData("shop:1", "out_of_stock", null)]
    [InlineData("shop:1", "in_stock", 0)] // a file to print, for free
    [InlineData("maker:1", "out_of_stock", 0)]
    public void A_shop_that_has_none_and_asks_nothing_states_no_price(string key, string availability, int? price)
    {
        var product = new Small { Rows = [Row(key, "Knight", "IW-001") with { PriceGbp = 0, PriceUsd = 0, PriceEur = 0, PriceCad = 0, Availability = availability }] }.Product;
        Assert.Equal([price, price, price, price], [(int?)product.PriceGbp, (int?)product.PriceUsd, (int?)product.PriceEur, (int?)product.PriceCad]);
    }

    [Fact]
    public void A_promotions_copy_is_the_product_of_its_original_and_says_nothing_else()
    {
        var small = new Small
        {
            Rows =
            [
                Row("shop:a-sca_clone_freegift", "» Knigth", "IW-009", Ean(2)) with { PriceGbp = 0, Url = "https://shop/copy", ImageUrl = "copy.jpg", Availability = "in_stock" },
                Row("shop:a", "Knight", "IW-001", Ean(1)), Row("shop:b", "Page"), Row("shop:b-sca_clone_freegift", "» Paige"),
                Row("shop:alone-sca_clone_freegift", "»  Squire (100% off)") with { PriceGbp = 0 },
            ],
        };
        Assert.Equal(["iron/IW-001: shop:a shop:a-sca_clone_freegift", "iron/page: shop:b shop:b-sca_clone_freegift", "iron/squire: shop:alone-sca_clone_freegift"], small.Groups);
        var knight = small["iron/IW-001"];
        Assert.Equal(("Knight", "IW-001", Ean(1), null, null, null, null), (knight.Name, knight.ProductCode, knight.Ean, knight.PriceGbp, knight.Url, knight.ImageUrl, knight.Availability));
        Assert.Empty(knight.AdditionalEans);
        Assert.Empty(small.Remarks); // the number of the copy is no second code
        Assert.Equal(("Squire", null), (small["iron/squire"].Name, small["iron/squire"].PriceGbp));
    }

    [Theory]
    [InlineData("{vendor: IRONWORKS}", "K-1", "iron")]
    [InlineData("{vendor: House Brand}", "K-1", "iron")] // the shop's own name for it
    [InlineData("{vendor: Nobody}", "K-1", "oak")] // stays what it was on the day of the reading
    [InlineData("{vendor: Iron Works}", "K-1", "oak")] // and what it means by ours
    [InlineData("{vendor: Nobody}", " iw-7 ", "iron")]
    [InlineData("{vendor: Nobody}", "IW-7X", "oak")]
    [InlineData("{vendor: Oak}", "IW-7", "iron")]
    public void The_maker_is_looked_up_with_the_tables_of_today(string hints, string sku, string maker)
    {
        var small = new Small { Rows = [Row("shop:1", "Knight", sku, maker: "oak", hints: hints)] };
        small.Sources["shop"] = small.Sources["shop"] with
        {
            MakerByVendor = new Dictionary<string, string>(StringComparer.Ordinal) { ["House Brand"] = "iron", ["Iron Works"] = "oak" }, MakerBySku = new Dictionary<string, string>(StringComparer.Ordinal) { [@"IW-\d+"] = "iron" },
        };
        Assert.Equal(maker, small.Product.Manufacturer);
    }

    [Fact]
    public void A_paint_shops_sets_are_products_when_they_have_a_code_or_a_barcode()
    {
        var small = new Small
        {
            Rows =
            [
                Row("paints:1", "12 - Red &amp; Blue Set", "IW-001"), Row("paints:2", "Green Set", ean: Ean(2)), Row("paints:3", "Black Set", "3", NoBarcode), Row("paints:4", "White Set", "4"), Row("paints:5", "Red", "IW-005"),
                Row("maker:1", "Knight", "IW-009"),
            ],
            Matches = "reassignCodes: {'paints:4': IW-004}",
        };
        small.Sources["paints"] = small.Sources["paints"] with { CrossoverToProducts = Yaml.Parse<CrossoverRule>("{reason: sets, category: paint-set, anyOf: [{nameMatches: Set, role: colour}]}", "rule"), TitleAdds = ["^[0-9]+ - "] };
        Assert.Equal(["iron/IW-001: paints:1", "iron/IW-004: paints:4", "iron/IW-009: maker:1", "iron/green-set: paints:2"], small.Groups);
        Assert.Equal(("Red & Blue Set", "paint-set", Role.Colour, Basis.Stated), (small["iron/IW-001"].Name, small["iron/IW-001"].Category, small["iron/IW-001"].Role, small["iron/IW-001"].RoleBasis));
        Assert.Equal(["{'type':'paint-set-without-identity','source':'paints','key':'paints:3','sku':'3','name':'Black Set'}"], small.Remarks);
    }

    [Fact]
    public void A_paint_shop_that_numbers_only_some_sets_may_name_the_others()
    {
        var small = new Small { Rows = [Row("paints:1", "Red Set", "IW-001"), Row("paints:2", "Black Set"), Row("maker:1", "Knight", "IW-009")] };
        small.Sources["paints"] = small.Sources["paints"] with { CrossoverToProducts = Yaml.Parse<CrossoverRule>("{reason: sets, category: paint-set, withoutCode: true, anyOf: [{nameMatches: Set}]}", "rule") };
        Assert.Equal(["iron/IW-001: paints:1", "iron/IW-009: maker:1", "iron/black-set: paints:2"], small.Groups);
        Assert.Empty(small.Remarks);
    }

    [Fact]
    public void A_paint_shop_that_numbers_no_box_has_them_by_name()
    {
        var small = new Small { Rows = [Row("paints:1", "Red Set (with brush)"), Row("paints:2", "IW-002 - Blue Set"), Row("paints:3", "Red"), Row("maker:1", "Knight", "IW-009")] };
        small.Sources["paints"] = small.Sources["paints"] with
        {
            CodeFromTitle = "^(IW-[0-9]{3}) - ", TitleAdds = ["^IW-[0-9]{3} - ", @"\s+\(with brush\)"],
            CrossoverToProducts = Yaml.Parse<CrossoverRule>("{reason: sets, category: paint-set, withoutCode: true, anyOf: [{nameMatches: Set}]}", "rule"),
        };
        Assert.Equal(["iron/IW-002: paints:2", "iron/IW-009: maker:1", "iron/red-set: paints:1"], small.Groups);
        Assert.Equal(("Blue Set", "Red Set"), (small["iron/IW-002"].Name, small["iron/red-set"].Name));
        Assert.Empty(small.Remarks);
    }

    [Fact]
    public void Evidence_that_nothing_describes_and_no_evidence_at_all_are_errors()
    {
        Assert.Contains("there is no data/catalog/sources/nowhere.yaml", Assert.Throws<DataException>(() => new Small { Rows = [Row("nowhere:1", "Knight")] }.Products).Message, StringComparison.Ordinal);
        var small = new Small { Rows = [Row("paints:1", "Red Set", "IW-001")] }; // a box of a paint shop does not make the catalog
        small.Sources["paints"] = small.Sources["paints"] with { CrossoverToProducts = Yaml.Parse<CrossoverRule>("{reason: sets, category: paint-set, anyOf: [{nameMatches: Set}]}", "rule") };
        Assert.Contains("no source of products has a row", Assert.Throws<DataException>(() => small.Products).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("KNIGHT OF THE HILL", "Knight of the Hill")] // as most write it, and "Of" only where a phrase begins
    [InlineData("OF KNIGHTS: THE HILL", "Of Knights: The Hill")]
    [InlineData("NATO KNIGHTS", "NATO Knights")] // most write the abbreviation in capitals
    [InlineData("KNIGHTS ORKS KHAN", "Knights Orks Khan")] // too few do, or not more than those who do not
    [InlineData("KNIGHTS UNDER IRON", "Knights under Iron")] // "Gore-gruntas" makes no sentence of a title
    [InlineData("IRONCLAD MCKNIGHT", "Ironclad McKnight")] // the maker's own way first, and another's where it has none
    [InlineData("WYVERN KNIGHTS", "Wyvern Knights")] // a name in capitals teaches nothing
    [InlineData("KNIGHTS WITH BANNERS HB", "Knights With Banners HB")] // a sentence does not count for "with"
    [InlineData("KNIGHTS DURING IRON", "Knights During Iron")] // nor one with a name in it
    [InlineData("KNIGHTS OR IRON", "Knights or Iron")]
    [InlineData("LCVP KNIGHTS", "LCVP Knights")] // one is enough where nobody writes it otherwise
    [InlineData("MACGOR LEFAY KNIGHTS", "Macgor LeFay Knights")] // the most frequent, or the first by the alphabet
    [InlineData("LA GUERRE DE KNIGHT (FRANCAIS)", "La Guerre de Knight (Français)")]
    [InlineData("L'HILL D’ORO 12X17ML", "L'Hill d’Oro 12X17ml")]
    [InlineData("KNIGHTS D'MCKNIGHT", "Knights d'McKnight")]
    [InlineData("KING’S QUEEN’S KNIGHTS", "King's Queen's Knights")]
    [InlineData("KNIGHTS SDKFZ251 ZB", "Knights SDKFZ251 ZB")]
    [InlineData("KV-1 LE", "KV-1 LE")] // too short to be a name in capitals
    [InlineData("HILL A-KNIGHT ON A-HILL-A-KNIGHT", "Hill A-Knight on A-Hill-a-Knight")]
    [InlineData("KNIGHTS (OF IRON) / OF IRON! OF IRON? OF IRON. OF IRON “OF IRON” – OF IRON — OF IRON - OF IRON \"OF IRON\"",
        "Knights (Of Iron) / Of Iron! Of Iron? Of Iron. Of Iron “Of Iron” – Of Iron — Of Iron - Of Iron \"Of Iron\"")]
    [InlineData("Banner Times - KNIGHTS HILL!", "Banner Times - Knights Hill!")] // only the phrase in capitals
    [InlineData("US LCVP Knight", "US LCVP Knight")]
    [InlineData("OLD SAS Knight", "OLD SAS Knight")]
    [InlineData("Old KNIGHTS 17ml BANNER", "Old Knights 17ml Banner")]
    [InlineData("BANNER of KNIGHTS", "BANNER of KNIGHTS")] // each alone may be an abbreviation
    [InlineData("KNIGHTS OF IRON IT", "Knights of Iron IT")] // Italian, whatever others write "it" like
    [InlineData("KNIGHTS OF IRON (DEU", "Knights of Iron (DEU)")] // the sheet cut the name
    [InlineData("KNIGHTS OF IRON (DEUTSCH_", "Knights of Iron (Deutsch)")]
    [InlineData("KNIGHTS OF IRON (DEU))", "Knights of Iron (DEU)")]
    [InlineData("KNIGHTS OF IRON (GERMAN_", "Knights of Iron (German_")]
    [InlineData("KNIGHTS (OF IRON (DEU))", "Knights (Of Iron (DEU))")]
    public void Names_in_capitals_are_written_as_others_write_the_words(string printed, string name)
    {
        var small = new Small
        {
            Rows =
            [
                Row("maker:1", printed, "IW-001"), Row("shop:1", "Knights of the Hill"), Row("shop:2", "A Knight on a Hill"), Row("shop:3", "The Nato Knights"), Row("shop:4", "The NATO Banner"),
                Row("shop:5", "New NATO Knight"), Row("shop:6", "Old NATO Iron"), Row("shop:7", "Knight with some banners of iron"), Row("shop:8", "McKnight", maker: "oak"), Row("shop:9", "KNIGHTS OF THE HILL"),
                Row("paints:10", "Ironclad"), Row("shop:11", "IronClad", maker: "oak"), Row("shop:12", "IronClad", maker: "oak"), Row("shop:13", "WYVERN"), Row("shop:14", "It"),
                Row("shop:15", "The ORKS of KHAN"), Row("shop:16", "New ORKS of KHAN"), Row("shop:17", "The Banner of KHAN"), Row("shop:18", "The Orks of Khan"), Row("shop:19", "Old Banner of Khan"), Row("shop:20", "New Iron of Khan"),
                Row("shop:21", "Gore-gruntas under Banners Hills"), Row("shop:22", "Old King’s Hill"), Row("shop:23", "WYVERN BANNERS of iron"), Row("shop:24", "Knight Banners during"), Row("shop:25", "Axe or Bow"),
                Row("shop:26", "The LCVP Banner"), Row("shop:27", "The Macgor"), Row("shop:28", "Old Macgor"), Row("shop:29", "Old MacGor"), Row("shop:30", "The Lefay"), Row("shop:31", "The LeFay"),
            ],
        };
        small.Sources["maker"] = small.Sources["maker"] with { NamesInCapitals = true };
        Assert.Equal((name, "WYVERN"), (small["iron/IW-001"].Name, small["iron/wyvern"].Name)); // not every source has its names in capitals
    }
}
