using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints.Tests;

/// <summary>How a maker's code finds the barcodes that others state for it.</summary>
public class CodeBarcodesTests
{
    private static HarvestFile Read(string barcodes, string archive, string stores = "", string products = "", string? block = null) => SmallHarvest.Read("acme", $$"""
        barcodeBlock: {{block}}
        harvest:
          barcodes: { {{barcodes}} }
        archive: [{{archive}}]
        stores: [{{stores}}]
        products: [{{products}}]
        """);

    private static string Item(string sku, string ean, string store = "one") => $"{{sku: {sku}, ean: '{ean}', name: a paint, url: 'https://{store}/{sku}', store: {store}}}";

    private const string Begins = "article: '(?:X-)?(A.*)', begin: 506084";

    [Fact]
    public void A_barcode_of_the_makers_own_numbers_is_believed()
    {
        var paint = Read(Begins, "{name: Black, set: Colors, code: A-1}", Item("X-A1", "5060843100102")).Enrich["Black|Colors"];
        Assert.Equal(("5060843100102", "https://one/X-A1", "one"), (paint.Ean, paint.SourceUrl, paint.Source));
    }

    [Theory]
    [InlineData("12345678905", "0012345678905", null)]
    [InlineData("12345678904", null, "rejected barcode 0012345678904")]
    [InlineData("22345678902", null, "rejected barcode 22345678902")]
    public void A_barcode_of_the_maker_gets_back_the_zero_that_a_spreadsheet_dropped(string printed, string? barcode, string? reason)
    {
        var harvest = Read("article: '(A.*)', begin: '0012345'", "{name: Black, set: Colors, code: A1}", Item("A1", printed));
        Assert.Equal((barcode, reason), (harvest.Enrich.GetValueOrDefault("Black|Colors")?.Ean, harvest.Candidates.SingleOrDefault()?.Reason));
    }

    [Fact]
    public void A_shop_that_says_what_the_makers_list_says_adds_nothing_to_it()
    {
        string List(string barcode) => $"[]\nlist: {{source: the-list, lists: [{{title: List, url: 'https://list', read: 2026-12-01}}], ranges: [{{set: Colors, paints: {{A1: {{name: Black{barcode}}}}}}}]}}\nstores: [{Item("A1", "5060843100102")}";
        HarvestFile Of(string barcode) => SmallHarvest.Read("acme", $"harvest: {{barcodes: {{{Begins}}}}}\narchive: [{{name: Black, set: Colors, code: A1}}]\nrows: {{}}\nproducts: {List(barcode)}]");
        Assert.True(Assert.Single(Of(", barcode: '5060843100102'").Additions).IsAsListed);
        Assert.False(Assert.Single(Of("").Additions).IsAsListed);
    }

    [Fact]
    public void Another_barcode_needs_two_shops_and_so_does_any_where_the_makers_numbers_are_not_known()
    {
        Assert.Equal("rejected barcode 4012345678901", Assert.Single(Read(Begins, "{name: Black, set: Colors, code: A1}", Item("A1", "4012345678901")).Candidates).Reason);
        Assert.Equal("4012345678901", Read(Begins, "{name: Black, set: Colors, code: A1}", $"{Item("A1", "4012345678901")}, {Item("A1", "4012345678901", "two")}").Enrich["Black|Colors"].Ean);
        Assert.Empty(Read(Begins, "{name: Black, set: Colors, code: A1}", $"{Item("A1", "4012345678901")}, {Item("A1", "4012345678901")}").Enrich);
        Assert.Empty(Read("article: '(A.*)'", "{name: Black, set: Colors, code: A1}", Item("A1", "4012345678901")).Enrich);
    }

    [Theory]
    [InlineData("A1", "5060843100101", "rejected barcode 5060843100101")]
    [InlineData("A7", "5060843100102", "no paint of the catalog has this code")]
    public void A_barcode_with_a_fault_or_without_a_paint_is_told(string sku, string ean, string reason) =>
        Assert.Equal(reason, Assert.Single(Read(Begins, "{name: Black, set: Colors, code: A1}", Item(sku, ean)).Candidates).Reason);

