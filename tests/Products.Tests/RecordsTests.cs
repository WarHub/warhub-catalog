using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;
using static WarHub.Catalog.Products.Tests.Small;

namespace WarHub.Catalog.Products.Tests;

public class RecordsTests
{
    [Fact]
    public void A_field_is_the_first_statement_about_it_the_most_believed_first()
    {
        var small = new Small
        {
            Rows =
            [
                Row("shop:1", "Shop's name", "IW-001") with { ImageUrl = "shop.jpg", Url = "https://shop", Availability = "in_stock" },
                Row("maker:1", "Name", "IW-001", seen: "2020-05-01/2020-12-31") with { ImageUrl = "", Url = "", Availability = "", Hints = new() { ["category"] = "miniatures", ["volumeMl"] = 17, ["packaging"] = "box" } },
                Row("store:1", "Name of a page", "IW-001") with { Url = "https://store", Hints = new() { ["volumeMl"] = 18, ["weightG"] = 12 } },
            ],
        };
        var product = small.Product;
        Assert.Equal(("Name", "shop.jpg", "https://shop", "in_stock"), (product.Name, product.ImageUrl, product.Url, product.Availability));
        Assert.Equal(("miniatures", Basis.Stated, "box", 17, 12), (product.Category, product.CategoryBasis, product.Packaging, product.VolumeMl, product.WeightG));
        Assert.Equal("IW-001", product.ProductCode);
        Assert.Equal(["maker:1", "shop:1", "store:1"], product.Evidence);
    }

    [Theory]
    [InlineData("Red (6-Pack)", 6)]
    [InlineData("Bases [pack of 30]", 30)]
    [InlineData("Dice (10 PACK)", 10)]
    [InlineData("Red 6-Pack", null)]
    [InlineData("Expansion (Pack 2)", null)]
    public void A_name_can_tell_how_many_are_sold_together(string name, int? quantity) => Assert.Equal(quantity, new Small { Rows = [Row("shop:1", name, "IW-001")] }.Product.Quantity);

    [Fact]
    public void A_page_that_is_gone_a_copy_and_an_old_import_come_after_the_others()
    {
        var small = new Small
        {
            Rows =
            [
                Row("maker:1", "Gone", "IW-001", hints: "{pageGone: true}") with { Url = "https://gone", Availability = "in_stock" }, Row("maker:2", "Here", "IW-001") with { Url = "https://missed", MissStreak = 3, Availability = "in_stock" },
                Row("shop:0-sca_clone_freegift", "Copy", "IW-001") with { Url = "https://copy", Availability = "in_stock" },
                Row("shop:1", "Shop", "IW-001", hints: "{gameSystem: war}") with { Url = "https://shop", Availability = "out_of_stock" }, Row("person:1", "Import", "IW-001", hints: "{gameSystem: other}"),
                Row("maker:3", "Squire", "IW-002") with { Url = "https://missed", MissStreak = 3 }, Row("person:2", "Squire", "IW-002") with { Url = "https://import" },
            ],
        };
        small.Sources["person"] = small.Sources["person"] with { StaleFields = ["name", "gameSystems", "url"] };
        var knight = small["iron/IW-001"];
        Assert.Equal("Here", knight.Name);
        // A link should open, whoever has it. That of an old import is older still.
        Assert.Equal(("https://shop", "out_of_stock", "https://missed"), (knight.Url, knight.Availability, small["iron/IW-002"].Url));
        Assert.Equal(["war"], knight.GameSystems.ToList());
    }

    [Theory]
    [InlineData("https://maker/list.PDF", "https://shop", 0, "https://shop")]
    [InlineData("https://maker/list.pdf", "https://shop", 3, "https://maker/list.pdf")] // the shop has it no more
    [InlineData("https://maker/list.pdf", null, 0, "https://maker/list.pdf")]
    public void A_page_of_the_product_is_a_better_link_than_a_catalogue(string catalogue, string? page, int misses, string expected) =>
        Assert.Equal(expected, new Small { Rows = [Row("person:1", "Knight", "IW-001") with { Url = catalogue }, Row("shop:1", "Knight", "IW-001") with { Url = page, MissStreak = misses }] }.Product.Url);

    [Fact]
    public void An_old_page_of_the_maker_names_a_product_before_a_shop_does()
    {
        var small = new Small { Rows = [Row("archive:1", "Knight of Iron", "IW-001"), Row("shop:1", "KNIGHT x5", "IW-001")] };
        Assert.Equal("KNIGHT x5", small.Product.Name);
        small = new Small { Rows = small.Rows };
        small.Sources["archive"] = small.Sources["archive"] with { Makes = ["iron"] };
        Assert.Equal("Knight of Iron", small.Product.Name);
    }

    [Fact]
    public void What_a_reader_fills_in_is_no_statement()
    {
        var small = new Small
        {
            Rows = [Row("shop:1", "Knight", "IW-001", hints: "{category: miniatures, gameSystem: war}"), Row("shop:2", "Squire", "IW-002", hints: "{category: paint-set, gameSystem: war}")],
        };
        small.Sources["shop"] = small.Sources["shop"] with { DefaultHints = new Dictionary<string, string>(StringComparer.Ordinal) { ["category"] = "miniatures", ["gameSystem"] = "war" } };
        Assert.Equal((null, Basis.Unknown, "paint-set"), (small["iron/IW-001"].Category, small["iron/IW-001"].CategoryBasis, small["iron/IW-002"].Category));
        Assert.Empty(small["iron/IW-001"].GameSystems);
    }

