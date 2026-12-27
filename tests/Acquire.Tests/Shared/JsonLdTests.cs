namespace WarHub.Catalog.Acquire.Tests;

public class JsonLdTests
{
    private static string Page(params string[] blocks) => string.Concat(blocks.Select(block => $"<p><script type=\"application/ld+json\" id=x>{block}</script>"));

    [Theory]
    [InlineData("""{"@type":"Product","name":"a"}""", "a")]
    [InlineData("""[{"@type":"Shop","name":"s"},{"@type":["Thing","Product"],"name":"a"}]""", "a")]
    [InlineData("""{"@graph":[{"@type":"Product","name":"a"},{"@type":"Product","name":"b"}]}""", "a b")]
    [InlineData("{\"@type\":\"Product\",\"name\":\"a\nb\tc\"}", "a b c")] // shops print line breaks into a text
    [InlineData("""{"@type":"Product","name":"a"}; """, "a")] // and end the block as a statement
    [InlineData("""{"@type":"Product",,}""", "")]
    public void A_block_is_a_node_or_a_list_or_a_graph(string block, string names) =>
        Assert.Equal(names, string.Join(' ', JsonLd.Products(Page("not json", block)).Select(product => JsonLd.Text(product, "name"))));

    [Theory]
    [InlineData("\"gtin8\":\"8\",\"gtin\":\"14\",\"gtin13\":\"13\"", "13")]
    [InlineData("\"gtin13\":\"\",\"gtin\":5011921000005", "5011921000005")]
    [InlineData("\"gtin8\":\"8\",\"gtin12\":\"12\"", "12")]
    [InlineData("\"offers\":{\"gtin8\":\"8\"}", "8")]
    [InlineData("\"offers\":[{\"price\":1},{\"gtin13\":\"1\"},{\"gtin13\":\"2\"}]", "1")]
    [InlineData("\"sku\":\"1\"", null)]
    public void The_barcode_is_the_products_own_or_an_offers(string fields, string? barcode) =>
        Assert.Equal(barcode, JsonLd.Barcode(Assert.Single(JsonLd.Products(Page($"{{\"@type\":\"Product\",{fields}}}")))));

    [Fact]
    public void A_text_is_decoded_and_a_brand_is_a_text_or_a_thing_with_a_name()
    {
        var product = JsonLd.Products(Page("""{"@type":"Product","name":" Tom &amp; Jerry ","brand":{"@type":"Brand","name":"Acme"},"mpn":7,"sku":" "}"""))[0];
        Assert.Equal("Tom & Jerry|Acme|7||", string.Join("|", new[] { "name", "brand", "mpn", "sku", "color" }.Select(field => JsonLd.Text(product, field))));
    }

    [Fact]
    public void Breadcrumbs_are_the_first_list_that_names_anything_in_the_order_of_its_numbers()
    {
        var page = Page("""{"@type":"BreadcrumbList","itemListElement":[{"position":1,"item":"/x"}]}""",
            """{"@type":"BreadcrumbList","itemListElement":[{"position":2,"name":"Paint"},{"position":1,"item":{"name":"Home"}},{"position":3,"name":"Red","item":"/red"}]}""");
        Assert.Equal("Home > Paint > Red", string.Join(" > ", JsonLd.Breadcrumbs(page)));
        Assert.Empty(JsonLd.Breadcrumbs(""));
    }
}
