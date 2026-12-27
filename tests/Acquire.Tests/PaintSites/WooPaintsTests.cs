using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class WooPaintsTests
{
    [Fact]
    public async Task A_colour_that_is_chosen_is_a_row_with_the_name_of_its_product()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, scope: {manufacturer: acme, categories: [paints, '9'], extraParams: {lang: en}}}", "f");
        static string List(string query) => $"/wp-json/wc/store/products?per_page=100&page=1&lang=en&{query}";
        var site = new Site(new Map<string>
        {
            [List("category=paints")] = """
                [{"id":1,"name":"Red &#038; Blue","permalink":"https://shop.test/red/","sku":"","is_in_stock":true,"images":[{"src":"/1.jpg"}],"prices":{"price":"275","currency_code":"EUR","currency_minor_unit":2},
                  "categories":[{"slug":"paints"},{"slug":"new"}],"short_description":"<p>12 ml</p>\n"},
                 {"id":2,"name":"Inks","categories":[{"slug":"inks"}],"variations":[{"id":21,"attributes":[{"name":"Color","value":"Rust"}]},{"id":22,"attributes":[{"name":"Color","value":"Sky"},{"name":"Size","value":"Big"}]},
                   {"id":23,"attributes":[{"name":"Color","value":""}]}]}]
                """,
            [List("category=9")] = """[{"id":1,"name":"Red & Blue"}]""",
            [List("type=variation&parent=2")] = """[{"id":22,"name":"Inks","sku":"I-22","permalink":"https://shop.test/inks/?c=Sky"},{"id":21,"name":"Inks","short_description":" "},{"id":23,"name":"Inks"},{"id":24,"name":"Inks"}]""",
        });
        var sweep = await WooPaints.Read(new(source, site.Client(), folder.Data, default), TestContext.Current.CancellationToken);
        Assert.True(sweep.Full);
        Assert.Equal("""
            1 Red & Blue  {"category":"paint","categorySlugs":["new","paints"],"description":"<p>12 ml</p>\n"}
            22 Inks: Sky Big I-22 {"category":"paint","categorySlugs":["inks"],"variant":"Sky Big"}
            21 Inks: Rust  {"category":"paint","categorySlugs":["inks"],"variant":"Rust"}
            """, string.Join('\n', sweep.Rows.Select(row => $"{row.Id} {row.Name} {row.Sku} {JsonSerializer.Serialize(row.Hints, Json.Strict)}")), ignoreLineEndingDifferences: true);
        Assert.Null(sweep.Rows[1].Availability); // nobody says
        var paint = sweep.Rows[0];
        Assert.Equal(("https://shop.test/red/", "acme", null, "/1.jpg", "in_stock", new Prices(Eur: 2.75m)), (paint.Url, paint.Manufacturer, paint.Sku, paint.ImageUrl, paint.Availability, paint.Prices));
    }

    [Fact]
    public async Task The_names_of_the_pictures_give_the_number_of_a_product_the_barcodes_and_whose_picture_it_is()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("""
            {id: shop, kind: manufacturer, strategy: s,
             scope: {manufacturer: acme, categories: [inks], names: 'Ink.*', pictures: '(?<sku>A[0-9]+)_(?:(?<ean>[0-9]{8}|[0-9]{13})_)?'}}
            """, "f");
        var site = new Site(new Map<string>
        {
            ["/wp-json/wc/store/products?per_page=100&page=1&category=inks"] = """
                [{"id":1,"name":"Ink","images":[{"src":"/up/MOOD.jpg"},{"src":"/up/A11_12345670_FRONT.jpg"},{"src":"/up/A12_BACK.jpg"},{"src":"/up/MOOD_A13_12345670_.jpg"}],
                  "variations":[{"id":11,"attributes":[{"name":"Colour","value":"Rust"}]},{"id":12,"attributes":[{"name":"Colour","value":"Sky"}]},{"id":13,"attributes":[{"name":"Colour","value":"Sun"}]}]},
                 {"id":2,"name":"Ink Set","images":[{"src":"/up/A2_BACK.jpg"},{"src":"/up/A2_4006381333931_FRONT.jpg"}]},
                 {"id":3,"name":"Ink Pair","images":[{"src":"/up/A31_12345670_.jpg"},{"src":"/up/A32_12345670_.jpg"}]},
                 {"id":4,"name":"Pen","sku":"P4"},{"id":5,"name":"Inks","prices":{"price":"0","regular_price":"0","currency_code":"USD","currency_minor_unit":2}}]
                """,
            ["/wp-json/wc/store/products?per_page=100&page=1&type=variation&parent=1"] = """[{"id":11,"name":"Ink","sku":"A11","images":[{"src":"/up/MOOD.jpg"}]},{"id":12,"name":"Ink","sku":"A12"},{"id":13,"name":"Ink","images":[{"src":"/up/MOOD.jpg"}]}]""",
        });
        var sweep = await WooPaints.Read(new(source, site.Client(), folder.Data, default), TestContext.Current.CancellationToken);
        Assert.Equal([("Ink: Rust", "A11", "12345670"), ("Ink: Sky", "A12", null), ("Ink: Sun", null, null), ("Ink Set", "A2", "4006381333931"), ("Ink Pair", null, null), ("Inks", null, null)],
            sweep.Rows.Select(row => (row.Name, row.Sku, row.Ean)));
        Assert.Equal("/up/A11_12345670_FRONT.jpg /up/A12_BACK.jpg - /up/A2_BACK.jpg /up/A31_12345670_.jpg -", string.Join(' ', sweep.Rows.Select(row => row.ImageUrl ?? "-")));
        Assert.Equal(default, sweep.Rows[^1].Prices); // the shop sells nothing
    }

    [Fact]
    public async Task What_others_make_is_left_out_by_its_number()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, scope: {manufacturer: acme, categories: [paints], skus: 'AC (.+)'}}", "f");
        var site = new Site(new Map<string>
        {
            ["/wp-json/wc/store/products?per_page=100&page=1&category=paints"] = """[{"id":1,"name":"Red","sku":"AC R1"},{"id":2,"name":"Blue","sku":"ZZ B1"},{"id":3,"name":"Cap"}]""",
        });
        var sweep = await WooPaints.Read(new(source, site.Client(), folder.Data, default), TestContext.Current.CancellationToken);
        Assert.Equal(("Red", "R1"), sweep.Rows.Select(row => (row.Name, row.Sku)).Single());
    }

    [Fact]
    public void The_text_of_a_box_is_kept_as_the_list_in_it_where_the_source_has_a_rule_for_that()
    {
        var source = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, catalog: paints, scope: {contents: lines}, crossoverToProducts: {reason: r, category: paint-set, anyOf: [{codeMatches: ^S}]}}", "f");
        var row = WooPaints.ToRow(new() { Id = 1, Name = "Set&nbsp;", Sku = "S1", ShortDescription = "Red", Description = "Blue" }, null, "acme", new("acme", []), source);
        Assert.Equal(("Set\u00a0", """{"category":"paint","contentLines":["Red","Blue"]}"""), (row.Name, JsonSerializer.Serialize(row.Hints, Json.Strict)));
    }

    [Fact]
    public async Task The_page_of_a_bundle_says_which_paints_it_holds_by_the_makers_number()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, scope: {manufacturer: acme, categories: [all], codeAttribute: MPN, barcodeAttribute: GTIN, bundles: true}}", "f");
        static string Item(string id, string name) => $"""<div class="woosb-product woosb-product-type-simple" data-key="k" data-name="{name}" data-id="{id}" data-price="3.99" data-qty="1">""";
        var web = new Site(new Map<string>
        {
            ["/wp-json/wc/store/products?per_page=100&page=1&category=all"] = """
                [{"id":1,"name":"Red","sku":"46817","type":"simple","attributes":[{"name":"MPN","terms":[{"name":"R-1"}]},{"name":"GTIN","terms":[{"name":"4006381333931"}]}]},
                 {"id":2,"name":"Blue","sku":"B-2","type":"simple","attributes":[{"name":"MPN","terms":[{"name":"B-2"},{"name":"B-3"}]}]},
                 {"id":3,"name":"Both","sku":"","type":"woosb","permalink":"https://shop.test/both/","attributes":[]}]
                """,
            ["/both/"] = "307>https://shop.test/both/?v=1",
            ["/both/?v=1"] = $"""<div class="woosb-products" data-min="1">{Item("1", "Red")}</div>{Item("2", "Blue")}</div>{Item("9", "Salt &#038; Sand")}</div>""",
        });
        var sweep = await WooPaints.Read(new(source, web.Client(), folder.Data, default), TestContext.Current.CancellationToken);
        Assert.Equal("""
            Red R-1 4006381333931 {"category":"paint"}
            Blue B-2  {"category":"paint"}
            Both   {"category":"paint","contentSkus":["R-1","B-2","Salt & Sand"]}
            """, string.Join('\n', sweep.Rows.Select(row => $"{row.Name} {row.Sku} {row.Ean} {JsonSerializer.Serialize(row.Hints, Json.Strict)}")), ignoreLineEndingDifferences: true);
    }
}