    [Theory]
    [InlineData("shop:1", "ABC", "store:1", "DEF", "ABC")]
    [InlineData("shop:1", "BUNDLE-BUNDLE", "store:1", "DEF", "BUNDLE-BUNDLE")] // more than the word
    [InlineData("shop:1", "BUNDLE", "store:1", "DEF", "DEF")]
    [InlineData("shop:1", "Bundle", "store:1", "0123abcd-0123-0123-0123-0123456789ab", null)]
    [InlineData("shop:1", "", "pages:1", "12345", null)] // a page's number
    [InlineData("shop:1", "ABC", "maker:1", "IW-001", null)] // the maker's code is enough
    public void A_product_without_a_code_has_the_number_it_is_sold_under(string key, string sku, string otherKey, string otherSku, string? shown)
    {
        var small = new Small { Rows = [Row(key, "Knight", sku, Ean(1)), Row(otherKey, "Knight", otherSku, Ean(1))] };
        small.Sources["pages"] = small.Sources["shop"] with { Id = "pages", SkuIsListingId = true };
        Assert.Equal((otherSku == "IW-001" ? otherSku : null, shown), (small.Product.ProductCode, small.Product.Sku));
    }

    [Theory]
    [InlineData("shop", null, "4006381333931", null)]
    [InlineData("shop", "96385074", "96385074", null)] // the one that is said to be the barcode is believed
    [InlineData("pages", null, null, null)]
    public void A_barcode_for_a_number_is_a_barcode(string source, string? ean, string? barcode, string? sku)
    {
        var small = new Small { Rows = [Row($"{source}:1", "Knight", "4006381333931ES", ean)] };
        small.Sources["pages"] = small.Sources["shop"] with { Id = "pages", SkuIsListingId = true };
        Assert.Equal((barcode, sku), (small.Product.Ean, small.Product.Sku));
    }

    [Theory]
    [InlineData("Not An Item")]
    [InlineData("not available")]
    [InlineData("K-1 (used elsewhere)")]
    [InlineData("1234567_12345")]
    public void A_note_in_the_place_of_a_number_is_none(string sku) => Assert.Null(new Small { Rows = [Row("shop:1", "Knight", sku)] }.Product.Sku);

    [Theory]
    [InlineData("https://img/coming_soon.png")]
    [InlineData("https://img/product-default.png")]
    [InlineData("https://img/vallejo-logo.png")]
    [InlineData("https://img/NoImage.png")]
    [InlineData("https://img/demo_0a1b2c3d-1.png")]
    [InlineData("url(https://img/x);")]
    public void A_picture_that_shows_no_product_is_none(string picture)
    {
        Assert.Equal("casino-image.png", new Small { Rows = [Row("maker:1", "Knight", "IW-001") with { ImageUrl = picture }, Row("shop:1", "Knight", "IW-001") with { ImageUrl = "casino-image.png" }] }.Product.ImageUrl);
    }

    [Theory]
    [InlineData("Crusade: Knights DEU", "Crusade Knights (deutsch)", "Crusade Knights (deutsch)")]
    [InlineData("Crusade: Knights DEU", "Crusade Knight", "Crusade: Knights DEU")]
    [InlineData("Crusade: Knights DEU", "Ritter des Kreuzzugs (deutsch)", "Crusade: Knights DEU")]
    [InlineData("Knights", "Knights (deutsch)", "Knights")] // shorter than the cut
    [InlineData("Crusade: Knights (DEU)", "Crusade: Knights (DEU) 2", "Crusade: Knights (DEU)")]
    [InlineData("Knights -–,;:", "", "Knights")]
    [InlineData("Citroe\u0308n", "", "Citro\u00EBn")]
    public void A_name_is_whole_and_can_be_searched_for(string name, string other, string published)
    {
        var small = new Small { Rows = [Row("maker:1", name, "IW-001"), Row("shop:1", other, "IW-001")] };
        small.Sources["maker"] = small.Sources["maker"] with { NamesCutAt = 21 };
        Assert.Equal(published, small.Product.Name);
    }

    [Theory]
    [InlineData("K/T: Knights X6", "Knights", "Kill Team: Knights (6-Pack)")]
    [InlineData("k/t: Knights (6pk)", "Knights", "Kill Team: Knights (6pk)")]
    [InlineData("K/T: Knights of the", "K/T Knights of the Crusade", "K/T Knights of the Crusade")] // the other shop's name is not ours to change
    public void What_a_shop_abbreviates_is_spelled_out(string name, string other, string published)
    {
        var small = new Small { Rows = [Row("maker:1", name, "IW-001"), Row("shop:1", other, "IW-001")] };
        small.Sources["maker"] = small.Sources["maker"] with { NamesCutAt = 19, NameRewrite = [new(@"\bK/T\b", "Kill Team"), new(" X([0-9]+)$", @" (\1-Pack)")] };
        Assert.Equal(published, small.Product.Name);
    }

    [Theory]
    [InlineData(false, "https://web.archive.org/web/20190102030405/https://maker/1")]
    [InlineData(true, "https://shop/1")]
    public void A_page_from_the_web_archive_is_linked_there(bool isSold, string url)
    {
        var archived = Row("archive:1", "Knight", "IW-001", hints: "{archiveTimestamp: '20190102030405'}") with { Url = "https://maker:80/1" };
        Assert.Equal(url, new Small { Rows = isSold ? [archived, Row("shop:1", "Knight", "IW-001") with { Url = "https://shop/1" }] : [archived] }.Product.Url);
    }

