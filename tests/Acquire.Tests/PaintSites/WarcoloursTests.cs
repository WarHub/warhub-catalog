using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class WarcoloursTests
{
    private const string Page = "/index.php?route=product/product&product_id=";

    private static string Tile(int id, string name) => $"""<h4><a href="https://shop.test/index.php?route=product/product&amp;manufacturer_id=1&amp;product_id={id}&amp;limit=200">{name}</a></h4>""";

    private static string Product(string price, string choices, string text) => $"""
        <h1>Something else</h1>{text}
        <a class="thumbnail" href="https://shop.test/image/cache/a b-1200x800.png" title="x"></a><li>Product Code: x15</li> <li>Availability: In Stock</li>
        <li>{price}</li> <h3>Available Options</h3>{choices}
        """;

    private static string Choices(string heading, params string[] choices) =>
        $"""<div class="form-group required"><label class="control-label">{heading}</label>{string.Concat(choices.Select((text, i) => $"""<label><input type="radio" name="option[7]" value="{heading.Length}{i}" /> {text} </label>"""))}</div>""";

    private static string Swatch(string colour, string name) => $"""<div class="wc-swatchbox"><span class="wc-swatchcircle" style="background:{colour};"></span><span class="wc-swatchname">{name}</span></div>""";

    [Fact]
    public async Task The_choices_of_a_page_are_the_paints_and_the_swatches_say_their_colours_and_what_is_in_a_box()
    {
        using var folder = new TestFolder();
        var source = Yaml.Parse<Source>("""
            id: shop
            kind: manufacturer
            strategy: s
            baseUrl: https://shop.test
            excludeKeys: ['9']
            scope:
              manufacturer: acme
              currency: eur
              lists: [/list1, /list2]
              choices: 'colour|\bset\z'
              noChoice: '\Aall '
              code: '(?<= )[0-9]{5}\z'
              swatchWords: {glaze: '', lt: light}
              boxes: {'5': ['{choice} 1', '{choice} {number}', White]}
            """, "f");
        var site = new Site(new Map<string>
        {
            ["/list1"] = Tile(1, "Glazes &amp; more") + Tile(9, "Voucher"),
            ["/list2"] = Tile(1, "Glazes again") + Tile(2, "Themed sets") + Tile(3, "Kit") + Tile(4, "Mechs") + Tile(5, "Hue sets"),
            [Page + "1"] = Product("<h2>2.50€</h2>",
                Choices("Glaze Colour", "all 3 colours (+9.00€)", "light blue glaze", "red glaze 83301 (+1.00€)", "gold glaze") + Choices("want a brush set with that?", "no thank you"),
                Swatch("#abcdef", "Lt Blue") + """<div class="wc-setlabel">Red Set</div>""" + Swatch("#ff0000", """<span class="wc-swatchcode">01</span><br>Red""") + Swatch("linear-gradient(90deg,#bf953f 0%,#ffffff 50%)", "Gold")),
            [Page + "2"] = Product("""<span style="text-decoration: line-through;">20.00€</span></li><li><h2>10.00€</h2>""", Choices("the set", "ork &amp; elf paint set - 2 bottles", "whole set"),
                """<div class="wc-setlabel">Ork Set</div>""" + Swatch("#fff", "Green") + """<div class="wc-setlabel">Elf Set (Inks)</div>""" + Swatch("#000", "Blue")),
            [Page + "3"] = Product("<h2>0.00€</h2>", Choices("Bottle", "30 ml"), """
                <td><span class="wc-swatch" style="background:#fff;"></span></td> <td><span class="wc-pname">Marine 2</span><br><span class="wc-range">Layers</span></td><td>Edges</td>
                <div class="wc-gembox"><div class="wc-gemcircle" style="background:radial-gradient(circle,#FFD700 0%,#DAA520 70%);"></div><span class="wc-gemname">Ruby Gem</span></div>
                <span class="wc-pearlname">Pearl Red</span>
                """),
            [Page + "4"] = Product("<h2>1.00€</h2>", "", """<li><span class="wc-swatch" style="background:#fff;"></span><strong>White</strong> <span class="wc-tag">(ONECOAT)</span> — Armour</li>"""),
            [Page + "5"] = Product("<h2>1.00€</h2>", Choices("Hue set", "tone 4"), Swatch("#fff", "Example")),
        });
        var sweep = await Warcolours.Read(new(source, site.Client(), folder.Data, default), TestContext.Current.CancellationToken);
        Assert.True(sweep.Full);
        Assert.Equal("""
            1-121 Glazes & more: light blue glaze  2.50 {"category":"paint","hex":"#ABCDEF","line":"Glazes & more"}
            1-122 Glazes & more: red glaze 83301 3.50 {"category":"paint","hex":"#FF0000","line":"Glazes & more"}
            1-123 Glazes & more: gold glaze  2.50 {"category":"paint","line":"Glazes & more"}
            2-70 Themed sets: ork & elf paint set - 2 bottles  20.00 {"category":"paint","contentNames":["Green"],"line":"Themed sets"}
            2-71 Themed sets: whole set  20.00 {"category":"paint","line":"Themed sets"}
            3 Kit x15  {"category":"paint","contentNames":["Marine 2 (Layers)","Ruby Gem","Pearl Red"]}
            4 Mechs x15 1.00 {"category":"paint","contentNames":["White (ONECOAT)"]}
            5-70 Hue sets: tone 4  1.00 {"category":"paint","contentNames":["tone 4 1","tone 4 4","White"],"line":"Hue sets"}
            """, string.Join('\n', sweep.Rows.Select(row => FormattableString.Invariant($"{row.Id} {row.Name} {row.Sku} {row.Prices.Eur} {JsonSerializer.Serialize(row.Hints, Json.Strict)}"))), ignoreLineEndingDifferences: true);
        Assert.Equal(("https://shop.test/index.php?route=product/product&product_id=1#121", "acme", "https://shop.test/image/a%20b.png", "in_stock"),
            (sweep.Rows[0].Url, sweep.Rows[0].Manufacturer, sweep.Rows[5].ImageUrl, sweep.Rows[0].Availability));
        Assert.Null(sweep.Rows[0].ImageUrl);
    }
}
