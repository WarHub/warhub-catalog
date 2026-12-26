namespace WarHub.Catalog.Acquire.Tests;

public class GwBarcodeTests
{
    [Theory]
    [InlineData("5011921991006", "5011921991006", "5011921991006", false)]
    [InlineData("501192199100", null, "5011921991006", true)]
    [InlineData("978-0-306-40615-7", "9780306406157", "9780306406157", false)]
    [InlineData("4006381333931", null, null, false)]
    [InlineData("5011921991007", null, null, false)]
    [InlineData(null, null, null, false)]
    public void A_cell_of_a_trade_file_may_have_lost_its_last_digit(string? cell, string? read, string? rebuilt, bool isRebuilt)
    {
        Assert.Equal(read, GwBarcode.Read(cell));
        Assert.Equal((rebuilt, isRebuilt), (GwBarcode.ReadOrRebuild(cell, out var was), was));
    }
}