    [Fact]
    public void A_barcode_that_two_paints_get_is_of_neither_unless_one_is_published_with_it()
    {
        const string White = "{name: White, set: Colors, code: A2}";
        var both = $"{Item("A1", "5060843100102")}, {Item("A2", "5060843100102")}";
        var harvest = Read(Begins, $"{{name: Black, set: Colors, code: A1}}, {White}", both);
        Assert.Empty(harvest.Enrich);
        Assert.Equal(["rejected barcode 5060843100102: A1 has it too", "rejected barcode 5060843100102: A2 has it too"], harvest.Candidates.Select(row => row.Reason).ToList());

        const string Published = "{name: Black, set: Colors, code: A1, ean: '5060843100102'}";
        Assert.Equal(["Black|Colors"], Read(Begins, $"{Published}, {White}", both).Enrich.Keys.ToList());
        Assert.Empty(Read(Begins, $"{Published}, {White}", Item("A2", "5060843100102")).Enrich);
    }

    [Fact]
    public void A_number_that_ranges_share_is_told_apart_by_the_item_number()
    {
        var harvest = SmallHarvest.Read("acme", $$"""
            harvest:
              ranges: [{set: Tins}]
              barcodes: {article: '(A.*)', begin: 506084}
            upstream: [Sprays]
            list: {source: acme-list, lists: [{title: List, url: 'https://list', read: 2026-12-01}], ranges: [{set: Tins, paints: {AA0360: {name: Black, number: '33'} } }] }
            archive: [{name: Black, set: Tins, code: '33', items: [AA0360]}, {name: Matt Black, set: Sprays, code: '33', items: [AD0033]}]
            stores: [{{Item("AD0033", "5060843100102")}}, {{Item("AA0360", "5060843100119")}}]
            """);
        Assert.Equal("5060843100102", harvest.Enrich["Matt Black|Sprays"].Ean);
        Assert.Equal(["AA0360 5060843100119"], harvest.Additions.Select(paint => $"{paint.ItemNumber} {paint.Ean}").ToList());
    }

    [Fact]
    public void Shops_can_agree_and_may_leave_out_the_first_zero()
    {
        var harvest = Read("article: '(A.*)', begin: 0850", "{name: Black, set: Colors, code: A1}", $"{Item("A1", "850052885076")}, {Item("A1", "850052885076", "two")}");
        Assert.Equal(("0850052885076", 0, 0), (harvest.Enrich["Black|Colors"].Ean, harvest.Enrich["Black|Colors"].AdditionalEans.Count, harvest.Candidates.Count));
    }

    [Theory]
    [InlineData("10", "10", null)]
    [InlineData("17", "10", "rejected barcode 5060843100102: it is of 17 ml, and the paint has 10")]
    [InlineData("null", "10", null)]
    [InlineData("17", "null", null)]
    public void A_barcode_of_another_size_is_refused(string stated, string own, string? reason)
    {
        var harvest = Read(Begins, $"{{name: Black, set: Colors, code: A1, volumeMl: {own}}}", Item("A1", "5060843100102").Replace("}", $", volumeMl: {stated}}}", StringComparison.Ordinal));
        Assert.Equal(reason, harvest.Candidates.SingleOrDefault()?.Reason);
        Assert.Equal(reason is null, harvest.Enrich.ContainsKey("Black|Colors"));
    }

