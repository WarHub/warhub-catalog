namespace WarHub.Catalog.Core.Tests;

public sealed class DataFolderTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("data").FullName;

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Fact]
    public void The_products_of_a_maker_stand_together_whatever_files_they_are_in()
    {
        Product("m.2", "m/2");
        Product("m", "m/3", "m/1");
        Product("a", "a/1");
        Assert.Equal(["a/1", "m/1", "m/2", "m/3"], new DataFolder(root).Products.Select(product => product.Id).ToList());
    }

    [Fact]
    public void The_order_of_the_makers_is_that_of_their_files_with_the_ending()
    {
        foreach (var maker in (string[])["m", "m-x", "m0"]) Product(maker, $"{maker}/1");
        Assert.Equal(["m-x/1", "m/1", "m0/1"], new DataFolder(root).Products.Select(product => product.Id).ToList());
    }

    [Fact]
    public void A_byte_that_is_not_UTF_8_is_a_fault_of_its_line()
    {
        Directory.CreateDirectory(Path.Combine(root, "paints/arcturus"));
        File.WriteAllBytes(Path.Combine(root, "paints/arcturus/a.md"), [.. "a\nb"u8, 0xE9, .. "\n"u8]);
        Assert.Equal("data/paints/arcturus/a.md:2: holds a byte that is not UTF-8", Assert.Throws<DataException>(() => new DataFolder(root).Arcturus).Message);
        File.WriteAllBytes(Path.Combine(root, "paints/arcturus/a.md"), [0xEF, 0xBB, 0xBF, .. "é"u8]);
        Assert.Equal("é", new DataFolder(root).Arcturus["a"]);
        Assert.Equal("f:2: holds a byte that is not UTF-8", Assert.Throws<DataException>(() => JsonLines.Parse<string>([.. "\"a\"\n\""u8, 0xE9, .. "\"\n"u8], "f")).Message);
    }

    [Theory]
    [InlineData("game-systems.yaml", "gameSystems: [{slug: g, label: G, setting: s}]", "game-systems.yaml: g: settings.yaml has no 's'")]
    [InlineData("game-systems.yaml", "gameSystems: [{slug: g, label: G, catchAll: true}, {slug: g, label: G, catchAll: true}]", "game-systems.yaml: 'g' stands twice")]
    [InlineData("category-rules/a.yaml", "source: b\nreason: r\nclauses: [{nameMatches: x, category: c}]", "category-rules/a.yaml: the table is about 'b', not what the file's name says")]
    [InlineData("category-rules/a.yaml", "source: a\nreason: r\nclauses: [{nameMatches: x, gameSystems: [g]}]", "category-rules/a.yaml: name~x: game-systems.yaml has no 'g'")]
    [InlineData("manufacturers.yaml", "manufacturers: [{slug: m, name: M, vendorNames: [], editions: {'1': {language: xx}}}]", "manufacturers.yaml: m: edition 1 names a language that languages.yaml has not, or an edition that is none")]
    [InlineData("manufacturers.yaml", "manufacturers: [{slug: m, name: M, vendorNames: [], editions: {'1': {of: '2'}}}]", "manufacturers.yaml: m: edition 1 names a language that languages.yaml has not, or an edition that is none")]
    [InlineData("armies/a.yaml", "manufacturer: b\ntree: ~\nsources: {}\ncodes: {range: x, games: {}, armies: {}}", "armies/a.yaml: the armies are those of 'b', not what the file's name says")]
    [InlineData("armies/a.yaml", "manufacturer: a\ntree: {b: [c]}\nsources: {}\ncodes: {range: x, games: {}, armies: {}}", "armies/a.yaml: factions.yaml has no 'c'")]
    public void The_files_of_the_taxonomy_agree_with_each_other_and_with_their_names(string file, string text, string fault)
    {
        Directory.CreateDirectory(Path.Combine(root, "catalog/taxonomy/category-rules"));
        Write("catalog/taxonomy/settings.yaml", "settings: []");
        Write("catalog/taxonomy/game-systems.yaml", "gameSystems: []");
        Write("catalog/taxonomy/factions.yaml", "factions: [{slug: b, label: B}]");
        Write("catalog/taxonomy/languages.yaml", "languages: []");
        Write($"catalog/taxonomy/{file}", text);
        Assert.Equal($"data/catalog/taxonomy/{fault}", Assert.Throws<DataException>(() => new DataFolder(root).Taxonomy).Message);
    }

    [Fact]
    public void All_faults_of_a_kind_of_file_are_told_at_once()
    {
        Write("catalog/products/a.yaml", "manufacturer: a\nproducts:\n  - id: a/1\n    nam: x\n");
        Write("catalog/products/b.yaml", "manufacturer: b\nproducts: {}\n");
        Product("c", "c/1");
        var fault = Assert.Throws<DataException>(() => new DataFolder(root).Products);
        Assert.Equal([("data/catalog/products/a.yaml", 4), ("data/catalog/products/b.yaml", 2)], fault.Problems.Select(problem => (problem.File, problem.Line ?? 0)));
    }

    [Fact]
    public void A_source_is_called_what_its_file_is_called()
    {
        Write("catalog/sources/shop.yaml", "{id: store, kind: retailer, strategy: none}");
        Assert.Equal("data/catalog/sources/shop.yaml: the id is 'store', not the file's name", Assert.Throws<DataException>(() => new DataFolder(root).Sources).Message);
    }

    [Fact]
    public void A_product_stands_once_and_in_its_makers_file()
    {
        Product("m", "m/1", "me/1");
        Product("m.1", "m/1");
        Write("catalog/products/n.yaml", "manufacturer: x\nproducts: []\n");
        Assert.Equal(["data/catalog/products/n.yaml: the products are those of 'x', not what the file's name says", "data/catalog/products/m.yaml: me/1 is no product of 'm'", "data/catalog/products/m.1.yaml: m/1 stands twice"],
            Assert.Throws<DataException>(() => new DataFolder(root).Products).Problems.Select(problem => problem.ToString()).ToList());
    }

    [Fact]
    public void Brands_come_in_the_order_that_is_written_down()
    {
        foreach (var slug in (string[])["a", "b", "c"]) Write($"paints/brands/{slug}.yaml", Yaml.Write(Some.Brand(slug)));
        Assert.Equal(["a", "b", "c"], new DataFolder(root).Brands.Select(brand => brand.BrandSlug).ToList());
        Write("paints/brand-order.yaml", "- c\n- new\n- a\n- b\n");
        Assert.Equal(["c", "a", "b"], new DataFolder(root).Brands.Select(brand => brand.BrandSlug).ToList());
        Write("paints/brand-order.yaml", "- a\n- c\n- a\n");
        Assert.Equal("data/paints/brand-order.yaml: the brand b has no place in it\ndata/paints/brand-order.yaml: 'a' stands twice", Assert.Throws<DataException>(() => new DataFolder(root).Brands).Message);
    }

    [Fact]
    public void A_missing_folder_means_none_except_where_the_catalog_begins()
    {
        var data = new DataFolder(root);
        Assert.Empty(data.Rosters);
        Assert.Empty(data.Brands);
        Assert.Empty(data.PaintMakers);
        Assert.Empty(data.Arcturus);
        Assert.Empty(data.AllEvidence);
        Assert.Equal("data/catalog/sources: the folder is missing", Assert.Throws<DataException>(() => data.Sources).Message);
        Assert.Equal("data/catalog/taxonomy: the folder is missing", Assert.Throws<DataException>(() => data.Taxonomy).Message);
        Assert.Equal("data/catalog/products: the folder is missing", Assert.Throws<DataException>(() => data.Products).Message);
    }

    private sealed record Seen(IReadOnlyList<string>? Pages = null);

    [Fact]
    public void A_source_that_was_never_read_has_no_rows_and_an_empty_cursor()
    {
        var data = new DataFolder(root);
        Assert.Empty(data.Evidence("shop"));
        Assert.Null(data.Cursor<Seen>("shop").Pages);
        Assert.Null(data.LastReading("shop"));
    }

    [Fact]
    public void A_reader_passes_over_the_notes_of_an_older_version()
    {
        Write("evidence/products/shop/cursor.yaml", "pages:\n  - a\nof_an_older_version: []\n");
        var data = new DataFolder(root);
        Assert.Equal(["a"], data.Cursor<Seen>("shop").Pages!);
        Write("evidence/products/shop/cursor.yaml", "pages: a\n");
        Assert.StartsWith("data/evidence/products/shop/cursor.yaml: pages: ", Assert.Throws<DataException>(() => data.Cursor<Seen>("shop")).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_under_a_key_must_be_named_like_the_key()
    {
        Write("paints/harvest/b.yaml", "c:\n  additions: []\n");
        Assert.Equal("data/paints/harvest/b.yaml: everything must stand under 'b'", Assert.Throws<DataException>(() => new DataFolder(root).Harvests).Message);
    }

    [Fact]
    public void A_single_file_that_is_missing_is_a_fault() =>
        Assert.Equal("data/catalog/matches.yaml: the file is missing", Assert.Throws<DataException>(() => new DataFolder(root).Matches).Message);

    private void Product(string file, params string[] ids) =>
        Write($"catalog/products/{file}.yaml", Yaml.Write(new ProductFile { Manufacturer = file.Split('.')[0], Products = [.. ids.Select(Some.Product)] }));

    private void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, path))!);
        using var file = File.CreateText(Path.Combine(root, path));
        file.Write(text);
    }
}
