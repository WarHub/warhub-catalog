using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products.Tests;

public sealed class EditionsTests
{
    private static readonly Taxonomy Words = new Bench().Taxonomy;

    [Theory]
    [InlineData("6011", "Rules (ENG)", "en", null)]
    [InlineData("0411", "Regelbuch", "de", "iron/6011")]
    [InlineData("0422", "Karten (DEU)", "de", null)] // the English ones are not known
    [InlineData("0481", "Des Ritters Tod", "de", null)] // the English novel of that number is another
    [InlineData("5633", "Red, for Japan", null, "iron/9933")]
    [InlineData("9933", "Red (German)", null, null)] // the number knows better than the name
    [InlineData("7711", "Knight", null, null)]
    public void The_first_digits_of_a_number_say_which_edition_it_is(string code, string name, string? language, string? variantOf)
    {
        Product[] others = [Coded("6011", "Rules (ENG)"), Coded("9933", "Red"), Coded("6081", "Night Watch")];
        var product = Link([Coded(code, name), .. others.Where(other => other.ProductCode != code)])[0];
        Assert.Equal((language, variantOf), (product.Language, product.VariantOf));
    }

    [Theory]
    [InlineData("Rules (English)", "book", null, "en", null)]
    [InlineData("Rules – Deutsch", "book", "Rules (English)", "de", "iron/other")]
    [InlineData("Rules (German Edition)", "book", "RULES", "de", "iron/other")]
    [InlineData("Starter Box (German)", "miniatures", "Starter Box", "de", "iron/other")]
    [InlineData("Officer (German)", "miniatures", null, null, null)]
    [InlineData("Officer (German)", "miniatures", "Officer (English)", null, null)] // two men, not two languages
    [InlineData("Infantry, German", "book", null, null, null)]
    public void So_does_the_word_at_the_end_of_a_name(string name, string category, string? other, string? language, string? variantOf)
    {
        Product[] products = [Named("one", name, category), .. other is null ? Array.Empty<Product>() : [Named("other", other, category)]];
        var product = Link(products)[0];
        Assert.Equal((language, variantOf), (product.Language, product.VariantOf));
    }

    [Fact]
    public void Another_edition_is_what_the_English_one_is_and_is_sold_with_it()
    {
        var main = Coded("6011", "Kill Cards (ENG)") with { Category = "cards", CategoryBasis = Basis.Mapped, GameSystems = ["duel"], GameSystemsBasis = Basis.Mapped, Faction = "elves" };
        var other = Coded("0411", "Karten") with { Status = Status.SuspectedDiscontinued, StatusBasis = Witness.Unverified, GameSystems = ["arena"], GameSystemsBasis = Basis.Code, Faction = "knights" };
        var product = Link([main, other])[1];
        Assert.Equal(("cards", "duel", "elves", Status.Current, Witness.Edition), (product.Category, product.GameSystems[0], product.Faction, product.Status, product.StatusBasis));

        // What a person decided stays, and a maker that says that it is gone is believed.
        product = Link([main, other with { Status = Status.Discontinued, StatusBasis = Witness.Maker }], "iron/0411: {gameSystems: [arena], faction: knights}")[1];
        Assert.Equal(("arena", "knights", Status.Discontinued), (product.GameSystems[0], product.Faction, product.Status));
        Assert.Equal(Status.SuspectedDiscontinued, Link([main with { Status = Status.Discontinued }, other])[1].Status);
    }

    [Fact]
    public void The_edition_that_the_others_are_variants_of_is_in_English() =>
        Assert.Equal("en de", string.Join(' ', Link([Named("other", "Rules", "book"), Named("one", "Rules (German)", "book")]).Select(product => product.Language)));

    [Fact]
    public void What_a_person_decided_stays_also_when_it_is_nothing()
    {
        var main = Coded("6011", "Kill Cards (ENG)") with { Category = "cards", Packaging = "box", GameSystems = ["duel"], Settings = ["past"], Faction = "elves" };
        Assert.Equal(("de", "iron/6011", "box", "elves", "past"), Told("{}"));
        Assert.Equal((null, null, null, null, null), Told("{language: null, variantOf: null}"));
        Assert.Equal(("de", "iron/6011", null, null, null), Told("{packaging: null, faction: null, settings: []}"));

        (string?, string?, string?, string?, string?) Told(string decided)
        {
            var product = Link([main, Coded("0411", "Karten")], $"iron/0411: {decided}")[1];
            return (product.Language, product.VariantOf, product.Packaging, product.Faction, product.Settings.SingleOrDefault());
        }
    }

    [Fact]
    public void A_person_cannot_make_it_a_variant_of_nothing()
    {
        var error = Assert.Throws<DataException>(() => Link([Coded("0411", "Karten") with { VariantOf = "iron/6010" }]));
        Assert.Contains("iron/0411: there is no product iron/6010", error.Message, StringComparison.Ordinal);
    }

    private static IReadOnlyList<Product> Link(IReadOnlyList<Product> products, string decided = "") =>
        Editions.Link(products, Words, Bench.Read<ProductOverrides>($"{{retract: [], products: {{{decided}}}}}"));

    private static Product Coded(string code, string name) => Bench.Found with { Id = $"iron/{code}", ProductCode = code, Name = name };

    private static Product Named(string id, string name, string category) => Bench.Found with { Id = $"iron/{id}", Name = name, Category = category, CategoryBasis = Basis.Stated };
}
