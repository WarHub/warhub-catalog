using WarHub.Catalog.Core;
using static WarHub.Catalog.Products.Tests.Small;

namespace WarHub.Catalog.Products.Tests;

public class JoinTests
{
    [Fact]
    public void Rows_of_one_maker_with_one_code_or_one_barcode_are_one_product()
    {
        var small = new Small
        {
            Rows =
            [
                Row("maker:1", "Knight", "IW-001", Ean(1)), Row("shop:1", "Knights", "iw-001"), Row("shop:2", "Ritter", "77", Ean(1)), Row("shop:3", "Squire", "IW-002"), Row("store:3", "Page", ean: Ean(3)),
                Row("archive:3", "Knappe", ean: Ean(3)), Row("shop:5", "Tree", "IW-001", maker: "oak"),
                Row("paints:6", "Knight Red", "IW-001"), // is in the other catalog
            ],
        };
        Assert.Equal(["iron/IW-001: maker:1 shop:1 shop:2", "iron/IW-002: shop:3", "iron/page: archive:3 store:3", "oak/tree: shop:5"], small.Groups);
        Assert.Empty(small.Remarks);
    }

    [Fact]
    public void The_order_of_the_rows_decides_nothing()
    {
        Observation[] rows =
        [
            Row("maker:1", "Knight", "IW-001", Ean(1)), Row("shop:1", "Knight", "IW-001", Ean(2)), Row("shop:2", "Knight", "IW-002", Ean(2)), Row("store:1", "Knight", ean: Ean(2)), Row("store:2", "Knight"),
            Row("numbers:1", "Knight", ean: Ean(1)), Row("store:3", "Page", ean: Ean(4)), Row("store:4", "Pages", ean: Ean(4)),
            Row("maker:5", "Tree", "IW-005", Ean(5)), Row("shop:5", "Baum", ean: Ean(5), maker: "oak"), Row("store:5", "Arbre", ean: Ean(5), maker: "oak"),
        ];
        var (one, other) = (new Small { Rows = rows }, new Small { Rows = [.. rows.Reverse()] });
        Assert.Equal(one.Groups, other.Groups);
        Assert.Equal(one.Remarks, other.Remarks);
        Assert.Equal(one.Products.Select(product => (product.Name, product.Ean)), other.Products.Select(product => (product.Name, product.Ean)));
    }

    [Fact]
    public void A_barcode_that_two_makers_have_joins_nothing()
    {
        var small = new Small { Rows = [Row("maker:1", "Knight", "IW-001", Ean(1)), Row("shop:2", "Tree", ean: Ean(1), maker: "oak"), Row("store:2", "Tree too", ean: Ean(1), maker: "oak")] };
        Assert.Equal(["iron/IW-001: maker:1", "oak/tree: shop:2", "oak/tree-too: store:2"], small.Groups);
        Assert.Equal(
        [
            $"{{'type':'cross-manufacturer-ean','ean':'{Ean(1)}','keys':['maker:1','shop:2','store:2']}}", $"{{'type':'ean-shared','ean':'{Ean(1)}','entities':['iron/IW-001','oak/tree','oak/tree-too']}}",
        ], small.Remarks);
    }

    [Fact]
    public void Who_made_it_says_whoever_read_the_page_before_the_shelf_it_stood_on()
    {
        var small = new Small
        {
            Rows =
            [
                Row("shop:1", "Knight", "IW-001", maker: "oak") with { Url = "https://a/Knight/?ref=1" }, Row("store:1", "Knight") with { Url = "https://a/knight#top" },
                Row("shop:2", "Squire", "IW-002", maker: "oak") with { Url = "https://a/squire" }, Row("shop:3", "Page", maker: null), Row("shop:4", "Horse", "IW-004", maker: "oak"),
                Row("maker:5", "Mule", "IW-005", Ean(5), maker: "oak"),
                Row("shop:6", "Cart", maker: "oak") with { Url = "https://a/cart" }, Row("store:6", "Cart") with { Url = "https://a/cart" }, Row("archive:6", "Cart", maker: "oak") with { Url = "https://a/cart" }, // two makers
                Row("shop:7", "Wagon", maker: "oak") with { Url = "https://a/wagon" }, Row("store:7", "Wagon") with { Url = "https://a/wagon" },
                Row("shop:8", "Plough") with { Url = "https://a/plough" }, Row("store:8", "Plough", maker: "oak") with { Url = "https://a/plough" }, // a decision is about its row alone
                Row("store:9", "Barrow", maker: null) with { Url = "https://a/barrow" }, Row("archive:9", "Barrow") with { Url = "https://a/barrow" }, // this shop names makers, and here none
            ],
            Matches = "reassignManufacturer: {'shop:4': iron, 'maker:5': iron, 'shop:7': oak, 'store:8': iron}",
        };
        small.Sources["shop"] = small.Sources["shop"] with { ManufacturerIsShelf = true };
        Assert.Equal(["iron/IW-001: shop:1 store:1", "iron/IW-004: shop:4", "iron/IW-005: maker:5", "iron/barrow: archive:9", "iron/cart: store:6", "iron/plough: store:8", "iron/wagon: store:7", "oak/cart: archive:6 shop:6", "oak/plough: shop:8", "oak/squire: shop:2", "oak/wagon: shop:7"], small.Groups);
        Assert.Equal(EanConfidence.Confirmed, small["iron/IW-005"].EanConfidence); // it speaks of its own product after all
        Assert.Equal(
        [
            "{'type':'shelf-manufacturer-corrected','key':'shop:1','name':'Knight','shelf':'oak','maker':'iron','url':'https://a/knight'}", "{'type':'shelf-manufacturer-corrected','key':'shop:7','name':'Wagon','shelf':'oak','maker':'iron','url':'https://a/wagon'}",
            "{'type':'shelf-manufacturer-corrected','key':'shop:8','name':'Plough','shelf':'iron','maker':'oak','url':'https://a/plough'}",
            "{'type':'unattributed','key':'shop:3','name':'Page'}", "{'type':'unattributed','key':'store:9','name':'Barrow'}",
        ], small.Remarks);
    }

