namespace WarHub.Catalog.Acquire.Tests;

public class LinksTests
{
    [Fact]
    public void A_path_is_escaped_byte_by_byte()
    {
        Assert.Equal("a%20b/%C3%A9%25~", Links.EscapePath("a b/é%~"));
        Assert.Equal("a%2Fb?", Links.EscapePath("a/b?", keep: "?"));
    }
}