    [Fact]
    public void Of_two_sizes_the_paint_gets_the_barcode_of_its_own()
    {
        var both = $"{Item("A1", "5060843100102").Replace("}", ", volumeMl: 17}", StringComparison.Ordinal)}, {Item("A1", "5060843100119").Replace("}", ", volumeMl: 10}", StringComparison.Ordinal)}";
        var paint = Read(Begins, "{name: Black, set: Colors, code: A1, volumeMl: 10}", both).Enrich["Black|Colors"];
        Assert.Equal(("5060843100119", 0), (paint.Ean, paint.AdditionalEans.Count));
    }

    [Fact]
    public void The_published_barcode_makes_room_when_a_shop_says_it_is_of_another_size()
    {
        var both = $"{Item("A1", "5060843100102").Replace("}", ", volumeMl: 17}", StringComparison.Ordinal)}, {Item("A1", "5060843100119").Replace("}", ", volumeMl: 10}", StringComparison.Ordinal)}";
        Assert.Equal("5060843100102", Read(Begins, "{name: Black, set: Colors, code: A1, volumeMl: 17, ean: '5060843100119'}", both).Enrich["Black|Colors"].Ean);
    }

    [Theory]
    [InlineData("{name: Sky (Early), set: Colors, code: A1}", true)]
    [InlineData("{name: Sky Early FS 15102, set: Colors, code: A1}", true)]
    [InlineData("{name: Sky Early FS 15102, set: Colors, code: A1}, {name: Sky Early, set: Old Colors, code: A9, status: discontinued}", false)]
    [InlineData("{name: Sky Early, set: Colors, code: A1, status: discontinued}", false)]
    [InlineData("{name: Sky Early, set: Colors, code: A1}, {name: Sky Early, set: Old Colors, code: A9, status: discontinued}", false)]
    [InlineData("{name: Sky, set: Colors, code: A1}", false)]
    public void A_name_says_which_paint_only_when_one_that_is_sold_has_it_alone(string archive, bool isFound)
    {
        var harvest = Read("named: '(.+?)(?: FS [0-9]+)?', begin: 506084", archive, "{sku: '6084310010', ean: '5060843100102', name: sky early, url: 'https://one/sky', store: one}");
        Assert.Equal(isFound ? ["5060843100102"] : [], harvest.Enrich.Values.Select(paint => paint.Ean).ToList());
        Assert.Equal(isFound ? [] : ["no paint that is sold has this name alone"], harvest.Candidates.Select(row => row.Reason).ToList());
    }

    [Fact]
    public void An_article_of_another_brand_is_passed_over() =>
        Assert.Empty(Read(Begins, "{name: Black, set: Colors, code: A1}", Item("B1", "5060843100102")).Candidates);

    [Fact]
    public void The_published_barcode_stays_the_first()
    {
        var both = $"{Item("A1", "5060843100102")}, {Item("A1", "5060843100119")}";
        Assert.Equal(("5060843100119", "5060843100102"), Eans(Read(Begins, "{name: Black, set: Colors, code: A1, ean: '5060843100119'}", both)));
        Assert.Equal((null, "5060843100102"), Eans(Read(Begins, "{name: Black, set: Colors, code: A1, ean: '5060843100119'}", Item("A1", "5060843100102"))));

        static (string?, string) Eans(HarvestFile harvest) => (harvest.Enrich["Black|Colors"].Ean, Assert.Single(harvest.Enrich["Black|Colors"].AdditionalEans));
    }

    [Fact]
    public void A_code_that_two_paints_have_means_the_one_that_no_other_replaced()
    {
        var harvest = Read(Begins, "{name: New, set: Colors, code: A1}, {name: Old, set: Colors, code: A1, supersededBy: acme/New}", Item("A1", "5060843100102"));
        Assert.Equal(["New|Colors"], harvest.Enrich.Keys.ToList());
    }

    [Fact]
    public void Where_the_barcode_holds_the_code_no_other_is_believed()
    {
        var harvest = Read("article: '(\\d+)'", block: "'5060843'", archive: "{name: Black, set: Colors, code: '9001'}, {name: White, set: Colors, code: '10010'}", stores: $"{Item("10010", "5060843100102")}, {Item("9001", "5060843100119")}");
        Assert.Equal(("5060843100102", null, "one"), (harvest.Enrich["White|Colors"].Ean, harvest.Enrich["White|Colors"].EanFrom, harvest.Enrich["White|Colors"].Source));
        Assert.Equal(["White|Colors"], harvest.Enrich.Keys.ToList());
        Assert.Equal("rejected barcode 5060843100119", Assert.Single(harvest.Candidates).Reason);
    }

    [Fact]
    public void Shops_leave_out_letters_of_a_code() =>
        Assert.Equal(["Sepia|Oils"], Read("article: '(ABT.+)', begin: 506084", "{name: Sepia, set: Oils, code: AKABT002}", Item("ABT002", "5060843100102")).Enrich.Keys.ToList());

    [Fact]
    public void Shops_write_a_number_with_more_zeros_or_fewer()
    {
        Assert.Equal(["Black|Enamels"], Read("article: '(.+)', begin: 506084", "{name: Black, set: Enamels, code: Ge-02}", Item("GE002", "5060843100102")).Enrich.Keys.ToList());
        Assert.Equal(["Red|Colors"], Of("N57"));
        Assert.Equal(["Blue|Colors"], Of("N057"));

        static List<string> Of(string sku) =>
            Read("article: 'N(.+)', begin: 506084", "{name: Red, set: Colors, code: '57'}, {name: Blue, set: Colors, code: '057'}", Item(sku, "5060843100102")).Enrich.Keys.ToList();
    }

    [Fact]
    public void A_product_of_the_same_code_and_name_gives_its_barcodes()
    {
        var harvest = Read("ofProducts: true", "{name: Ochre Yellow, set: Colors, code: A1}", products: "{name: OCHER, code: A1, ean: '5060843100102', additionalEans: ['5060843100119', '5060843100000']}, {name: Ochre, maker: other, code: A1, ean: '5060843100126'}");
        var paint = harvest.Enrich["Ochre Yellow|Colors"];
        Assert.Equal(("5060843100102", "acme/OCHER", "https://product"), (paint.Ean, paint.EanFrom, paint.SourceUrl));
        Assert.Equal(["5060843100119"], paint.AdditionalEans);
    }

    [Fact]
    public void Shops_add_to_the_barcodes_of_the_product()
    {
        var harvest = Read(Begins + ", ofProducts: true", "{name: Black, set: Colors, code: A1}", Item("A1", "5060843100126"), "{name: Black, code: A1, ean: '5060843100102', additionalEans: ['5060843100119']}");
        Assert.Equal("5060843100102", harvest.Enrich["Black|Colors"].Ean);
        Assert.Equal<IEnumerable<string>>(["5060843100119", "5060843100126"], harvest.Enrich["Black|Colors"].AdditionalEans);
    }

    [Theory]
    [InlineData("Grey", "GRAY PAINT", true)]
    [InlineData("Viscera Red", "Visceral", true)]
    [InlineData("Black", "White", false)]
    [InlineData("Brown", "Bronze", false)]
    [InlineData("Skin of Orcs", "Blood of Elves", false)]
    [InlineData("FS 36", "RAL 36", true)]
    public void The_names_must_share_a_word(string name, string product, bool isSame)
    {
        var harvest = Read("ofProducts: true", $"{{name: {name}, set: Colors, code: A1}}", products: $"{{name: {product}, code: A1, ean: '5060843100102'}}");
        Assert.Equal(isSame, harvest.Enrich.Count == 1);
        Assert.Equal(isSame ? [] : [$"the product with this code is called {product}"], harvest.Candidates.Select(row => row.Reason).ToList());
    }

    [Theory]
    [InlineData("{name: Black, set: Colors, code: A1}", "{name: Black, code: A1, ean: '5060843100102'}, {name: Black, code: A1, ean: '5060843100119'}")]
    [InlineData("{name: Black, set: Colors, code: A1}, {name: Black, set: Inks, code: A1}", "{name: Black, code: A1, ean: '5060843100102'}")]
    public void A_code_that_two_have_gives_no_barcode(string archive, string products) =>
        Assert.Empty(Read("ofProducts: true", archive, products: products).Enrich);

    [Fact]
    public void An_addition_gets_the_barcode_of_the_product_or_of_a_shop_unless_it_has_one()
    {
        var harvest = SmallHarvest.Read("andrea-color", """
            upstream: []
            harvest: {ranges: [{set: Colors}], barcodes: {ofProducts: true, article: '(A.*)', begin: 506084}}
            rows: {mfr-andrea: [{name: Black, sku: A1}, {name: White, sku: A2, ean: '5060843100119'}, {name: Red, sku: A3}]}
            archive: [{name: White, set: Colors, code: A2}, {name: Red, set: Colors, code: A3}]
            stores: [{sku: A3, ean: '5060843100133', name: Red, url: '', store: one}]
            products: [{name: Black, code: A1, ean: '5060843100102'}, {name: White, code: A2, ean: '5060843100126'}]
            """);
        Assert.Equal(["Black 5060843100102", "Red 5060843100133", "White 5060843100119"], harvest.Additions.Select(paint => $"{paint.Name} {paint.Ean}").ToList());
        Assert.Empty(harvest.Enrich);
        Assert.Equal("https://shop/A1", harvest.Additions[0].SourceUrl);
    }

    [Fact]
    public void A_brand_can_have_the_shops_of_another()
    {
        const string archive = "{name: Black, set: Colors, code: A1}";
        Assert.Empty(Read(Begins + ", storesOf: other", archive, Item("A1", "5060843100102")).Enrich);
    }
}
