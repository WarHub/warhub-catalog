using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products.Tests;

public class ShardsTests
{
    [Fact]
    public void A_maker_with_too_many_products_for_one_file_is_split_by_the_beginning_of_the_code()
    {
        Product[] products =
        [
            .. Some("small/", 4000),
            .. Some("big/A1-", 1200), .. Some("big/A2-", 900), .. Some("big/B", 1500), .. Some("big/", 1).Select(product => product with { Id = "big/B" }), .. Some("big/C", 250), .. Some("big/É", 251),
            // Together they are too many to stay together, so each gets its file, however small.
            .. Some("big/Da", 240), .. Some("big/Db", 240), .. Some("big/Dc", 240), .. Some("big/Dd", 240), .. Some("big/De", 240),
            .. Some("big/F1", 300), .. Some("big/F2", 300), .. Some("big/F3", 400), // they just fit
        ];
        Assert.Equal(
        [
            "big.-.yaml: 251", "big._.yaml: 250", "big.a1-.yaml: 200", "big.a1-0.yaml: 1000", "big.a2.yaml: 900", "big.b.yaml: 1", "big.b0.yaml: 1000", "big.b1.yaml: 500",
            "big.da.yaml: 240", "big.db.yaml: 240", "big.dc.yaml: 240", "big.dd.yaml: 240", "big.de.yaml: 240", "big.f.yaml: 1000", "small.yaml: 4000",
        ], Shards.Of(products).Select(file => $"{file.Key}: {file.Value.Products.Count}").ToList());
    }

    [Fact]
    public void A_maker_with_a_dot_would_be_read_as_a_part_of_another() =>
        Assert.Contains("the maker 'iron.works' has a dot in it", Assert.Throws<DataException>(() => Shards.Of([.. Some("iron.works/", 1)])).Message, StringComparison.Ordinal);

    private static IEnumerable<Product> Some(string beginning, int count) => Enumerable.Range(0, count).Select(number => new Product
    {
        Id = $"{beginning}{number:0000}", Name = "x", Manufacturer = beginning.Split('/')[0], Status = Status.Current, FirstSeen = default, Evidence = [],
    });
}
