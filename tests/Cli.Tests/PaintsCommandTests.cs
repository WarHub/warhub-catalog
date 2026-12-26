namespace WarHub.Catalog.Cli.Tests;

public sealed class PaintsCommandTests : IDisposable
{
    private const string Acme = "paints/brands/acme.yaml", Decisions = "paints/overrides.yaml", List = "paints/arcturus/Acme.md";

    private readonly Repository repository = new();

    public PaintsCommandTests() => repository.Write(SmallCatalog.Files);

    public void Dispose() => repository.Dispose();

    [Fact]
    public void The_brands_and_all_that_follows_from_them_are_written_and_a_second_run_changes_nothing()
    {
        string[] made = [Acme, "paints/brands/warhammer-colour.yaml", "paints/equivalences.yaml", "paints/manifest.yaml", "catalog/set-contents/iron.yaml"];
        foreach (var file in made) repository.Delete(file);
        repository.Write("catalog/set-contents/gone.yaml", "{}\n");
        repository.Write("state/paint-liveness.yaml", "{schemaVersion: 1, sources: {}, records: {}}\n");

        Assert.Equal(0, repository.Warhub("paints --body @body.md").Code);
        Assert.Equal("push=true\n", repository.SaidToWorkflow);
        Assert.Contains("2 paints of 2 brands, 0 with an equivalent, 1 members of 1 boxed sets", repository.Read("../body.md"), StringComparison.Ordinal);
        Assert.Contains($"**Run:** {Repository.RunUrl}", repository.Read("../body.md"), StringComparison.Ordinal);
        Assert.Equal(SmallCatalog.Files, repository.Files);

        Assert.Equal(0, repository.Warhub("paints").Code);
        Assert.Equal(SmallCatalog.Files, repository.Files);
    }

    [Fact]
    public void What_the_shops_say_is_read_first_and_in_the_brands_of_the_same_run()
    {
        repository.Change("paints/makers/acme.yaml", "ranges:", "harvest: {barcodes: {ofProducts: true}}, ranges:");
        repository.Write("catalog/products/iron.yaml", "{manufacturer: iron, products: [{id: iron/a1, name: Red, manufacturer: iron, productCode: A1, ean: '9900000000028', status: current, firstSeen: '2026-01-01', evidence: ['shop:1']}]}\n");
        Assert.Equal(0, repository.Warhub("paints").Code);
        Assert.Equal("""
            # Written by `warhub paints`: what the maker's shop and printed list say of its paints, and the barcodes that others state for them.
            # What `candidates` lists went nowhere. It keeps what the last run found, so to retire an entry, delete it here.
            acme:
              enrich:
                Red|Base:
                  sku: A1
                  source: iron/a1
                  ean: '9900000000028'
                  eanFrom: iron/a1

            """.ReplaceLineEndings("\n"), repository.Read("paints/harvest/acme.yaml"));
        Assert.Contains("9900000000028", repository.Read(Acme), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("acme: {Red|Base: {supersededBy: acme/none}}\n", "acme/red: supersededBy 'acme/none' names no paint")]
    [InlineData("acme:\n  Red: {}\n", "data/paints/overrides.yaml:2: acme: 'Red' is no Name|Set|Code")]
    public void With_a_fault_nothing_is_written(string decisions, string fault)
    {
        repository.Write(Decisions, decisions);
        var before = repository.Files;
        foreach (var command in (string[])["paints", "check"])
        {
            var (code, said) = repository.Warhub(command);
            Assert.Equal(1, code);
            Assert.Contains(fault, said, StringComparison.Ordinal);
        }
        Assert.Equal(before, repository.Files);
    }

    [Fact]
    public void A_paint_that_its_list_lost_is_counted_from_run_to_run_and_what_people_should_see_is_said()
    {
        var list = repository.Read(List);
        repository.Write(List, list + "|Blue|A2|Base|0|0|255|`#0000FF`|\n");
        Assert.Equal(0, repository.Warhub("paints").Code);
        repository.Write(List, list!);
        repository.Write(Decisions, "acme: {Green|Base: {role: primer}}\n");
        foreach (var missed in (int[])[1, 2])
        {
            var said = repository.Warhub("paints --body @body.md").Said;
            Assert.Contains($"missStreak: {missed}\n", repository.Read("state/paint-liveness.yaml"), StringComparison.Ordinal);
            foreach (var text in (string[])[said, repository.Read("../body.md")!])
            {
                Assert.Contains("'Green|Base'", text, StringComparison.Ordinal);
                Assert.Contains("3 paints of 2 brands", text, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void A_barcode_that_nothing_holds_any_more_is_2_and_the_files_are_written()
    {
        repository.Write(Acme, repository.Read(Acme) + "  - {name: Oops, id: acme/oops, category: paint, status: current, availability: unknown, role: colour, firstSeen: '2026-01-01', ean: '9900000000035', details: {set: Base, r: 0, g: 0, b: 0, hex: '', type: Standard}}\n");
        repository.Write(Decisions, "{retract: {acme: ['Base|Oops||']}, formerIds: {acme: {acme/oops: null}}}\n");
        Assert.Equal(2, repository.Warhub("paints --body @body.md").Code);
        Assert.DoesNotContain("Oops", repository.Read(Acme), StringComparison.Ordinal);
        Assert.Contains("- acme/Oops|Base had 9900000000035 (primary), and nothing has it now", repository.Read("../body.md"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_barcode_that_a_product_has_is_not_lost()
    {
        repository.Write(Acme, repository.Read(Acme) + $"  - {{name: Oops, id: acme/oops, category: paint, status: current, availability: unknown, role: colour, firstSeen: '2026-01-01', ean: '{SmallCatalog.BookBarcode}', details: {{set: Base, r: 0, g: 0, b: 0, hex: '', type: Standard}}}}\n");
        repository.Write(Decisions, "{retract: {acme: ['Base|Oops||']}, formerIds: {acme: {acme/oops: null}}}\n");
        Assert.Equal(0, repository.Warhub("paints").Code);
    }

    [Fact]
    public void The_upstream_lists_are_taken_from_a_clone_with_their_licence_and_commit()
    {
        var list = repository.Read(List) + "|Blue|A2|Base|0|0|255|`#0000FF`|\n";
        repository.Write("../clone/paints/Acme.md", list.ReplaceLineEndings("\r\n"));
        repository.Write("../clone/paints/Other.md", "");
        repository.Write("../clone/LICENSE", "MIT\n");
        repository.Commit("a clone");
        repository.Write("paints/arcturus/Gone.md", "");

        Assert.Equal(0, repository.Warhub("paints --arcturus @clone").Code);
        Assert.Equal(["Acme.md", "LICENSE", "README.txt"], Directory.EnumerateFiles(Path.Combine(repository.Data, "paints/arcturus")).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(list, repository.Read(List));
        Assert.Matches("commit [0-9a-f]{40}, ", repository.Read("paints/arcturus/README.txt"));
        Assert.Contains("acme/blue", repository.Read(Acme), StringComparison.Ordinal);
    }
}
