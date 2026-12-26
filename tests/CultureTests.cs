using System.Globalization;

namespace WarHub.Catalog.Tests;

public class CultureTests
{
    /// <summary>A forgotten culture must show: Turkish writes 12,5 and lowers I to a dotless i.</summary>
    [Fact]
    public async Task Tests_run_under_a_culture_that_shows_mistakes()
    {
        Assert.Equal("tr-TR", CultureInfo.CurrentCulture.Name);
        Assert.Equal("12,5", 12.5m.ToString(CultureInfo.CurrentCulture));
        await Task.Run(() => Assert.Equal("tr-TR", CultureInfo.CurrentCulture.Name), TestContext.Current.CancellationToken);
        var name = "";
        var thread = new Thread(() => name = CultureInfo.CurrentCulture.Name);
        thread.Start();
        thread.Join();
        Assert.Equal("tr-TR", name);
    }
}