    [Fact]
    public void People_correct_codes_and_barcodes()
    {
        var small = new Small
        {
            Rows =
            [
                Row("shop:1", "Knight", "IW-001", Ean(1)), Row("shop:2", "Squire", "IW-001", Ean(2)), Row("shop:3", "Page", "IW-001", Ean(3)), Row("store:1", "Horse", "IW-004", Ean(1)), Row("store:2", "Horses", "IW-004", Ean(1)),
                Row("store:3", "Mule", "IW-005", Ean(1)), Row("shop:4", "Ox", "IW-006"),
            ],
            Matches = $$"""
                reassignCodes: {'shop:2': KIT 2, 'shop:4': IW-007}
                rejectCodes: ['shop:2', 'shop:3']
                rejectEans: {'store:3': ['{{Ean(1)}}']}
                rejectEansByCode:
                  store: {iron/IW-004: ['{{Ean(1)[..12]}} {{Ean(1)[12..]}}']}
                """,
        };
        Assert.Equal(["iron/IW-001: shop:1", "iron/IW-004: store:1 store:2", "iron/IW-005: store:3", "iron/IW-007: shop:4", "iron/KIT 2: shop:2", "iron/page: shop:3"], small.Groups);
        Assert.Equal([Ean(1), null, null, null, Ean(2), Ean(3)], small.Products.Select(product => product.Ean).ToList());
        Assert.Equal(("IW-007", null), (small["iron/IW-007"].ProductCode, small["iron/IW-007"].Sku));
    }

    [Theory]
    [InlineData("{}", "PIW-001x6", null, "IW-001")]
    [InlineData("{}", "PIW-001x6", "PIW-001x60", "IW-001")] // the barcode field holds the same pack
    [InlineData("{}", "PIW-001x6", "PIW-002x60", null)] // and here another
    [InlineData("{tags: [IW-001]}", "IW-009", null, "IW-009")] // it states one
    [InlineData("{tags: [IW-002]}", "PIW-001x6", null, "IW-001")]
    [InlineData("{tags: [IW-002]}", "12-34", null, "IW-002")]
    [InlineData("{tags: [' IW-001 ']}", "x", null, "IW-001")]
    [InlineData("{tags: [IW-001, new, iw-001]}", "x", null, "IW-001")]
    [InlineData("{tags: [IRON, IW-009]}", "x", null, "IW-009")] // a word is no code unless somebody states it
    [InlineData("{tags: [IW-001, IW-002]}", "x", null, null)]
    [InlineData("{tags: [IW-009]}", "x", "9900000000080", "IW-009")] // the barcode has a code already, but another maker's
    [InlineData("{tags: [IW -001]}", "x", null, null)] // words, which look like a code without the space
    [InlineData("{}", "12-34", null, "IW-001")]
    [InlineData("{}", "78-90", null, "IW-007")] // half of the words are enough
    [InlineData("{}", "56-78", null, null)] // no word of the title is in the product's name
    [InlineData("{}", "90-12", null, null)] // the maker gave the number twice
    [InlineData("{}", "34-56", null, null)] // three letters begin many words
    public void A_code_is_read_where_the_row_shows_it(string hints, string sku, string? ean, string? code)
    {
        var small = new Small
        {
            Rows =
            [
                Row("maker:1", "Knight", "IW-001", hints: "{sscCode: ' 12-34 '}"), Row("maker:2", "Dragon", "IW-002", hints: "{sscCode: 56-78}"), Row("maker:3", "Mounted Knight", "IW-003", hints: "{sscCode: 90-12}"),
                Row("maker:4", "Mounted Knight", "IW-004", hints: "{sscCode: 90-12}"), Row("maker:5", "Mou", "IW-005", hints: "{sscCode: 34-56}"),
                Row("maker:6", "The Dragon of the Hill", "IW-001", hints: "{sscCode: 12-34}"), // once more, under another name
                Row("maker:7", "Mounted Giant", "IW-007", hints: "{sscCode: 78-90}"), Row("store:8", "Mounted Knight", ean: Ean(8), maker: "oak", hints: "{sscCode: 12-34}"),
                Row("shop:1", "The Mounted Knights", sku, ean, hints: hints),
            ],
            Iron = @"packCode: 'P(.+)x6', shortCode: '\d\d-\d\d'",
            Matches = "reassignCodes: {'store:8': OAK-8}",
        };
        small.Sources["shop"] = small.Sources["shop"] with { CodeFromHint = "tags" };
        Assert.Equal(code, small.Products.Single(product => product.Evidence.Contains("shop:1", StringComparer.Ordinal)).ProductCode);
    }

    [Theory]
    [InlineData("https://img/7-red-knight-IW-001-2.jpg?v=1", "https://shop/Red-Knight/?a", "IW-001")]
    [InlineData("https://img/7-red-knight-PIW-001x6-2.jpg", "https://shop/red-knight", "IW-001")]
    [InlineData("https://img/8-red-knight-IW-001-2.jpg", "https://shop/red-knight", null)] // the picture of another listing
    [InlineData("https://img/7-tan-knight-IW-001-2.jpg", "https://shop/red-knight", null)]
    [InlineData("https://img/7-red-knightIW-001-2.jpg", "https://shop/red-knight", null)]
    [InlineData("https://img/7-red-knight-IW-001-2.jpg", null, null)]
    public void A_code_is_read_in_the_name_of_the_picture(string picture, string? page, string? code)
    {
        Observation[] rows = [Row("shop:1", "Knight", "7") with { ImageUrl = picture, Url = page }];
        var small = new Small { Rows = rows, Iron = "packCode: 'P(.+)x6'" };
        Assert.Null(small.Product.ProductCode); // other shops name their pictures otherwise
        small = new() { Rows = rows, Iron = "packCode: 'P(.+)x6'" };
        small.Sources["shop"] = small.Sources["shop"] with { CodeFromImageName = true, SkuIsListingId = true };
        Assert.Equal(code, small.Product.ProductCode);

        // Such a shop's own number is not that of a pack, whatever it looks like.
        small = new() { Rows = [Row("shop:1", "Knight", "PIW-001x6")], Iron = "packCode: 'P(.+)x6'" };
        small.Sources["shop"] = small.Sources["shop"] with { CodeFromImageName = true, SkuIsListingId = true };
        Assert.Null(small.Product.ProductCode);
    }

