using WarHub.Catalog.Core;

namespace WarHub.Catalog.Publish.Tests;

public class RefusalTests
{
    private const string Products = "data/catalog/products", Brightone = "data/paints/brands/brightone.yaml", OldTone = "data/paints/brands/oldtone.yaml", Vale = "data/paints/brands/vale.yaml";

    /// <summary>Each is the sample with one thing wrong, and all that is said about it.</summary>
    private static readonly Dictionary<string, (PublishInputs Inputs, string[] Said)> Cases = new(StringComparer.Ordinal)
    {
        ["words the taxonomy does not have"] = (Sample.WithProduct("acme/A1", product => product with { GameSystems = ["lost-game"], Settings = ["lost-place"], Faction = "lost-tribe" }),
        [
            $"{Products}: acme/A1: the taxonomy has no game 'lost-game'",
            $"{Products}: acme/A1: the taxonomy has no setting 'lost-place'",
            $"{Products}: acme/A1: the taxonomy has no faction 'lost-tribe'",
        ]),
        ["one slug for two brands"] = (Sample.Inputs with { Brands = [.. Sample.Inputs.Brands, new() { Brand = "Vale Two", BrandSlug = "vale", Source = "x", License = "x", Paints = [] }] },
            [$"{Vale}: two files have this brandSlug"]),
        ["an unknown state of a brand"] = (Sample.WithBrand("oldtone", brand => brand with { Status = "gone" }), [$"{OldTone}: the status of a brand is 'former' or absent, not 'gone'"]),
        ["a former brand without a successor"] = (Sample.WithBrand("oldtone", brand => brand with { SucceededBy = null }),
            [$"{OldTone}: status, renamedOn and succeededBy belong together: a former brand has all three, a current one none"]),
        ["a former brand without a date"] = (Sample.WithBrand("oldtone", brand => brand with { RenamedOn = null }),
            [$"{OldTone}: status, renamedOn and succeededBy belong together: a former brand has all three, a current one none"]),
        ["a successor that is no brand"] = (Sample.WithBrand("oldtone", brand => brand with { SucceededBy = "lost" }), [$"{OldTone}: it is succeeded by 'lost', which is no brand"]),
        ["brands that succeed each other"] = (Sample.WithBrand("brightone", brand => brand with { Status = "former", RenamedOn = new(2026, 12, 1), SucceededBy = "oldtone" }),
        [
            $"{Brightone}: the brands succeed each other in a circle: brightone, oldtone",
            $"{OldTone}: the brands succeed each other in a circle: oldtone, brightone",
        ]),
        ["an id with a capital"] = (Sample.WithPaint("vale/moss", paint => paint with { Id = "vale/Moss" }),
            [$"{Vale}: 'Moss' [Greens] has the id 'vale/Moss'; an id is 'vale/' and then a-z, 0-9 and hyphens"]),
        ["an id with a last line break"] = (Sample.WithPaint("vale/moss", paint => paint with { Id = "vale/moss\n" }),
            [$"{Vale}: 'Moss' [Greens] has the id 'vale/moss\n'; an id is 'vale/' and then a-z, 0-9 and hyphens"]),
        ["an id of another brand"] = (Sample.WithPaint("vale/moss", paint => paint with { Id = "oldtone/moss" }),
            [$"{Vale}: 'Moss' [Greens] has the id 'oldtone/moss'; an id is 'vale/' and then a-z, 0-9 and hyphens"]),
        ["one id for two paints"] = (Sample.WithPaint("vale/moss", paint => paint with { Id = "vale/zinc" }), [$"{Vale}: vale/zinc: 2 paints have this id"]),
        ["one paint twice"] = (Sample.WithPaint("vale/viking-grey-greys-v-3-c0c0c1", paint => paint with { Details = paint.Details with { Hex = "#C0C0C0" } }),
            [$"{Vale}: vale/viking-grey-greys-v-3-c0c0c0 and vale/viking-grey-greys-v-3-c0c0c1 have the same name, set, code and colour"]),
        ["a SKU without a code"] = (Sample.WithPaint("vale/moss", paint => paint with { Skus = [new() { Code = "" }] }), [$"{Vale}: vale/moss: a SKU has no code"]),
        ["a SKU twice"] = (Sample.WithPaint("vale/moss", paint => paint with { Skus = [new() { Code = "V-1" }, new() { Code = "V-1", Region = "JUC" }] }), [$"{Vale}: vale/moss: the SKU V-1 stands twice"]),
        ["a barcode that only a SKU has"] = (Sample.WithPaint("vale/moss", paint => paint with { Skus = [new() { Code = "V-1", Ean = "2000000000060" }] }),
            [$"{Vale}: vale/moss: the barcode 2000000000060 of the SKU V-1 is neither ean nor in additionalEans, where people look for it"]),
        ["a gradient that turns back"] = (Sample.WithPaint("vale/moss", paint => paint with { Details = paint.Details with { Gradient = new(Axis.Vertical, [new(0.5m, "#000000"), new(0.4m, "#FFFFFF")]) } }),
            [$"{Vale}: vale/moss: the stops of the gradient are out of order"]),
        ["a new paint that does not know its old one"] = (Sample.WithPaint("brightone/ash-grey", paint => paint with { Supersedes = [] }),
            [$"{OldTone}: oldtone/ash: no paint brightone/ash-grey lists it in supersedes"]),
        ["an old paint that does not know its new one"] = (Sample.WithPaint("oldtone/ash", paint => paint with { SupersededBy = null }),
            [$"{Brightone}: brightone/ash-grey: no paint oldtone/ash names it in supersededBy"]),
        ["a paint after itself"] = (Sample.WithPaint("vale/moss", paint => paint with { Supersedes = ["vale/moss"], SupersededBy = "vale/moss" }), [$"{Vale}: vale/moss: it supersedes itself"]),
        ["set contents cut short"] = (Sample.Inputs with { SetContents = Sample.Inputs.SetContents.ToDictionary(file => file.Key, file => file.Value with { Counts = file.Value.Counts with { Sets = 4 } }, StringComparer.Ordinal) },
            ["data/catalog/set-contents/acme.yaml: its counts are not those of what it holds: 3 sets, 9 refs, 7 members, 2 unresolved, 1 quantified"]),
        ["a quantity lost from set contents"] = (Sample.Inputs with { SetContents = Sample.Inputs.SetContents.ToDictionary(file => file.Key, file => file.Value with { Counts = file.Value.Counts with { Quantified = 2 } }, StringComparer.Ordinal) },
            ["data/catalog/set-contents/acme.yaml: its counts are not those of what it holds: 3 sets, 9 refs, 7 members, 2 unresolved, 1 quantified"]),
        ["values that no schema allows"] = (Sample.WithPaint("vale/moss", paint => paint with { Name = "", Details = paint.Details with { Hex = "#XYZ" } }),
        [
            "dist/paints.json: /paints/3/hex: The string value is not a match for the indicated regular expression",
            "dist/paints/by-brand/vale.json: /paints/0/hex: The string value is not a match for the indicated regular expression",
        ]),
    };

    public static TheoryData<string> Names => new(Cases.Keys);

    [Theory, MemberData(nameof(Names))]
    public void It_is_refused_with_all_reasons(string name)
    {
        var (inputs, said) = Cases[name];
        Assert.Equal(string.Join('\n', said), Assert.Throws<DataException>(() => Publisher.Run(inputs, Sample.Provenance)).Message);
    }
}
