using System.Text.Json;

namespace WarHub.Catalog.Cli.Tests;

public sealed class PublishCommandTests : IDisposable
{
    private readonly Repository repository = new();

    public PublishCommandTests() => repository.Write(SmallCatalog.Files);

    public void Dispose() => repository.Dispose();

    [Fact]
    public void The_next_version_goes_into_the_release_and_to_the_workflow()
    {
        repository.Commit("first");
        repository.Git("tag", "v2026.1.5");
        Assert.Equal(0, repository.Warhub("publish --out @dist --catalog-version next").Code);
        Assert.Equal("version=2026.1.5.2\n", repository.SaidToWorkflow);
        var manifest = JsonDocument.Parse(repository.Read("../dist/manifest.json")!).RootElement;
        Assert.Equal("2026.1.5.2", manifest.GetProperty("version").GetString());
        Assert.Equal("v2026.1.5.2", manifest.GetProperty("source").GetProperty("release").GetProperty("tag").GetString());
    }

    [Fact]
    public void A_release_tells_of_itself_what_the_command_was_told()
    {
        JsonElement Publish(string options)
        {
            Assert.Equal(0, repository.Warhub($"publish --out @dist {options}".TrimEnd()).Code);
            return JsonDocument.Parse(repository.Read("../dist/manifest.json")!).RootElement;
        }

        Assert.Equal("2026.1.5", Publish("").GetProperty("version").GetString());
        var told = Publish("--catalog-version 7 --git-commit 0123abc --repo some/body --page-base-url https://pages.test/catalog/");
        Assert.Equal(("7", "0123abc"), (told.GetProperty("version").GetString(), told.GetProperty("gitCommit").GetString()));
        Assert.Equal("""{"repo":"some/body","pageUrl":"https://pages.test/catalog"}""", told.GetProperty("source").GetRawText());
        Assert.Matches("^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}Z$", told.GetProperty("generatedAt").GetString());
    }

    [Fact]
    public void A_boxed_set_names_its_paints_by_their_ids()
    {
        Assert.Equal(0, repository.Warhub("publish --out @dist").Code);
        var set = JsonDocument.Parse(repository.Read("../dist/set-contents.json")!).RootElement.GetProperty("sets").GetProperty("iron/1005");
        Assert.Equal("""[{"paintId":"acme/red","ref":"A1"}]""", set.GetProperty("members").GetRawText());
    }

    [Theory]
    [InlineData("paints/confirmed-barcodes.yaml", "[{title: A page, url: https://a, read: '2026-01-05', barcodes: ['9900000000042']}]\n")]
    [InlineData("paints/lists/acme.yaml", "acme: {source: list, lists: [], ranges: [{set: Base, paints: {A1: {name: Red, barcode: '9900000000042'}}}]}\n")]
    [InlineData("catalog/products/iron.yaml", null)]
    [InlineData("paints/harvest/acme.yaml", "acme: {enrich: {Red|Base: {ean: '9900000000042'}}}\n")]
    [InlineData("paints/stores/acme.yaml", "acme: {stores: {}, items: [{sku: A1, ean: '9900000000042', name: Red, url: https://a, store: shop}]}\n")]
    [InlineData("paints/overrides.yaml", "acme: {Red|Base: {ean: '9900000000042'}}\n")]
    public void A_barcode_made_of_the_makers_number_is_called_so_until_a_file_states_it(string file, string? text)
    {
        string? Calculated()
        {
            var (code, said) = repository.Warhub("publish --out @dist");
            if (code != 0) Assert.Fail(said);
            var paint = JsonDocument.Parse(repository.Read("../dist/paints/by-brand/acme.json")!).RootElement.GetProperty("paints")[0];
            Assert.Equal("9900000000042", paint.GetProperty("ean").GetString());
            return paint.TryGetProperty("calculatedEans", out var calculated) ? calculated.GetRawText() : null;
        }

        repository.Change("paints/makers/acme.yaml", "maker: iron", "maker: iron, barcodeBlock: '9900000'");
        repository.Change("paints/brands/acme.yaml", "productCode: A1\n", "productCode: A1\n    ean: '9900000000042'\n");
        Assert.Equal("""["9900000000042"]""", Calculated());
        if (text is null) repository.Change(file, SmallCatalog.PaintBarcode, "9900000000042");
        else repository.Write(file, text);
        Assert.Null(Calculated());
    }

    [Fact]
    public void A_game_or_a_brand_that_is_gone_leaves_no_file_behind()
    {
        repository.Write("../dist/products/by-system/gone.json", "{}");
        repository.Write("../dist/paints/by-brand/gone.json", "{}");
        Assert.Equal(0, repository.Warhub("publish --out @dist").Code);
        Assert.Equal(["void.json"], Directory.EnumerateFiles(repository.Beside("dist/products/by-system")).Select(file => Path.GetFileName(file)).ToList());
        Assert.Null(repository.Read("../dist/paints/by-brand/gone.json"));
    }

    [Fact]
    public void What_is_refused_is_not_written()
    {
        repository.Change("paints/brands/acme.yaml", "id: acme/red", "id: acme/Red");
        Assert.Equal(1, repository.Warhub("publish --out @dist").Code);
        Assert.False(Directory.Exists(repository.Beside("dist")));
    }
}