    [Theory]
    [InlineData("IW-001 - Knight", null, "IW-001")]
    [InlineData("IW-001 - Knight", "IW-002", "IW-002")] // the shop's own field comes first
    [InlineData("Knight IW-001", null, null)]
    [InlineData("Knight", null, null)]
    public void A_code_is_read_in_the_title_of_a_shop_that_prints_it_there(string title, string? sku, string? code)
    {
        var small = new Small { Rows = [Row("maker:1", title, sku)] };
        Assert.Equal(sku, small.Product.ProductCode); // other titles only mention a code
        small = new() { Rows = [Row("maker:1", title, sku)] };
        small.Sources["maker"] = small.Sources["maker"] with { CodeFromTitle = "^(IW-[0-9]{3}) - " };
        Assert.Equal(code, small.Product.ProductCode);
    }

    [Fact]
    public void A_code_in_the_tags_is_a_shelf_when_it_is_a_word_or_on_several_pages()
    {
        Observation[] rows = [Row("shop:1", "Knight", hints: "{tags: IW-001}"), Row("shop:2", "Squire", hints: "{tags: IW-001}"), Row("shop:3", "Page", hints: "{tags: IW-003}"), Row("shop:4", "Horse", hints: "{tags: IRON}")];
        var small = new Small { Rows = rows };
        small.Sources["shop"] = small.Sources["shop"] with { CodeFromHint = "tags" };
        Assert.Equal(["iron/IW-003: shop:3", "iron/horse: shop:4", "iron/knight: shop:1", "iron/squire: shop:2"], small.Groups);

        // Not when somebody states it.
        var known = new Small { Rows = [.. rows, Row("maker:1", "Banner", "IW-001")] };
        known.Sources["shop"] = known.Sources["shop"] with { CodeFromHint = "tags" };
        Assert.Equal(["iron/IW-001: maker:1 shop:1 shop:2", "iron/IW-003: shop:3", "iron/horse: shop:4"], known.Groups);
    }

    [Fact]
    public void A_barcode_speaks_louder_than_a_code_that_was_only_read()
    {
        var small = new Small
        {
            Rows =
            [
                Row("shop:taken", "Knight", ean: Ean(1), hints: "{tags: IW-001}"), Row("maker:1", "Squire", "IW-002", Ean(1)), // the barcode is another product's
                Row("shop:other", "Page", ean: Ean(3), hints: "{tags: IW-003}"), Row("maker:2", "Horse", "IW-003", Ean(4)), // and here the code has another barcode
                Row("shop:fits", "Mule", ean: Ean(5), hints: "{tags: IW-005}"),
                Row("shop:two-a", "Ox", ean: Ean(6), hints: "{tags: IW-006}"), Row("shop:two-b", "Cow", ean: Ean(6), hints: "{tags: IW-007}"), // two codes for one barcode
                Row("maker:8", "Dog", "IW-008"), Row("shop:three-a", "Hound", ean: Ean(8), hints: "{tags: IW-008}"), Row("shop:three-b", "Cat", ean: Ean(9), hints: "{tags: IW-008}"), // two barcodes for one code
            ],
        };
        small.Sources["shop"] = small.Sources["shop"] with { CodeFromHint = "tags" };
        Assert.Equal(
        [
            "iron/IW-002: maker:1 shop:taken", "iron/IW-003: maker:2", "iron/IW-005: shop:fits", "iron/IW-008: maker:8", "iron/cat: shop:three-b", "iron/hound: shop:three-a", "iron/ox: shop:two-a shop:two-b", "iron/page: shop:other",
        ], small.Groups);
        Assert.Empty(small.Remarks);
    }

    [Fact]
    public void A_code_that_was_only_read_does_not_say_which_barcode_of_its_page_it_means()
    {
        var small = new Small
        {
            Rows =
            [
                Row("shop:/a", "Knight", "7", Ean(1)), Row("shop:a", "Ritter", "7", Ean(2)), Row("shop:a3", "Chevalier", "7") with { ImageUrl = "https://img/7-red-IW-001-1.jpg", Url = "https://shop/red" },
                Row("shop:/b", "Squire", "8", Ean(3)), Row("shop:b", "Knappe", "8", hints: "{tags: IW-002}"), // a tag means the row alone, whose barcode is not known
                Row("shop:/c", "Page", "9", Ean(4)), Row("shop:c", "Page", "9") with { ImageUrl = "https://img/9-red-IW-003-1.jpg", Url = "https://shop/red" },
                Row("shop:/d", "Cart", "10", hints: "{tags: IW-004}"), Row("shop:d", "Karren", "10", hints: "{tags: IW-004}"), // one page, so no shelf
            ],
        };
        small.Sources["shop"] = small.Sources["shop"] with { SkuIsListingId = true, CodeFromImageName = true, CodeFromHint = "tags" };
        Assert.Equal(["iron/IW-003: shop:/c shop:c", "iron/IW-004: shop:/d shop:d", "iron/chevalier: shop:a3", "iron/knight: shop:/a", "iron/ritter: shop:a", "iron/squire: shop:/b shop:b"], small.Groups);
    }

