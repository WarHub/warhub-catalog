namespace WarHub.Catalog.Acquire.Tests;

public class ReaperOldPageTests
{
    [Fact]
    public void The_oldest_pages_have_the_number_and_the_name_at_the_picture()
    {
        var products = ReaperOldPage.Read("""
            <td><img src="../products/9001_G.thumb.jpg" alt="9001: Red  Brick"><br>9001<br>Red Brick</td>
            <td><img src="/products/09725_G.thumb.jpg" alt="09725: Ochre Golds"></td><td><img src="/logo.gif" alt="Reaper 2009: News"></td>
            """)!;
        Assert.Equal(["09001 Red Brick", "09725 Ochre Golds"], products.Select(product => $"{product.Id} {product.Name}").ToList());
        Assert.Equal("09725", products[1].Sku);
    }

    [Fact]
    public void Later_ones_have_the_data_that_also_says_what_a_set_holds()
    {
        var set = ReaperOldPage.Read("""
            <script>
              paints: [{"sku":"95000","name":"Monday Set","price":1999,"inventory":0,"images":[],"meta":{"color":[]},"associatedProducts":[{"sku":"09002","name":"Red","category":["Core"],"material":"paint"},{"sku":"07001","name":"Ogre","category":["Bones"],"material":"plastic"}]}],
            </script>
            """)!.Single();
        Assert.Equal(("95000", "Monday Set", 19.99m), (set.Id, set.Name, set.Prices.Usd));
        Assert.Equal(["09002"], set.Hints["contentSkus"].Texts);
    }

    [Fact]
    public void Paints_that_only_a_set_has_are_named_in_its_text()
    {
        var set = ReaperOldPage.Read("""
            <script>
              paints: [{"sku":"09911","name":"Night Set","price":1999,"inventory":0,"images":[],"meta":{"color":[]},"description":"Figures:\n77202 Ogre\nPaints:\t\n29128 Green\n9129 Dark Skin\nRetail value is $48\n"}],
            </script>
            """)!.Single();
        Assert.Equal(["09129", "29128"], set.Hints["contentSkus"].Texts);
    }

    [Fact]
    public void A_page_without_paints_was_misread() => Assert.Null(ReaperOldPage.Read("<html>Page not found</html>"));
}