    [Theory]
    [InlineData("shop:3", null)] // what a shop asks is its own affair
    [InlineData("shop:3 maker:5", "5 on 2020-01-01")]
    [InlineData("maker:6:2020-04-01", "6 on 2020-04-01")] // it asked something else before
    [InlineData("maker:gone:5 maker:6", "6 on 2020-01-01")] // of two pages the one that was there last
    [InlineData("old:5", "5 on 2019-01-02")]
    [InlineData("old:5 maker:0", "5 on 2019-01-02")] // a shop without a price for it says 0
    [InlineData("old:5 maker:6", "6 on 2020-01-01")]
    [InlineData("person:7", null)]
    [InlineData("person:7:maker", "7 on 2020-01-01")] // an import from the maker's shop
    [InlineData("person:7:shop", null)]
    [InlineData("person:7:maker maker:gone:5", "7 on 2020-01-01")]
    public void The_price_is_the_makers_and_has_its_day(string rows, string? expected)
    {
        var small = new Small
        {
            Rows =
            [
                .. rows.Split(' ').Select(row => row.Split(':')).Select((row, number) => Row($"{row[0]}:{number}", "Knight", "IW-001", hints: row[0] == "old" ? "{archiveTimestamp: '20190102030405'}" : "{}", seen: row[1] == "gone" ? "2019-01-01/2020-03-01" : "2020-01-01/2020-12-31")
                    with { PriceGbp = decimal.Parse(row[1] == "gone" ? row[2] : row[1], CultureInfo.InvariantCulture), Url = row.ElementAtOrDefault(2) is "maker" or "shop" ? $"https://{row[2]}.test/a" : "https://elsewhere.test/a", PriceSince = row.ElementAtOrDefault(2) is ['2', ..] day ? DateOnly.Parse(day, CultureInfo.InvariantCulture) : null }),
            ],
        };
        small.Sources["old"] = small.Sources["archive"] with { Id = "old", Makes = ["iron"] };
        foreach (var id in (string[])["maker", "shop"]) small.Sources[id] = small.Sources[id] with { BaseUrl = $"https://{id}.test" };
        var product = small.Product;
        Assert.Equal(expected, product.PriceGbp is null && product.PriceDate is null ? null : $"{product.PriceGbp:0} on {product.PriceDate:yyyy-MM-dd}");
    }

    [Theory]
    [InlineData("iron", "oak", null)] // what the maker's shop resells
    [InlineData("oak", "iron", 7)]
    public void Whose_price_it_is_follows_from_the_corrected_maker(string stated, string corrected, int? price)
    {
        foreach (var source in (string[])["maker", "person"])
        {
            var small = new Small { Rows = [Row($"{source}:1", "Barn", maker: stated) with { PriceGbp = 7, Url = "https://maker.test/a" }], Matches = $"reassignManufacturer: {{'{source}:1': {corrected}}}" };
            small.Sources["maker"] = small.Sources["maker"] with { BaseUrl = "https://maker.test" };
            Assert.Equal((corrected, price), (small.Product.Manufacturer, small.Product.PriceGbp));
        }
    }

    [Theory]
    [InlineData("maker{releaseDate: 2020-05-02} shop{listedDate: 2020-04-20}", "released 2020-05-02")]
    [InlineData("maker{releaseDate: 2020-05-02} shop{listedDate: 2020-02-20}", "listed 2020-02-20")] // it was there long before
    [InlineData("shop{releaseDate: 2020-05-02}", "")] // a shop does not know
    [InlineData("shop{listedDate: 2020-02-20} old{archiveTimestamp: '20190102030405'}", "listed 2019-01-02")]
    [InlineData("old{launchDate: 2018-12-29, archiveTimestamp: '20190102030405'}", "released 2018-12-29 last 2019-01-02")]
    [InlineData("old{launchDate: 2019-01-12, archiveTimestamp: '20190102030405'}", "released 2019-01-12")] // the copy shows a pre-order
    [InlineData("old{launchDate: 2018-12-28, archiveTimestamp: '20190102030405'}", "listed 2018-12-28 last 2019-01-02")] // no Saturday, so the day of the page
    [InlineData("old{launchDate: 2019-01-11, archiveTimestamp: '20190102030405'}", "released 2019-01-11")] // unless the page announces it
    [InlineData("old{launchDate: 2015-06-01, archiveTimestamp: '20190102030405'}", "listed 2019-01-02 last 2019-01-02")] // what the software put in
    [InlineData("shop:missed{}", "last 2020-12-31")]
    [InlineData("shop:missed{} store{}", "")] // one still has it
    [InlineData("shop{pageGone: true}", "")] // the shop's list still has it, so nobody knows since when
    [InlineData("person{}", "")] // it was written down that day
    [InlineData("person:copy{}", "listed 2016-05-04 last 2016-05-04")] // the address of a copy says its day
    [InlineData("person:catalogue{}", "listed 2016-05-04")] // which was printed, and sells nothing
    [InlineData("maker{registerOnly: true, listedDate: 2020-02-20}", "listed 2020-02-20")] // a list of what exists sells nothing
    [InlineData("shop{listedDate: 2020-11-20}", "listed 2020-07-01")] // the page was put back; we had seen it before
    [InlineData("maker:archived{withdrawnDate: 2020-03-01} shop:missed{}", "last 2020-12-31 withdrawn 2020-03-01")]
    [InlineData("maker:archived{withdrawnDate: 2018-03-01} old{archiveTimestamp: '20190102030405'}", "listed 2019-01-02 last 2019-01-02")] // the maker had it long after
    [InlineData("maker:archived{withdrawnDate: 2018-03-01} shop{listedDate: 2019-05-06}", "withdrawn 2018-03-01")] // no beginning after the end
    [InlineData("maker:archived{withdrawnDate: 2020-03-01} store:maker{}", "")] // it is back
    public void A_product_says_when_it_came_and_went(string rows, string expected)
    {
        var small = new Small
        {
            Rows =
            [
                .. Regex.Matches(rows, @"([a-z]+)(:[a-z]+)?(\{[^}]*\})").Select((row, number) => Row($"{row.Groups[1]}:{number}", "Knight", "IW-001", Ean(1), hints: row.Groups[3].Value, seen: "2020-07-01/2020-12-31")
                    with { Url = row.Groups[2].Value switch { ":copy" => "https://web.archive.org/web/20160504000000/https://page.test", ":catalogue" => "https://web.archive.org/web/20160504000000/https://page.test/all.PDF", _ => "https://page.test" }, MissStreak = row.Groups[2].Value == ":missed" ? 3 : 0, Archived = row.Groups[2].Value == ":archived" || row.Groups[1].Value == "old" }),
            ],
        };
        small.Sources["old"] = small.Sources["archive"] with { Id = "old", Makes = ["iron"], LaunchesOn = DayOfWeek.Saturday, NoLaunchDays = [new(2015, 6, 1)] };
        if (rows.Contains(":maker", StringComparison.Ordinal)) small.Sources["store"] = small.Sources["store"] with { Kind = SourceKind.Manufacturer };
        var product = small.Product;
        Assert.Equal(expected, string.Join(' ', new[] { ("released", product.ReleaseDate), ("listed", product.FirstListed), ("last", product.LastListed), ("withdrawn", product.WithdrawnDate) }
            .Where(said => said.Item2 is not null).Select(said => $"{said.Item1} {said.Item2:yyyy-MM-dd}")));
    }