    [Fact]
    public void A_product_with_two_codes_is_known_by_one_and_keeps_the_other()
    {
        var small = new Small
        {
            Rows = [Row("shop:1", "Knight", "IW-001"), Row("store:1", "Ritter", "IW-901"), Row("shop:2", "Chevalier", hints: "{tags: IW-901}"), Row("shop:3", "Page", "IW-903")],
            Matches = "codeAliases: {iron/IW-901: iron/IW-001, iron/IW-902: iron/IW-002, iron/IW-903: iron/IW-003}",
        };
        small.Sources["shop"] = small.Sources["shop"] with { CodeFromHint = "tags" };
        Assert.Equal(["iron/IW-001: shop:1 shop:2 store:1", "iron/IW-003: shop:3"], small.Groups);
        Assert.Equal(["IW-901"], small["iron/IW-001"].AdditionalCodes);
        Assert.Equal(("IW-003", null), (small["iron/IW-003"].ProductCode, small["iron/IW-003"].Sku)); // nobody sells it under that one
        Assert.Equal(["{'type':'unresolved-code-alias','alias':'iron/IW-902','canonical':'iron/IW-002'}"], small.Remarks);
    }

    [Fact]
    public void A_decision_about_an_old_id_is_about_the_product_that_has_it_now()
    {
        var small = new Small
        {
            Rows = [Row("shop:1", "Knight", "IW-001", Ean(1)), Row("shop:2", "Knight", "IW-002", Ean(2)), Row("shop:3", "Knight and Horse", "IW-003", Ean(4)), Row("shop:4", "Horse", "IW-004", Ean(4)), Row("shop:5", "Page", "IW-905")],
            Matches = """
                aliases: {iron/knight: iron/IW-001, iron/new-knight: iron/IW-002, iron/both: iron/IW-003, iron/horse: iron/IW-004, iron/page: iron/IW-005}
                supersessions: {iron/knight: iron/new-knight}
                bundles: {iron/both: iron/horse}
                codeAliases: {iron/IW-905: iron/page}
                """,
        };
        Assert.Equal(["iron/IW-001: shop:1", "iron/IW-002: shop:2", "iron/IW-003: shop:3", "iron/IW-004: shop:4", "iron/IW-005: shop:5"], small.Groups);
        Assert.Equal(("iron/IW-002", "iron/IW-004", null), (small["iron/IW-001"].SupersededBy, small["iron/IW-003"].BundleOf, small["iron/IW-003"].Ean));
        Assert.Equal("IW-005", small["iron/IW-005"].ProductCode);
        Assert.Equal([$"{{'type':'bundle-shared-barcode','key':'shop:3','ean':'{Ean(4)}','bundle':'iron/IW-003','component':'iron/IW-004'}}"], small.Remarks);
    }

    [Fact]
    public void A_row_that_says_too_little_founds_no_product_unless_a_person_places_it()
    {
        var small = new Small
        {
            Rows =
            [
                Row("shop:1", "Knight", "IW-001", Ean(1)), Row("numbers:1", "Item", ean: Ean(1)), Row("numbers:2", "Item", ean: Ean(2)), Row("numbers:3", "Item", ean: Ean(3)), Row("shop:2", "骑士"), Row("shop:3", "骑士"), Row("shop:4", "骑士", "IW-004"),
                Row("shop:5", "骑士", ean: Ean(1)),
            ],
            Matches = "joins: {'numbers:3': iron/IW-001, 'shop:3': iron/IW-001}",
        };
        Assert.Equal(["iron/IW-001: numbers:1 numbers:3 shop:1 shop:3 shop:5", "iron/IW-004: shop:4"], small.Groups);
        Assert.Equal([$"{{'type':'barcode-db-unjoined','key':'numbers:2','name':'Item','ean':'{Ean(2)}'}}", "{'type':'degenerate-name','key':'shop:2','name':'骑士'}"], small.Remarks.Where(remark => !remark.Contains("ean-", StringComparison.Ordinal)).ToList());
    }

    [Fact]
    public void A_barcode_database_supports_the_product_of_its_code_or_barcode_and_joins_no_two()
    {
        var small = new Small
        {
            Rows =
            [
                Row("archive:1", "Knight", "IW-001"), Row("numbers:1", "chevalier", "IW-001", Ean(1)), Row("numbers:2", "roi", "IW-002", Ean(2)),
                Row("shop:3", "Horse", "IW-003", Ean(3)), Row("numbers:3", "cheval", "IW-001", Ean(3)),
                Row("shop:4", "Cart", ean: Ean(4)), Row("numbers:4", "chariot", "IW-004", Ean(4)), Row("numbers:5", "cheval", "IW-005", Ean(3)),
            ],
        };
        Assert.Equal(["iron/IW-001: archive:1 numbers:1", "iron/IW-003: shop:3", "iron/cart: numbers:4 shop:4"], small.Groups);
        var knight = small["iron/IW-001"];
        Assert.Equal(("Knight", Ean(1), EanConfidence.Provisional, Status.SuspectedDiscontinued), (knight.Name, knight.Ean, knight.EanConfidence, knight.Status));
        foreach (var key in (string[])["numbers:2", "numbers:3", "numbers:5"])
            Assert.Contains(small.Remarks, remark => remark.StartsWith($"{{'type':'barcode-db-unjoined','key':'{key}'", StringComparison.Ordinal));
        Assert.Equal(3, small.Remarks.Count);
    }

