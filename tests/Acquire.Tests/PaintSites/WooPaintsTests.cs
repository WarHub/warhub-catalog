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
    public void The_text_of_a_box_is_kept_as_the_list_in_it_where_the_source_has_a_rule_for_that()
    {
        var source = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, catalog: paints, scope: {contents: lines}, crossoverToProducts: {reason: r, category: paint-set, anyOf: [{codeMatches: ^S}]}}", "f");
        var row = WooPaints.ToRow(new() { Id = 1, Name = "Set&nbsp;", Sku = "S1", ShortDescription = "Red", Description = "Blue" }, null, "acme", source);
        Assert.Equal(("Set\u00a0", """{"category":"paint","contentLines":["Red","Blue"]}"""), (row.Name, JsonSerializer.Serialize(row.Hints, Json.Strict)));
    }
}