    [Theory]
    [InlineData("maker:1 IW-001 1", 1, EanConfidence.Confirmed, "", false)]
    [InlineData("shop:1 IW-001 1", 1, EanConfidence.Provisional, "", false)]
    [InlineData("shop:1 IW-001 1, shop:2 IW-001 1", 1, EanConfidence.Provisional, "", false)] // one shop is one voice
    [InlineData("shop:1 IW-001 1, numbers:1 - 1", 1, EanConfidence.Confirmed, "", false)]
    [InlineData("shop:1 IW-001 2, maker:1 IW-001 1", 1, EanConfidence.Confirmed, "2", false)] // the maker sells it under one
    [InlineData("shop:1 IW-002 2, shop:2 IW-002 1, maker:1 IW-001 1", 1, EanConfidence.Conflicted, "2", true)] // the other came only with another code
    [InlineData("person:1 IW-001 1, shop:1 IW-001 1, maker:1 IW-001 2", 2, EanConfidence.Confirmed, "1", false)] // before what was once written down
    [InlineData("person:1 IW-001 2, shop:1 IW-001 2, shop:2 IW-001 1, store:1 IW-001 1", 2, EanConfidence.Conflicted, "1", true)] // of two on sale, the more believed
    [InlineData("shop:1 IW-001 1, shop:2 IW-001 2, store:1 IW-001 2", 2, EanConfidence.Conflicted, "1", true)] // more shops
    [InlineData("shop:1 IW-001 2, store:1 IW-001 1", 1, EanConfidence.Conflicted, "2", true)] // the smaller number
    [InlineData("person:1 IW-001 1, shop:1 IW-001 2", 2, EanConfidence.Conflicted, "1", true)] // what is on sale before what was once written down
    [InlineData("maker:1 IW-001 1 gone, shop:1 IW-001 2", 2, EanConfidence.Conflicted, "1", true)]
    [InlineData("maker:1 IW-001 1 archived, shop:1 IW-001 2", 2, EanConfidence.Conflicted, "1", true)]
    [InlineData("maker:1 IW-001 2, maker:2 IW-002 1, maker:3 IW-002 2", 2, EanConfidence.Conflicted, "1", true)] // the maker has the other under another code
    [InlineData("maker:1 IW-001 1, maker:2 IW-001 2", 1, EanConfidence.Conflicted, "2", true)]
    [InlineData("shop:1 IW-001 -", 0, null, "", false)]
    [InlineData("maker:1 IW-001 1, shop:1 IW-001 3, store:1 IW-001 3, shop:2 IW-001 2", 1, EanConfidence.Confirmed, "2 3", false)]
    [InlineData("maker:1 - 1, shop:1 - 2", 1, EanConfidence.Confirmed, "2", false)] // a product without a code
    public void One_barcode_is_the_primary_and_all_are_published(string stated, int primary, EanConfidence? confidence, string others, bool isReported)
    {
        var small = new Small
        {
            Rows =
            [
                .. stated.Split(", ").Select(row => row.Split(' ')).Select(row =>
                    Row(row[0], "Knight", row[1] == "-" ? null : row[1], row[2] == "-" ? null : Ean(int.Parse(row[2], System.Globalization.CultureInfo.InvariantCulture))) with { MissStreak = row[^1] == "gone" ? 3 : 2, Archived = row[^1] == "archived" }),
            ],
        };
        var product = small.Products[0];
        Assert.Equal((primary == 0 ? null : Ean(primary), confidence), (product.Ean, product.EanConfidence));
        Assert.Equal([.. others.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(other => Ean(int.Parse(other, System.Globalization.CultureInfo.InvariantCulture)))], product.AdditionalEans);
        Assert.Equal(isReported, small.Remarks.Any(remark => remark.StartsWith("{'type':'ean-mismatch'", StringComparison.Ordinal)));
    }

    [Fact]
    public void Two_databases_of_barcodes_confirm_nothing_because_one_copies_the_other()
    {
        var small = new Small { Rows = [Row("shop:1", "Knight", "IW-001"), Row("numbers:1", "Item", ean: Ean(1)), Row("digits:1", "Item", ean: Ean(1))], Matches = "joins: {'numbers:1': iron/IW-001, 'digits:1': iron/IW-001}" };
        small.Sources["digits"] = small.Sources["numbers"] with { Id = "digits" };
        Assert.Equal((Ean(1), EanConfidence.Provisional), (small.Product.Ean, small.Product.EanConfidence));
    }

