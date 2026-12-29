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
        string[] made = [Acme, "paints/brands/warhammer-colour.yaml"];
        foreach (var file in made) repository.Delete(file);
        repository.Write("state/paint-liveness.yaml", "{schemaVersion: 1, sources: {}, records: {}}\n");

        Assert.Equal(0, repository.Warhub("paints --body @body.md").Code);
        Assert.Equal("push=true\n", repository.SaidToWorkflow);
        Assert.Contains("2 paints of 2 brands; 3 files changed; 1 boxed sets hold 1 of them, and 0 that were not found", repository.Read("../body.md"), StringComparison.Ordinal);
        Assert.Contains($"**Run:** {Repository.RunUrl}", repository.Read("../body.md"), StringComparison.Ordinal);
        Assert.Equal(SmallCatalog.Files, repository.Files);

        Assert.Equal(0, repository.Warhub("paints").Code);
        Assert.Equal(SmallCatalog.Files, repository.Files);
    }

    [Fact]
    public void What_the_shops_say_is_read_first_and_in_the_brands_of_the_same_run()
    {
        repository.Change("paints/makers/acme.yaml", "ranges:", "harvest: {barcodes: {ofProducts: true}}, ranges:");
        repository.Write("catalog/products/iron.yaml", "{manufacturer: iron, products: [{id: iron/a1, name: Red, productCode: A1, ean: '9900000000028', status: current, evidence: ['shop:1']}]}\n");
        Assert.Equal(0, repository.Warhub("paints").Code);
        Assert.Equal("""
            # Written by `warhub paints`: what shops and printed lists say of these paints.
            # A paint of data/paints/lists/ stands here only where more is known of it. What `candidates` lists went nowhere.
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

    [Fact]
    public void The_harvest_leaves_to_the_makers_list_what_only_that_says()
    {
        repository.Change("paints/makers/acme.yaml", "ranges:", "harvest: {barcodes: {ofProducts: true}}, ranges:");
        repository.Write("catalog/products/iron.yaml", "{manufacturer: iron, products: [{id: iron/a3, name: Green, productCode: A3, ean: '9900000000028', status: current, evidence: ['shop:1']}]}\n");
        repository.Write("paints/lists/acme.yaml", "acme: {source: the-list, lists: [{title: List, url: 'https://maker/list', read: 2026-01-01}], ranges: [{set: Base, paints: {A2: {name: Blue}, A3: {name: Green}}}]}\n");
        Assert.Equal(0, repository.Warhub("paints").Code);
        var (harvest, brand, all) = (repository.Read("paints/harvest/acme.yaml")!, repository.Read(Acme)!, repository.Files);
        Assert.Contains("Green", harvest, StringComparison.Ordinal);
        Assert.DoesNotContain("Blue", harvest, StringComparison.Ordinal);
        Assert.Contains("acme/blue", brand, StringComparison.Ordinal);

        Assert.DoesNotContain("acme.yaml", repository.Warhub("check").Said, StringComparison.Ordinal);
        Assert.Equal(0, repository.Warhub("paints").Code);
        Assert.Equal(all, repository.Files);
        repository.Change("paints/lists/acme.yaml", "A3: {name: Green}", "A3: {name: Green}, A4: {name: Grey}");
        Assert.Contains("data/paints/brands/acme.yaml", repository.Warhub("check").Said, StringComparison.Ordinal);

        repository.Write("paints/makers/acme.yaml", SmallCatalog.Files["paints/makers/acme.yaml"]!); // now nobody but the list says a thing
        Assert.Equal(0, repository.Warhub("paints").Code);
        Assert.Null(repository.Read("paints/harvest/acme.yaml"));
    }

    [Fact]
    public void A_name_corrected_in_the_makers_list_renames_a_paint_once_people_say_so_and_never_doubles_it()
    {
        const string List = "paints/lists/acme.yaml", Harvest = "paints/harvest/acme.yaml";
        repository.Change("paints/makers/acme.yaml", "ranges:", "harvest: {barcodes: {ofProducts: true}}, ranges:");
        repository.Write("catalog/products/iron.yaml", "{manufacturer: iron, products: [{id: iron/a3, name: Green, productCode: A3, ean: '9900000000028', status: current, evidence: ['shop:1']}]}\n");
        repository.Write(List, "acme: {source: the-list, lists: [{title: List, url: 'https://maker/list', read: 2026-01-01}], ranges: [{set: Base, paints: {A2: {name: Blue}, A3: {name: Green}}}]}\n");
        Assert.Equal(0, repository.Warhub("paints").Code);
        var brand = repository.Read(Acme)!;

        repository.Change(List, "A2: {name: Blue}, A3: {name: Green}", "A2: {name: Blue Sky}, A3: {name: Green Light}"); // of A3 the harvest file knows more, of A2 nothing
        Assert.Equal(0, repository.Warhub("paints").Code);
        Assert.Equal(brand, repository.Read(Acme));
        Assert.Contains("the paint of this code is published as Blue. If this is its name now", repository.Read(Harvest), StringComparison.Ordinal);
        Assert.Contains("the paint of this code is published as Green. ", repository.Read(Harvest), StringComparison.Ordinal);

        repository.Write(Decisions, "acme: {}\naliases: {acme: {'Base|Blue Sky|A2|': 'Base|Blue|A2|', 'Base|Green Light|A3|': 'Base|Green|A3|'}}\n");
        Assert.Equal(0, repository.Warhub("paints").Code);
        Assert.Equal(brand.Replace("name: Blue\n", "name: Blue Sky\n", StringComparison.Ordinal).Replace("name: Green\n", "name: Green Light\n", StringComparison.Ordinal), repository.Read(Acme));
        Assert.DoesNotContain("is published as", repository.Read(Harvest), StringComparison.Ordinal);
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
