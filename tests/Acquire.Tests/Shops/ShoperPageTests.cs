using System.Text.Json;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class ShoperPageTests
{
    private const string Page = """
        <ul><li class="bred-1 " itemprop="x"> <a href="/"> <span itemprop="name">Home page</span></a></li>
        <li class="bred-2 "> <a href="/red"><span itemprop="name">Red &amp; Blue</span></a></li><li class="bred-3 last"><a href="/sets"><span itemprop="name">Sets</span></a></li></ul>
        <h1 class="name" itemprop="name">
            AB-S01 Rust  Set </h1>
        <link
            itemprop="image"
            href="/gfx/1/rust.jpg" /> <link itemprop="image" href="/gfx/2/back.jpg" />
        <meta itemprop="sku" content="AB-S01" /> <meta itemprop="brand" content="Old Things">
        <span class="none" itemprop="price"> 10.80 </span> <meta itemprop="priceCurrency" content="EUR">
        <span class="productname" itemprop="isRelatedTo">AB-001 Old Rust</span> <span class="productname">AB-001 Old Rust</span>
        <span class="productname" itemprop="isRelatedTo">AB-002 Red Rust</span> <span class="productname" itemprop="isRelatedTo">AB-T1 Thinner</span>
        """;

    private static readonly Source Shop = Yaml.Parse<Source>(@"{id: old, kind: archive, strategy: s, baseUrl: 'https://shop.test', scope: {contents: codes, contentsOf: '^AB-S', contentsCode: '^(AB-\d+)'}}", "f");

    [Fact]
    public void Each_fact_has_its_word_and_a_box_is_shown_with_its_paints()
    {
        var product = ShoperPage.Read(Page, Shop)!;
        Assert.Equal(("AB-S01 Rust Set", null, "AB-S01", new Prices(Eur: 10.80m), "/gfx/1/rust.jpg"), (product.Name, product.Maker, product.Sku, product.Prices, product.Picture));
        Assert.Equal("""{"contentCodes":["AB-001","AB-002"],"shelves":["Red & Blue","Sets"],"vendor":"Old Things"}""", JsonSerializer.Serialize(product.Hints, Json.Strict));
    }

    [Fact]
    public void A_shelf_shows_each_product_as_a_tile()
    {
        const string Shelf = """
            <div data-product-id="7" data-category="Red &amp; Blue"  class="product"><a class="prodimage" href="/p/AB-007-Rust%2C-Old/7" title="AB-007 Rust, Old &amp; Red">
            <img src="data:image/gif;base64,R0" data-src="/cache/300_300_productGfx_1.jpg"></a></div>
            <div data-product-id="8" data-category="Tools" class="product"><a href="/p/Brush/8" title="Brush"><img src="/cache/productGfx_2.jpg"></a></div>
            <div data-product-id="9" data-category="Sets" class="product"><a href="/p/AB-S01-Set/9" title="AB-S01 Set"></a></div>
            """;
        var shown = ShoperPage.Shown(Shelf, DataPattern.Find(@"^(AB-S?\d+)")).ToList();
        Assert.Equal([("/p/AB-007-Rust%2C-Old/7", "AB-007 Rust, Old & Red", "AB-007", "/cache/300_300_productGfx_1.jpg", "Red & Blue"), ("/p/AB-S01-Set/9", "AB-S01 Set", "AB-S01", null, "Sets")],
            shown.Select(tile => (tile.Path, tile.Product.Name, tile.Product.Sku, tile.Product.Picture, tile.Product.Hints["shelves"].Texts.Single())));
    }

    [Fact]
    public void What_a_page_lacks_is_left_out()
    {
        var product = ShoperPage.Read("""<h1 class="name" itemprop="name">Tank</h1><span itemprop="price"></span><meta itemprop="priceCurrency" content="EUR">""", Shop)!;
        Assert.Equal(new("Tank") { Hints = product.Hints }, product);
        Assert.Empty(product.Hints.Names);
        Assert.Null(ShoperPage.Read("<h1>Store blocked</h1>", Shop));
    }
}