    [Fact]
    public void A_bundle_leaves_the_barcode_of_its_component_alone()
    {
        var small = new Small
        {
            Rows =
            [
                Row("maker:1", "Knight", "IW-001", Ean(1)), Row("maker:2", "Knight and Horse", "IW-002", Ean(1)), Row("shop:/old", "Knight and Horse", "7", Ean(1)), Row("shop:new", "Knight and Horse", "7", hints: "{tags: IW-002}"),
                Row("store:1", "Knight and Horse", "IW-002", Ean(2)), Row("shop:other", "Banner", "8", Ean(3), hints: "{tags: IW-001}"),
                Row("maker:6", "Horn", "IW-006", Ean(6)), Row("shop:5", "Horn and Banner", "9", Ean(6), hints: "{tags: IW-005}"), // nobody states a barcode of the bundle, or here of its component
                Row("maker:7", "Page and Mule", "IW-007", Ean(7)), Row("shop:8", "Mule", "10", Ean(7), hints: "{tags: IW-008}"),
            ],
            Matches = "bundles: {iron/IW-002: iron/IW-001, iron/IW-003: iron/IW-004, iron/IW-005: iron/IW-006, iron/IW-007: iron/IW-008}",
        };
        small.Sources["shop"] = small.Sources["shop"] with { SkuIsListingId = true, CodeFromHint = "tags" };
        Assert.Equal(
        [
            "iron/IW-001: maker:1", "iron/IW-002: maker:2 shop:/old shop:new store:1", "iron/IW-005: shop:5", "iron/IW-006: maker:6", "iron/IW-007: maker:7", "iron/IW-008: shop:8", "iron/banner: shop:other",
        ], small.Groups);
        Assert.Equal(("iron/IW-001", Ean(2)), (small["iron/IW-002"].BundleOf, small["iron/IW-002"].Ean));
        Assert.Equal(
        [
            $"{{'type':'bundle-shared-barcode','key':'maker:2','ean':'{Ean(1)}','bundle':'iron/IW-002','component':'iron/IW-001'}}",
            $"{{'type':'bundle-shared-barcode','key':'maker:7','ean':'{Ean(7)}','bundle':'iron/IW-007','component':'iron/IW-008'}}",
            $"{{'type':'bundle-shared-barcode','key':'shop:/old','ean':'{Ean(1)}','bundle':'iron/IW-002','component':'iron/IW-001'}}",
            $"{{'type':'bundle-shared-barcode','key':'shop:5','ean':'{Ean(6)}','bundle':'iron/IW-005','component':'iron/IW-006'}}",
            "{'type':'unresolved-bundle','bundle':'iron/IW-003','component':'iron/IW-004','missing':['iron/IW-003','iron/IW-004']}",
        ], small.Remarks);
    }

    [Fact]
    public void On_a_page_with_several_codes_a_row_without_one_is_not_the_bundle()
    {
        var small = new Small
        {
            Rows = [Row("maker:1", "Knight", "IW-001", Ean(1)), Row("shop:/a", "Ritter", "7", Ean(1)), Row("shop:/b", "Knight and Horse", "7", Ean(2)), Row("shop:/c", "Horse", "7", Ean(3))],
            Matches = "bundles: {iron/IW-002: iron/IW-001}\nreassignCodes: {'shop:/b': IW-002, 'shop:/c': IW-003}",
        };
        small.Sources["shop"] = small.Sources["shop"] with { SkuIsListingId = true };
        Assert.Equal(["iron/IW-001: maker:1 shop:/a", "iron/IW-002: shop:/b", "iron/IW-003: shop:/c"], small.Groups);
        Assert.DoesNotContain(small.Remarks, remark => remark.Contains("bundle-shared-barcode", StringComparison.Ordinal));
    }

    [Fact]
    public void A_makers_page_shows_the_releases_of_a_product()
    {
        // The barcodes of a rise with time, and the page listed the oldest again. b has none but the days. c sells two variants
        // at once. Only shops have the barcodes of d. One of e is not of those that rise, and in f a product has two of them. The
        // tree is another maker's, and store's keys are no pages.
        var small = Paged("reassignCodes: {'maker:a-OAK-1': OAK-1}",
        [
            Row("maker:a-IW-001", "Knight", "IW-001", Ean(3), seen: "2020-01-01/2020-02-01"), Row("maker:a-IW-002", "Knight", "IW-002", Ean(1), seen: "2020-05-01/2020-06-01"), Row("shop:a", "Knight", "IW-001", Ean(9)),
            Row("maker:long-b-IW-003", "Squire", "IW-003", seen: "2020-03-01/2020-04-01"), Row("maker:long-b-IW-004", "Squire", "IW-004", seen: "2020-01-01/2020-02-01"), Row("maker:long-b-IW-005", "Squire", "IW-005", seen: "2020-02-01/2020-03-01"),
            Row("maker:c-IW-006", "Page", "IW-006", Ean(6)), Row("maker:c-IW-007", "Page", "IW-007", Ean(7)),
            Row("maker:d-IW-008", "Horse", "IW-008", seen: "2020-01-01/2020-02-01"), Row("maker:d-IW-009", "Horse", "IW-009", seen: "2020-03-01/2020-04-01"), Row("shop:8", "Horse", "IW-008", Ean(11)), Row("shop:9", "Horse", "IW-009", Ean(10)),
            Row("maker:long-e-IW-010", "Mule", "IW-010", "5011990119424", seen: "2020-03-01/2020-04-01"), Row("maker:long-e-IW-011", "Mule", "IW-011", Ean(12), seen: "2020-01-01/2020-02-01"),
            Row("maker:f-IW-012", "Ox", "IW-012", Ean(20), seen: "2020-03-01/2020-04-01"), Row("maker:f", "Ox", "IW-012", Ean(15)), Row("maker:f-IW-013", "Ox", "IW-013", Ean(17), seen: "2020-01-01/2020-02-01"),
            Row("maker:a-OAK-1", "Tree", "OAK-1", maker: "oak", seen: "2020-07-01/2020-08-01"),
            Row("store:g-IW-014", "Cow", "IW-014", seen: "2020-01-01/2020-02-01"), Row("store:g-IW-015", "Cow", "IW-015", seen: "2020-03-01/2020-04-01"),
        ]);
        Assert.Equal(["IW-002>IW-001", "IW-004>IW-005", "IW-005>IW-003", "IW-009>IW-008", "IW-011>IW-010", "IW-013>IW-012"], Links(small));
        Assert.Equal(["iron/IW-004"], small["iron/IW-005"].Supersedes);
    }

