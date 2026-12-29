using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints.Tests;

/// <summary>
/// A file in <c>Makers</c> has a few rows of each brand's shop, chosen for what that brand does in its own way, and what
/// becomes of them.
/// </summary>
public class MakersTests
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Harvest", "Makers");

    public static TheoryData<string> Brands => [.. Directory.GetFiles(Folder, "*.yaml").Select(file => Path.GetFileNameWithoutExtension(file)!).Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Brands))]
    public void Its_shop_is_read_as_expected(string brand)
    {
        var small = Yaml.Parse<SmallHarvest>(File.ReadAllText(Path.Combine(Folder, brand + ".yaml")), brand);
        var harvest = small.Read(brand);
        Assert.Equal(Yaml.Write(small.Expected), Yaml.Write(harvest));
        Assert.Equal(Yaml.Write(harvest.Additions), Yaml.Write(small.ReadAgain(brand, harvest).Additions)); // though its file leaves some to the list
    }
}