    [Theory]
    [InlineData("K1", EanConfidence.Confirmed)] // no code of the maker's
    [InlineData("IW-001", EanConfidence.Confirmed)] // the same, written out
    [InlineData("IW-002", EanConfidence.Conflicted)] // filed under another product's
    public void A_code_given_by_hand_vouches_for_the_barcode_unless_the_row_was_filed_under_another(string sku, EanConfidence confidence)
    {
        var small = new Small { Rows = [Row("maker:1", "Knight", sku, Ean(1)), Row("shop:1", "Knight", "IW-001A", Ean(2))], Matches = "reassignCodes: {'maker:1': IW-001A}" };
        Assert.Equal((Ean(1), confidence), (small.Product.Ean, small.Product.EanConfidence));
    }

    [Fact]
    public void A_code_that_was_read_elsewhere_vouches_for_the_barcode_as_well()
    {
        var small = new Small { Rows = [Row("maker:/a", "Knight", "7", Ean(1), hints: "{tags: IW-001}"), Row("maker:a", "Knight", "7", Ean(2), hints: "{tags: IW-001}") with { MissStreak = 3 }] };
        small.Sources["maker"] = small.Sources["maker"] with { SkuIsListingId = true, CodeFromHint = "tags" };
        Assert.Equal(("iron/IW-001", Ean(1), EanConfidence.Confirmed), (small.Product.Id, small.Product.Ean, small.Product.EanConfidence));
    }

    [Theory]
    [InlineData("{hint: shelves}", "[Old Wars, New]", "Old Wars")]
    [InlineData("{hint: shelves, not: [New], names: {Old Wars: The Old Wars}}", "[New, Old Wars]", "The Old Wars")]
    [InlineData("{hint: shelves, onlyNamed: true, names: {b: Second, a: First}}", "[a, b, c]", "Second")] // the order is that of the names
    [InlineData("{hint: shelves, onlyNamed: true, names: {b: Second}}", "[a]", null)]
    [InlineData("{hint: line}", "[a]", null)]
    public void The_range_is_the_shelf_of_the_makers_own_shop(string rule, string shelves, string? range)
    {
        var small = new Small { Rows = [Row("maker:1", "Knight", "IW-001", hints: $"{{shelves: {shelves}}}"), Row("shop:1", "Knight", "IW-001", hints: "{shelves: [Sale]}")] };
        small.Sources["maker"] = small.Sources["maker"] with { Range = Yaml.Parse<RangeRule>(rule, "rule") };
        small.Sources["shop"] = small.Sources["shop"] with { Range = Yaml.Parse<RangeRule>("{hint: shelves}", "rule") };
        Assert.Equal(range, small.Product.Range);
    }

    [Fact]
    public void The_short_number_is_the_makers_or_the_one_in_a_shops_title()
    {
        var small = new Small
        {
            Iron = @"shortCode: '\d{2}-\d{2}'",
            Rows = [Row("maker:1", "Knight", "IW-001", hints: "{sscCode: 12-34}"), Row("shop:1", "Knight 99-99", "IW-001"), Row("shop:2", "Squire (56-78)", "IW-002"), Row("shop:3", "Page", "IW-003")],
        };
        Assert.Equal("12-34 56-78 ", string.Join(' ', small.Products.Select(product => product.ShortCode)));
    }

    [Fact]
    public void Where_people_took_the_code_away_none_speaks_against_a_barcode()
    {
        var small = new Small { Rows = [Row("maker:1", "Knight", "IW-001", Ean(1)), Row("shop:1", "Knight", "IW-001", Ean(2))], Matches = "aliases: {iron/IW-001: iron/knight}" };
        Assert.Equal(("iron/knight", null, Ean(1), EanConfidence.Confirmed), (small.Product.Id, small.Product.ProductCode, small.Product.Ean, small.Product.EanConfidence));
    }

    [Fact]
    public void People_are_asked_in_the_order_of_the_products()
    {
        var codes = Enumerable.Range(100, 200).Select(number => $"IW-{number}").ToList();
        var small = new Small { Rows = [.. codes.SelectMany((code, at) => (Observation[])[Row($"shop:{at}", "Knight", code, Ean(at)), Row($"store:{at}", "Knight", code, Ean(1000 + at))])] };
        Assert.Equal([.. codes.Select(code => $"iron/{code}")], small.Conflicts);
    }

    [Fact]
    public void A_person_picks_the_primary_barcode_and_nobody_is_asked_again()
    {
        Observation[] rows = [Row("shop:1", "Knight", "IW-001", Ean(1)), Row("store:1", "Knight", "IW-001", Ean(2)), Row("shop:3", "Squire", "IW-003", Ean(3))];
        Assert.Equal([$"{{'type':'ean-mismatch','entity':'iron/IW-001','chosen':'{Ean(1)}','assertions':[{{'ean':'{Ean(1)}','sources':['shop']}},{{'ean':'{Ean(2)}','sources':['store']}}]}}"], new Small { Rows = rows }.Remarks);

        var small = new Small { Rows = rows, Matches = $"preferEans: {{iron/IW-001: '{Ean(2)[..7]} {Ean(2)[7..]}', iron/IW-003: '{Ean(9)}'}}" };
        Assert.Equal((Ean(2), EanConfidence.Conflicted), (small["iron/IW-001"].Ean, small["iron/IW-001"].EanConfidence));
        Assert.Equal((Ean(3), EanConfidence.Provisional), (small["iron/IW-003"].Ean, small["iron/IW-003"].EanConfidence)); // nobody has the picked one
        Assert.Empty(small.Remarks);

        // Also against the maker, and then it stays in doubt.
        var against = new Small { Rows = [Row("maker:1", "Knight", "IW-001", Ean(1)), Row("shop:1", "Knight", "IW-001", Ean(2))], Matches = $"preferEans: {{iron/IW-001: '{Ean(2)}'}}" };
        Assert.Equal((Ean(2), EanConfidence.Conflicted), (against.Product.Ean, against.Product.EanConfidence));
    }