    [Theory]
    [InlineData("2020-01-01/2020-06-01")] // listed on the day of the first
    [InlineData("2020-02-01/2020-06-01")] // the days contradict the barcodes
    public void Releases_that_no_sign_puts_in_order_are_for_a_person(string seen)
    {
        var small = Paged(
            Row("maker:a-IW-001", "Knight", "IW-001", Ean(2), seen: "2020-01-01/2020-02-01"), Row("maker:a-IW-002", "Knight", "IW-002", Ean(1), seen: "2020-02-15/2020-03-01"), Row("maker:a-IW-003", "Knight", "IW-003", seen: seen));
        Assert.Empty(Links(small));
        Assert.Equal(["{'type':'unordered-releases','page':'maker:a','codes':['IW-001','IW-002','IW-003'],'keys':['maker:a-IW-001','maker:a-IW-002','maker:a-IW-003']}"], small.Remarks);
    }

    [Fact]
    public void A_page_adds_to_what_people_declared_and_closes_no_circle()
    {
        Observation[] rows =
        [
            Row("maker:a-IW-001", "Knight", "IW-001", Ean(1), seen: "2020-01-01/2020-02-01"), Row("maker:a-IW-002", "Knight", "IW-002", Ean(2), seen: "2020-02-01/2020-03-01"),
            Row("maker:a-IW-003", "Knight", "IW-003", Ean(3), seen: "2020-03-01/2020-04-01"), Row("shop:4", "Knight", "IW-004"),
        ];
        Assert.Equal(["IW-001>IW-004", "IW-002>IW-003"], Links(Paged("supersessions: {iron/IW-001: iron/IW-004}", rows)));
        Assert.Equal(["IW-001>IW-002", "IW-003>IW-001"], Links(Paged("supersessions: {iron/IW-003: iron/IW-001}", rows)));
        Assert.Equal(["IW-002>IW-003"], Links(Paged("rejectSupersessions: [iron/IW-001]", rows)));
    }

    [Fact]
    public void A_shop_that_kept_the_old_number_is_placed_by_the_barcode()
    {
        var small = new Small
        {
            Rows =
            [
                Row("maker:1", "Knight", "IW-001", Ean(1)), Row("maker:2", "Knight", ean: Ean(2)), Row("shop:1", "Ritter", "IW-001", Ean(2)), Row("shop:2", "Ritter", "IW-002", Ean(1)), Row("shop:3", "Ritter", "IW-001", Ean(3)),
                Row("maker:3", "Page", "IW-003", Ean(4)), Row("maker:4", "Page", "IW-004", Ean(4)), Row("shop:4", "Page", "IW-004", Ean(4)), // the maker has this one for both
            ],
            Matches = "supersessions: {iron/IW-001: iron/IW-002, iron/IW-003: iron/IW-004, iron/IW-008: iron/IW-009}\nreassignCodes: {'maker:2': IW-002}",
        };
        Assert.Equal(["iron/IW-001: maker:1 shop:2 shop:3", "iron/IW-002: maker:2 shop:1", "iron/IW-003: maker:3", "iron/IW-004: maker:4 shop:4"], small.Groups);
        Assert.Null(small["iron/IW-002"].Sku); // the shop's number is still that of the other
        Assert.Equal(
        [
            "{'type':'supersession-blocked-merge','retired':'iron/IW-003','surviving':'iron/IW-004','keys':['maker:3','maker:4','shop:4']}",
            $"{{'type':'supersession-stale-code','key':'shop:1','ean':'{Ean(2)}','listed_code':'IW-001','barcode_code':'IW-002','manufacturer':'iron'}}",
            $"{{'type':'supersession-stale-code','key':'shop:2','ean':'{Ean(1)}','listed_code':'IW-002','barcode_code':'IW-001','manufacturer':'iron'}}",
            "{'type':'unresolved-supersession','retired':'iron/IW-008','surviving':'iron/IW-009','missing':['iron/IW-008','iron/IW-009']}",
        ], small.Remarks.Where(remark => !remark.StartsWith("{'type':'ean-", StringComparison.Ordinal)).ToList());
    }

