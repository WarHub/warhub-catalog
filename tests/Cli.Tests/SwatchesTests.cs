namespace WarHub.Catalog.Cli.Tests;

public sealed class SwatchesTests : IDisposable
{
    private readonly Repository repository = new();

    public SwatchesTests()
    {
        repository.Write("paints/swatch-sources.yaml", "acme: {charts: [{id: tins, type: item-image, region: {}}]}\n");
        repository.Write("paints/brands/acme.yaml", """
            brand: Acme
            brandSlug: acme
            source: x
            license: x
            paints:
            - {id: a, category: paint, status: current, availability: x, role: colour, firstSeen: 2026-01-01, name: Red, productCode: A1, imageUrl: 'https://acme.test/red', details: {set: Base, r: 0, g: 0, b: 0, hex: '', type: x}}
            """);
        repository.Write("../tape/acme/exchanges.jsonl", """
            {"method":"GET","url":"https://acme.test/red","status":403,"headers":[["cf-ray","1"]],"body":"none"}
            """);
        repository.Write("../tape/acme/bodies/none", "");
    }

    public void Dispose() => repository.Dispose();

    private int Swatches(string options) => repository.Warhub($"swatches {options}").Code;

    [Fact]
    public void A_recording_is_played_by_brand_and_a_refusal_ends_with_3()
    {
        Assert.Equal(3, Swatches("acme --replay @tape --record @asked"));
        Assert.Contains("https://acme.test/red", repository.Read("../asked/acme/exchanges.jsonl"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--offline --refetch")]
    [InlineData("--offline --replay @tape")]
    [InlineData("--offline --record @asked")]
    [InlineData("nobody --offline")]
    public void What_cannot_be_meant_is_1(string options) => Assert.Equal(1, Swatches(options));

    [Fact]
    public void Offline_asks_nobody() => Assert.Equal(0, Swatches("--offline"));
}