    [Fact]
    public void One_barcode_on_two_products_is_reported()
    {
        var small = new Small
        {
            Rows = [Row("maker:1", "Knight", "IW-001", Ean(1)), Row("shop:1", "Knight", "IW-001", Ean(2)), Row("shop:2", "Tree", ean: Ean(2), maker: "oak")],
            Retained = $"{{iron/IW-001: ['{Ean(3)}'], oak/tree: ['{Ean(3)}']}}",
        };
        Assert.Equal($"{{'type':'ean-shared','ean':'{Ean(2)}','entities':['iron/IW-001','oak/tree'],'additionalIn':['iron/IW-001']}}", small.Remarks.Single(remark => remark.Contains("ean-shared", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("maker", Status.Current, Witness.Maker, "in_stock")]
    [InlineData("shop", Status.Current, Witness.Retailer, "in_stock")]
    [InlineData("shop:discontinued", Status.SuspectedDiscontinued, Witness.Dropped, "in_stock")] // a shop cannot say that for the maker
    [InlineData("maker:discontinued shop", Status.Discontinued, Witness.Maker, "in_stock")]
    [InlineData("maker:gone shop", Status.SuspectedDiscontinued, Witness.Dropped, "in_stock")] // only the maker has dropped it
    [InlineData("maker:gone shop:gone", Status.SuspectedDiscontinued, Witness.Dropped, null)]
    [InlineData("maker:down", Status.SuspectedDiscontinued, Witness.Dropped, null)]
    [InlineData("maker:archived shop", Status.Discontinued, Witness.Maker, "in_stock")]
    [InlineData("maker:register", Status.SuspectedDiscontinued, Witness.Unverified, null)] // it was made once
    [InlineData("maker:register shop", Status.Current, Witness.Retailer, "in_stock")]
    [InlineData("maker:register shop:archived", Status.SuspectedDiscontinued, Witness.Unverified, null)]
    [InlineData("shop:archived", Status.SuspectedDiscontinued, Witness.Archive, null)]
    [InlineData("shop:archived numbers", Status.SuspectedDiscontinued, Witness.Archive, null)]
    [InlineData("old:archived", Status.Discontinued, Witness.Archive, null)] // an archive of the maker's own shop
    [InlineData("old:archived shop", Status.SuspectedDiscontinued, Witness.Dropped, "in_stock")] // the maker once had it, and shops sell the rest
    [InlineData("person", Status.SuspectedDiscontinued, Witness.Unverified, null)] // no person has it on a shelf
    [InlineData("person:elsewhere", Status.Current, Witness.Unverified, null)] // but may have seen it where no source looks
    [InlineData("person:elsewhere maker:gone", Status.SuspectedDiscontinued, Witness.Dropped, null)]
    [InlineData("person:elsewhere old:archived", Status.SuspectedDiscontinued, Witness.Unverified, null)] // where they sell what is left
    [InlineData("person maker:gone", Status.SuspectedDiscontinued, Witness.Dropped, null)]
    [InlineData("numbers maker:gone", Status.SuspectedDiscontinued, Witness.Dropped, null)]
    [InlineData("hides", Status.Current, Witness.Maker, "in_stock")]
    [InlineData("hides:gone", Status.Current, Witness.Unverified, null)] // a maker's shop that hides what is sold out
    [InlineData("hides:gone shop", Status.Current, Witness.Retailer, "in_stock")]
    [InlineData("hides:gone shop:gone", Status.SuspectedDiscontinued, Witness.Dropped, null)]
    [InlineData("hides:gone old:archived", Status.SuspectedDiscontinued, Witness.Unverified, null)]
    [InlineData("hiding:gone", Status.Current, Witness.Unverified, null)] // and another's
    [InlineData("hiding:discontinued", Status.SuspectedDiscontinued, Witness.Dropped, "in_stock")] // whose page is there and says so
    [InlineData("person:hidden", Status.Current, Witness.Unverified, null)]
    [InlineData("shop:retired", Status.Current, Witness.Retailer, "in_stock")] // only a person's word is that
    [InlineData("person:retired maker", Status.Discontinued, Witness.Override, "in_stock")]
    [InlineData("person:discontinued", Status.Discontinued, Witness.Maker, null)]
    public void The_maker_decides_whether_a_product_is_still_made(string rows, Status status, Witness basis, string? availability)
    {
        var small = new Small
        {
            Rows =
            [
                .. rows.Split(' ').Select(row => row.Split(':')).Select(row => (Source: row[0], Says: row.Length > 1 ? row[1] : "")).Select(row =>
                    Row($"{row.Source}:1", row.Says == "discontinued" ? "Knight - discontinued" : "Knight (sold out)", "IW-001", Ean(1), hints: row.Says == "retired" ? "{status: discontinued}" : row.Says == "down" ? "{pageGone: true}" : row.Says == "register" ? "{registerOnly: true}" : "{}")
                        with { Archived = row.Says == "archived", MissStreak = row.Says == "gone" ? 3 : 2, Availability = "in_stock", Url = row.Says is "elsewhere" or "hidden" ? $"https://{row.Says}.test/a" : null }),
            ],
        };
        small.Sources["old"] = small.Sources["archive"] with { Id = "old", Makes = ["iron"] };
        small.Sources["hides"] = small.Sources["maker"] with { Id = "hides", BaseUrl = "https://hidden.test", HidesSoldOut = true };
        small.Sources["hiding"] = small.Sources["shop"] with { Id = "hiding", HidesSoldOut = true };
        Assert.Equal((status, basis, availability), (small.Product.Status, small.Product.StatusBasis, small.Product.Availability));
    }

    [Theory]
    [InlineData("{gameSystem: war, tradeCategory: WAR - Orcs, faction: elves}", "war", Basis.Stated, "elves")]
    [InlineData("{tradeCategory: WAR - Orcs, faction: general}", "war", Basis.Mapped, null)]
    [InlineData("{}", "guessed", Basis.Classified, "orcs")]
    [InlineData("{faction: elves}", "guessed", Basis.Classified, "elves")]
    public void A_game_is_stated_or_mapped_or_guessed(string hints, string game, Basis basis, string? faction)
    {
        var small = new Small
        {
            Rows =
            [
                Row("shop:1", "Knight", "IW-001", hints: hints), Row("shop:2", "Squire (Sold Out)", ean: Ean(2)), Row("shop:3", "Page (Sold Out)", "IW-003"),
                Row("shop:4", "Rook", "IW-004", hints: "{faction: general}"), Row("store:4", "Rook", "IW-004", hints: "{faction: elves}"),
            ],
            Guesses = $$"""
                iron/IW-001: {gameSystem: guessed, faction: orcs}
                iron/squire-sold-out: {gameSystem: guessed, faction: general}
                iron/page-sold-out: {gameSystem: guessed, faction: null}
                """,
        };
        Assert.Equal((game, basis, faction), (small["iron/IW-001"].GameSystems.Single(), small["iron/IW-001"].GameSystemsBasis, small["iron/IW-001"].Faction));
        // The guess about a product without a code was filed under the name as the shop writes it.
        Assert.Equal(("guessed", null), (small["iron/squire"].GameSystems.Single(), small["iron/squire"].Faction));
        Assert.Empty(small["iron/IW-003"].GameSystems);
        Assert.Equal("elves", small["iron/IW-004"].Faction); // a word that is no army hides none
    }

    [Fact]
    public void A_guess_is_that_of_the_id_first_and_a_shelf_that_of_its_shop()
    {
        var small = new Small
        {
            Rows = [Row("shop:1", "Cook (Sold Out)"), Row("store:1", "Ox", hints: "{tradeCategory: WAR}")],
            Guesses = $$"""
                iron/cook: {gameSystem: war, faction: null}
                iron/cook-sold-out: {gameSystem: guessed, faction: null}
                """,
        };
        Assert.Equal("war", small["iron/cook"].GameSystems.Single());
        Assert.Empty(small["iron/ox"].GameSystems);
    }

    [Theory]
    [InlineData("{contentSkus: [A, B], contentCodes: [C]}", ContentsFrom.Stated, "A | B")]
    [InlineData("{contentLines: [6 x 18 ml/0.6 fl oz, Ref. 26.235, 1x BURNING GOLD - 1606, '1x ref. 1761 Pigments 30ml - DARK RED OXIDE 30ml', '-*• 72.098 Elven Flesh.', 'MMP-009 Olive RAL 6003', 2x 17 ml, 2x35 g Tubs, 0x Sand, 72.099 17 ml, 1x Bronze 72.004]}", ContentsFrom.Description,
        "1 1606 BURNING GOLD | 1 1761 Pigments - DARK RED OXIDE | 72.098 Elven Flesh | MMP-009 Olive RAL 6003 | 1 72.004 Bronze")]
    [InlineData("{contentLines: ['A set:', '- Red', '- Blue']}", ContentsFrom.Description, "Red | Blue")]
    [InlineData("{contentLines: [1x Red], contentNames: ['PBK7, PR83:1, PB15.3 – Sepia', Ochre – Series 3 (PBR 48)]}", ContentsFrom.Description, "Sepia | Ochre")]
    [InlineData("{contentNames: [Red], contentCodes: [C, D]}", ContentsFrom.Description, "C | D")]
    [InlineData("{contentNames: [Red, Blue], contentCodes: [C, D]}", ContentsFrom.Description, "Red | Blue")]
    [InlineData("{contentNames: [2x Red, '- Blue', '- 3x Green']}", ContentsFrom.Description, "2 Red | Blue | 3 Green")]
    [InlineData("{contentLines: [1x Red, 1x Blue], description: '- AK11001 White<br>- AK11002 Black'}", ContentsFrom.Description, "AK11001 White | AK11002 Black")]
    [InlineData("{description: '<ul><li>2x AK11001 - White</li><li>AK11001: White &amp; more</li><li><b>1 x AK11002 Black</b></li></ul><p>Not included:</p>- AK11003 Red'}", ContentsFrom.Description,
        "2 AK11001 White | AK11001 White & more | 1 AK11002 Black")]
    [InlineData("{description: '<span class=\"collapseomatic\">x</span><br>- AK11001 White<br>- AK11002 Black<span class=\"collapseomatic\">x</span><br>- AK11001 Blanco'}", ContentsFrom.Description, "AK11001 White | AK11002 Black")]
    [InlineData("{description: '- AK11001 White<br>- AK11002 Black<br>No incluidos:<br>- AK11003 Red'}", ContentsFrom.Description, "AK11001 White | AK11002 Black")]
    [InlineData("{description: '- AK11001 White<br>- AK11002 Black<br>Optional material:<br>- AK11003 Red'}", ContentsFrom.Description, "AK11001 White | AK11002 Black")]
    [InlineData("{description: 'Box not included.<br>- RC960 &#8211; Dark Green<br>- AKABT015 Shadow Brown<br>- AKMQ007 JADE<br>- AKG02'}", ContentsFrom.Description, "RC960 Dark Green | AKABT015 Shadow Brown | AKMQ007 JADE | AKG02")]
    [InlineData("{description: '- AK11001 White<br>- AK11001 White'}", null, "")] // one code alone is a hint at another product
    public void What_a_box_holds_is_told_in_one_of_five_ways(string hints, ContentsFrom? from, string items)
    {
        var product = new Small { Rows = [Row("maker:1", "Knight", "IW-001", hints: hints)] }.Product;
        Assert.Equal((from, items), (product.ContentsFrom, string.Join(" | ", product.Contents.Select(item => string.Join(' ', new[] { item.Quantity?.ToString("0", null), item.Code, item.Name }.OfType<string>())))));
    }

    [Theory]
    [InlineData("SFP3-N001", "Red (pack of 6)", "SFP3-N001-S")]
    [InlineData("SFP3-N001", "Red", null)]
    [InlineData("IW-001", "Red (pack of 6)", null)]
    public void A_case_of_one_paint_holds_the_single_pot(string sku, string name, string? pot)
    {
        var product = new Small { Rows = [Row("maker:1", name, sku)] }.Product;
        Assert.Equal((pot, pot is null ? null : ContentsFrom.Sku), (product.Contents.SingleOrDefault()?.Code, product.ContentsFrom));
    }

    [Fact]
    public void What_was_published_and_what_people_decided_comes_last()
    {
        var small = new Small
        {
            Rows = [Row("maker:1", "Knight", "IW-001", Ean(1), hints: "{gameSystem: war, category: miniatures}"), Row("shop:1", "Knight", "IW-001", Ean(5)), Row("shop:2", "Squire", "IW-002"), Row("shop:3", "Page", "IW-003", Ean(4))],
            Matches = "supersessions: {iron/IW-002: iron/IW-001, iron/IW-008: iron/IW-001}\nbundles: {iron/IW-001: iron/IW-003}",
            Retract = "[iron/IW-003]",
            Retained = $"{{iron/IW-001: ['{Ean(3)}', '{Ean(1)}', '{Ean(2)}'], iron/IW-002: ['{Ean(6)}']}}",
            Overrides = """
                products:
                  iron/IW-001: {gameSystems: [], category: null, name: Sir Knight}
                  iron/IW-002: {additionalEans: [], role: tool}
                  iron/IW-004: {name: Nobody}
                """,
            Guesses = "iron/IW-001: {gameSystem: guessed, faction: orcs}", // no guess fills what a person emptied
        };
        Assert.Equal(["iron/IW-001: maker:1 shop:1", "iron/IW-002: shop:2"], small.Groups);
        var knight = small["iron/IW-001"];
        Assert.Equal(("Sir Knight", null, Basis.Override, null), (knight.Name, knight.Category, knight.GameSystemsBasis, knight.BundleOf));
        Assert.Equal([Ean(2), Ean(3), Ean(5)], knight.AdditionalEans);
        Assert.Equal(["iron/IW-002"], knight.Supersedes);
        Assert.Empty(knight.GameSystems);
        var squire = small["iron/IW-002"];
        Assert.Equal(("iron/IW-001", Role.Tool, Basis.Override), (squire.SupersededBy, squire.Role, squire.RoleBasis));
        Assert.Empty(squire.AdditionalEans);
        Assert.Contains("there is no product iron/IW-004", small.Notices.Single().Message, StringComparison.Ordinal);
    }

    [Fact]
    public void What_a_person_read_on_a_box_replaces_the_list_of_its_source()
    {
        var small = new Small
        {
            Rows = [Row("shop:1", "Reds", "IW-001", hints: "{contentCodes: [A1, A2]}"), Row("shop:2", "Blues", "IW-002", hints: "{contentCodes: [B1]}"), Row("shop:3", "Greens", "IW-003", hints: "{contentCodes: [C1]}")],
            Contents = "{iron/IW-001: [{code: A1, name: Red}, {name: Pink, quantity: 2}], iron/IW-002: [], iron/IW-009: []}",
        };
        Assert.Equal([new BoxItem { Code = "A1", Name = "Red" }, new BoxItem { Name = "Pink", Quantity = 2 }], small["iron/IW-001"].Contents);
        Assert.Equal((ContentsFrom.Stated, null, ContentsFrom.Description), (small["iron/IW-001"].ContentsFrom, small["iron/IW-002"].ContentsFrom, small["iron/IW-003"].ContentsFrom));
        Assert.Empty(small["iron/IW-002"].Contents);
        Assert.Equal("data/catalog/set-contents.yaml", small.Notices.Single().File);
    }

    [Theory]
    [InlineData("aliases: {iron/old: iron/knight}", "{}", "aliases: iron/knight is retracted")]
    [InlineData("joins: {'shop:9': iron/knight}", "{}", "joins: iron/knight is retracted")]
    [InlineData("supersessions: {iron/knight: iron/IW-001}", "{}", "supersessions: iron/knight is retracted")]
    [InlineData("supersessions: {iron/IW-001: iron/knight}", "{}", "supersessions: iron/knight is retracted")]
    [InlineData("", "{category: tanks}", "iron/IW-001 has the category 'tanks'")]
    [InlineData("", "{packaging: bag}", "iron/IW-001 has the packaging 'bag'")]
    [InlineData("", "{gameSystem: peace}", "iron/IW-001 has the game 'peace'")]
    [InlineData("", "{role: glue}", "shop:1 has the role 'glue'")]
    public void Decisions_that_contradict_each_other_and_unknown_words_are_errors(string matches, string hints, string message)
    {
        var error = Assert.Throws<DataException>(() => new Small { Rows = [Row("shop:1", "Knight", "IW-001", hints: hints)], Matches = matches, Retract = "[iron/knight]" }.Products);
        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_words_of_a_person_are_looked_up_too()
    {
        var small = new Small { Rows = [Row("shop:1", "Knight", "IW-001")], Overrides = "products: {iron/IW-001: {category: tanks, packaging: bag}}" };
        var error = Assert.Throws<DataException>(() => small.Products);
        Assert.Contains("iron/IW-001 has the category 'tanks'", error.Message, StringComparison.Ordinal);
        Assert.Contains("iron/IW-001 has the packaging 'bag'", error.Message, StringComparison.Ordinal);
    }
}