    [Fact]
    public void A_barcode_in_the_middle_of_a_line_corrects_the_number_before_it()
    {
        var small = new Small
        {
            Rows = [Row("maker:2", "Knight", "IW-002", Ean(2)), Row("shop:1", "Knight", "IW-001", Ean(2)), Row("shop:3", "Knight", "IW-003", Ean(2)), Row("store:3", "Knight", "IW-003", Ean(3))],
            Matches = "supersessions: {iron/IW-002: iron/IW-003, iron/IW-001: iron/IW-002}",
        };
        Assert.Equal(["iron/IW-002: maker:2 shop:1", "iron/IW-003: shop:3 store:3"], small.Groups);
        Assert.Contains("{'type':'supersession-blocked-merge','retired':'iron/IW-002','surviving':'iron/IW-003','keys':['maker:2','shop:3']}", small.Remarks, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("supersessions: {iron/IW-001: iron/IW-002}")]
    [InlineData("bundles: {iron/IW-001: iron/IW-002}")]
    public void A_product_and_its_successor_or_bundle_stay_two_whatever_leads_from_one_to_the_other(string matches)
    {
        var small = new Small
        {
            Rows = [Row("shop:1", "Knight", "IW-001", Ean(1)), Row("shop:2", "Knight", "IW-003", Ean(1)), Row("shop:3", "Knight", "IW-003", Ean(2)), Row("store:1", "Knight", "IW-002", Ean(2))],
            Matches = matches,
        };
        Assert.Equal(["iron/IW-001: shop:1 shop:2 shop:3", "iron/IW-002: store:1"], small.Groups);
        Assert.Equal("{'type':'supersession-blocked-merge','retired':'iron/IW-001','surviving':'iron/IW-002','keys':['shop:3','store:1']}", small.Remarks[^1]);
    }

    [Fact]
    public void Several_codes_in_one_product_are_reported_but_not_two_spellings_of_one()
    {
        var small = new Small { Rows = [Row("shop:1", "Knight", "IW-001", Ean(1)), Row("shop:2", "Knight", ean: Ean(1)), Row("shop:3", "Page", "IW-003", Ean(3)), Row("shop:4", "Page", "IW-004", Ean(3))], Matches = "reassignCodes: {'shop:2': iw001a}" };
        Assert.Equal(["iron/IW-001: shop:1 shop:2", "iron/IW-003: shop:3 shop:4"], small.Groups);
        Assert.Equal(["{'type':'multi-code-entity','manufacturer':'iron','codes':['IW-003','IW-004'],'keys':['shop:3','shop:4']}"], small.Remarks);
    }

    [Fact]
    public void Rows_with_one_page_number_are_one_page_unless_their_barcodes_say_otherwise()
    {
        var small = new Small
        {
            Rows =
            [
                Row("shop:/a", "Knight", "7"), Row("shop:a", "Ritter", "7", Ean(1)), Row("shop:/b", "Squire", "8", Ean(2)), Row("shop:b", "Knappe", "8", Ean(3)), Row("shop:b2", "Squires", "8"),
                Row("shop:/c", "Page", "9", Ean(4)), Row("shop:c", "Page", "9", Ean(5)), Row("maker:4", "Page", "IW-004", Ean(4)), Row("maker:5", "Page", "IW-005", Ean(5)), Row("store:x", "Other", "7"),
                Row("shop:d", "Banner", "IW-004"), // the number of a page, however much it looks like a code
                Row("shop:/e", "Ox", "10", Ean(5)), Row("shop:e", "Ox", "10", Ean(6)), Row("maker:6", "Ox", "IW-006", Ean(6)), // two products, and no releases
                Row("shop:/f", "Cow", "11", Ean(4)), Row("shop:f", "Cow", "11", Ean(7)), // a release, and who knows what
            ],
            Matches = "supersessions: {iron/IW-004: iron/IW-005}",
        };
        small.Sources["shop"] = small.Sources["shop"] with { SkuIsListingId = true };
        Assert.Equal(["iron/IW-004: maker:4 shop:/c shop:/f", "iron/IW-005: maker:5 shop:/e shop:c", "iron/IW-006: maker:6 shop:e", "iron/banner: shop:d", "iron/cow: shop:f", "iron/knappe: shop:b", "iron/knight: shop:/a shop:a", "iron/other: store:x", "iron/squire: shop:/b", "iron/squires: shop:b2"], small.Groups);
        Assert.Equal(
        [
            $"{{'type':'listing-recoded','source':'shop','sku':'9','keys':['shop:/c','shop:c'],'eans':['{Ean(4)}','{Ean(5)}']}}",
            $"{{'type':'sku-group-ean-conflict','source':'shop','sku':'10','keys':['shop:/e','shop:e'],'eans':['{Ean(5)}','{Ean(6)}']}}",
            $"{{'type':'sku-group-ean-conflict','source':'shop','sku':'11','keys':['shop:/f','shop:f'],'eans':['{Ean(4)}','{Ean(7)}']}}",
            $"{{'type':'sku-group-ean-conflict','source':'shop','sku':'8','keys':['shop:/b','shop:b','shop:b2'],'eans':['{Ean(2)}','{Ean(3)}']}}",
        ], small.Remarks);
    }

    [Fact]
    public void A_person_places_rows_and_no_name_moves_them_again()
    {
        var small = new Small
        {
            Rows =
            [
                Row("shop:1", "Knight"), Row("shop:2", "Ritter", ean: Ean(1)), Row("shop:3", "Chevalier"), Row("shop:4", "Page", "IW-004"), Row("shop:5", "Horse", "IW-005"), Row("shop:6", "Mule", "IW-006"),
                Row("archive:1", "Old Knight", "IW-001"), Row("person:8", "Esquire"), Row("shop:8", "Page"),
                Row("shop:10", "Ox", "IW-010"), Row("shop:11", "Oxen", "IW-011"), Row("shop:12", "Ox"), // two codes that a person put together, and a decision without effect
                Row("shop:20", "Cart", ean: Ean(20)), Row("shop:21", "Wagon"), // the cart is another product by then
            ],
            Matches = """
                joins: {'shop:1': iron/old, 'shop:3': iron/ritter, 'shop:4': iron/IW-009, 'shop:5': iron/IW-006, 'shop:7': iron/IW-001, 'shop:8': iron/esquire,
                  'shop:11': iron/IW-010, 'shop:12': iron/IW-099, 'shop:20': iron/IW-006, 'shop:21': iron/cart}
                aliases: {iron/old: iron/IW-001}
                supersessions: {iron/IW-005: iron/IW-006}
                """,
        };
        Assert.Equal(["iron/IW-001: archive:1 shop:1", "iron/IW-004: shop:4", "iron/IW-005: shop:5", "iron/IW-006: shop:20 shop:6", "iron/IW-010: shop:10 shop:11 shop:12", "iron/esquire: person:8 shop:8", "iron/ritter: shop:2 shop:3", "iron/wagon: shop:21"], small.Groups);
        Assert.Equal(
        [
            "{'type':'unresolved-forced-join','key':'shop:12','target':'iron/IW-099'}", "{'type':'unresolved-forced-join','key':'shop:21','target':'iron/cart'}",
            "{'type':'unresolved-forced-join','key':'shop:4','target':'iron/IW-009'}", "{'type':'unresolved-forced-join','key':'shop:5','target':'iron/IW-006'}",
        ], small.Remarks);

        // The id that the name gives is an old one.
        var renamed = new Small { Rows = [Row("shop:1", "Knight"), Row("shop:9", "Beta"), Row("person:1", "Alpha")], Matches = "joins: {'shop:1': iron/IW-001, 'shop:9': iron/alpha}\naliases: {iron/alpha: iron/IW-001}" };
        Assert.Equal(["iron/IW-001: person:1 shop:1 shop:9"], renamed.Groups);
    }

    [Theory]
    [InlineData("2020-01-15", "IW-001")] // the old one: the new was not out when the row was last seen
    [InlineData("2020-03-01", null)] // the first day of the new one
    public void A_row_with_a_name_alone_is_the_one_product_of_that_name(string lastSeen, string? code)
    {
        Observation[] rows =
        [
            Row("maker:1", "Knight", "IW-001", seen: "2020-01-01/2020-02-01"), Row("maker:2", "Knight", "IW-002", seen: "2020-03-01/2020-12-01"), Row("shop:1", "KNIGHT!", seen: $"2020-01-10/{lastSeen}"),
            Row("maker:3", "Squire", "IW-003"), Row("shop:2", "Squire"), Row("shop:3", "Squire", maker: "oak"),
            Row("store:2", "Knight", "IW-002", seen: "2020-06-01/2020-12-01"), Row("store:3", "Knappe", "IW-003"), Row("shop:5", "Knappe"),
        ];
        var small = new Small { Rows = rows, Matches = "supersessions: {iron/IW-001: iron/IW-002}" };
        Assert.Equal(code ?? "none", small.Products.Single(product => product.Evidence.Contains("shop:1", StringComparer.Ordinal)).ProductCode ?? "none");
        Assert.Equal(["maker:3", "shop:2", "shop:5", "store:3"], small["iron/IW-003"].Evidence);
        Assert.Equal(code is null ? ["{'type':'ambiguous-join','name':'KNIGHT!','keys':['shop:1'],'candidates':['iron/IW-001','iron/IW-002']}"] : [], small.Remarks);

        // Two products that are no releases of each other: the day says nothing.
        Assert.Contains("ambiguous-join", new Small { Rows = rows }.Remarks.Single(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Squire", "Squire", true)]
    [InlineData("War: Squire", "Squire", true)] // one shop writes the game before the name
    [InlineData("Squire", "War: Squire", true)]
    [InlineData("Ironworks War Squire", "War - Squire", true)] // or the maker as well
    [InlineData("War: Squire", "Other: Squire", false)]
    [InlineData("Squire of War", "Squire", false)]
    public void The_game_and_the_maker_before_a_name_are_no_part_of_it(string name, string coded, bool isOne)
        => Assert.Equal(isOne ? 1 : 2, new Small { Rows = [Row("maker:1", coded, "IW-001"), Row("shop:1", name)] }.Products.Count);

    [Fact]
    public void Of_two_products_a_row_is_the_one_that_is_written_alike()
    {
        var small = new Small { Rows = [Row("maker:1", "War: Dice", "IW-001"), Row("maker:2", "Other: Dice", "IW-002"), Row("maker:3", "Dice", "IW-003"), Row("shop:1", "Other: Dice"), Row("shop:2", "Dice")] };
        Assert.Equal(["iron/IW-001: maker:1", "iron/IW-002: maker:2 shop:1", "iron/IW-003: maker:3 shop:2"], small.Groups);
        Assert.Empty(small.Remarks);
    }

    [Fact]
    public void A_row_with_a_barcode_joins_by_name_only_what_has_none()
    {
        var small = new Small
        {
            Rows =
            [
                Row("maker:1", "Knight", "IW-001"), Row("shop:1", "Knight", ean: Ean(1)), Row("store:1", "Knight", ean: Ean(1)),
                Row("maker:2", "Squire", "IW-002", ean: Ean(2)), Row("shop:2", "Squire", ean: Ean(3)), // another release
                Row("maker:3", "Page", "IW-003"), Row("shop:3", "Page", ean: Ean(4)), Row("store:3", "War: Page", ean: Ean(5)), // which of the two is it?
            ],
        };
        Assert.Equal(["iron/IW-001: maker:1 shop:1 store:1", "iron/IW-002: maker:2", "iron/IW-003: maker:3", "iron/page: shop:3", "iron/squire: shop:2", "iron/war-page: store:3"], small.Groups);
        Assert.Equal(Ean(1), small["iron/IW-001"].Ean);
    }

    [Fact]
    public void A_page_without_a_code_goes_by_all_its_names_and_days()
    {
        var small = new Small
        {
            Rows =
            [
                Row("maker:1", "Knight", "IW-001", seen: "2020-01-01/2020-02-01"), Row("maker:2", "Knight", "IW-002", seen: "2020-03-01/2020-12-01"), Row("maker:3", "Squire", "IW-003"),
                Row("shop:/a", "Knight", "7", seen: "2020-01-10/2020-01-15"), Row("shop:a", "Knight", "7", seen: "2020-01-10/2020-04-01"), // it was there with both
                Row("shop:/b", "Squire", "8"), Row("shop:b", "Esquire", "8"), Row("shop:c", "Esquire"), // whose name came to the squire only now
            ],
            Matches = "supersessions: {iron/IW-001: iron/IW-002}",
        };
        small.Sources["shop"] = small.Sources["shop"] with { SkuIsListingId = true };
        Assert.Equal(["iron/IW-001: maker:1", "iron/IW-002: maker:2", "iron/IW-003: maker:3 shop:/b shop:b", "iron/esquire: shop:c", "iron/knight: shop:/a shop:a"], small.Groups);
        Assert.Equal(["{'type':'ambiguous-join','name':'Knight','keys':['shop:/a','shop:a'],'candidates':['iron/IW-001','iron/IW-002']}"], small.Remarks);
    }

    [Fact]
    public void Supersessions_that_lead_in_a_circle_are_an_error()
    {
        var circle = Assert.Throws<DataException>(() => new Small { Rows = [Row("shop:1", "Knight")], Matches = "supersessions: {iron/a: iron/b, iron/b: iron/old, iron/c: iron/a}\naliases: {iron/old: iron/b}" }.Products);
        Assert.Contains("data/catalog/matches.yaml: supersessions", circle.Message, StringComparison.Ordinal);
    }

    private static Small Paged(params Observation[] rows) => Paged("", rows);

    private static Small Paged(string matches, Observation[] rows)
    {
        var small = new Small { Rows = rows, Matches = matches, Iron = "barcodesRise: '990'" };
        small.Sources["maker"] = small.Sources["maker"] with { IdOutlivesCode = true };
        return small;
    }

    private static List<string> Links(Small small) => [.. small.Products.Where(product => product.SupersededBy is not null).Select(product => $"{product.ProductCode}>{product.SupersededBy!["iron/".Length..]}")];
}
