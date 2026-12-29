using WarHub.Catalog.Core;
using static WarHub.Catalog.Products.Tests.Bench;

namespace WarHub.Catalog.Products.Tests;

/// <summary>Which army a product is for, from the shelves of its maker's shops, its code and its name.</summary>
public class ArmiesTests
{
    private static readonly ArmiesFile File = Read<ArmiesFile>("""
        manufacturer: iron
        tree:
          knights: [red-knights, blue-knights, blue-guard, king-s-guard]
          undead: {mummies: }
          elves:
          engines:
          crusade: [red-knights, mummies]
        sources:
          shop:
            hint: hierarchy
            separator: ' > '
            under:
              Now > Knights: knights
              Now > Undead: undead
              Now > Others: [elves, undead]
              Then > Crusade: crusade
              Then > Machines: engines
            as: {Then > Machines > Titans: elves, Then > Cavalry: knights}
          form:
            hint: kind
            separator: ' - '
            under: {KN: knights}
            as: {Pointy ears: elves}
        codes:
          range: '^\d{4}(\d{4})\d{3}$'
          games:
            - of: [arena]
              armies: {'0001': knights, '0003': elves, '0009': blue-knights}
            - of: [sieges]
              armies: {'0003': mummies, '0004': elves}
        """);

    /// <summary>The army of a product of the game arena.</summary>
    private static string? Army(string? shelves = null, string? form = null, string? code = null, string name = "Box", string? stated = null, string game = "arena")
    {
        var rows = new List<Listing>();
        if (shelves is not null) rows.Add(Row("shop", $"{{hierarchy: {{lvl2: [{string.Join(", ", shelves.Split(", ").Select(shelf => $"'{shelf}'"))}]}}}}"));
        if (form is not null) rows.Add(Row("form", $"{{kind: '{form}'}}"));
        return new Bench { Armies = File, Rows = rows }.Decide(Found with { Name = name, ProductCode = code, Faction = stated, GameSystems = [.. game.Split(", ")], GameSystemsBasis = Basis.Stated }).Product.Faction;
    }

    [Theory]
    [InlineData("Now > Knights > Red Knights", "red-knights")]
    [InlineData("Now >  Knights > Kings Guard", "king-s-guard")] // spaces and signs do not count
    [InlineData("Now > Knights > Red Knights, Now > Knights > Blue Knights", "knights")] // what holds them all
    [InlineData("Then > Crusade > Red Knights", "red-knights")]
    [InlineData("Now > Knights > Unit Type", "knights")] // a kind of unit, no army
    [InlineData("Now > Knights > Elves", "knights")] // a kind of unit that is called like an army of another part
    [InlineData("Now > Knights > Unit Type, Now > Knights > Red Knights", "red-knights")]
    [InlineData("Now > Knights > Knights, Now > Knights > Red Knights", "red-knights")]
    [InlineData("Now > Unit Type > Vehicle", null)]
    [InlineData("Now > Others > Elves", "elves")]
    [InlineData("Now > Others > Mummies", "mummies")]
    [InlineData("Now > Others > Somebody New", null)] // a list of armies is not itself one
    [InlineData("Then > Machines, Then > Machines > Titans", "elves")] // the shelf above is said again
    [InlineData("Now > Others > Elves, Now > Knights > Red Knights", null)] // a box of two armies belongs to neither
    [InlineData("Now > Undead > Mummies, Now > Undead", "mummies")]
    public void The_shelves_together_name_the_narrowest_place_that_holds_the_product(string shelves, string? army) => Assert.Equal(army, Army(shelves));

    [Theory]
    [InlineData("KN - Blue Knights", "blue-knights")]
    [InlineData("KN - Kings Guard", "knights")] // it was not among them
    [InlineData("Pointy ears", "knights")]
    public void Another_source_picks_one_of_several_armies(string form, string army) => Assert.Equal(army, Army("Now > Knights > Unit Type, Now > Knights > Red Knights, Now > Knights > Blue Knights", form));

    [Fact]
    public void An_army_can_be_picked_that_holds_another_one()
    {
        const string Shelves = "Now > Knights > Knights, Now > Knights > Red Knights, Now > Others > Elves";
        Assert.Null(Army(Shelves));
        Assert.Equal("knights", Army(Shelves, "KN"));
    }

    [Fact]
    public void On_the_common_shelf_as_well_there_is_nothing_to_pick()
    {
        const string Shelves = "Now > Knights > Knights, Now > Knights > Blue Guard, Now > Knights > Blue Knights";
        Assert.Equal("knights", Army(Shelves, "KN - Blue Knights"));
        Assert.Equal("knights", Army(Shelves, stated: "blue-knights"));
        Assert.Equal("knights", Army("Then > Cavalry, Now > Knights > Blue Guard, Now > Knights > Blue Knights", "KN - Blue Knights"));
        Assert.Equal("elves", Army("Now > Others > Elves, Now > Knights > Red Knights", "Pointy ears"));
    }

    [Theory]
    [InlineData("KN - Blue Knights", null, null, "blue-knights")]
    [InlineData("Pointy ears", null, null, "knights")]
    [InlineData(null, "99100009001", null, "blue-knights")]
    [InlineData(null, "99100003001", null, "knights")]
    [InlineData(null, null, "blue-knights", "blue-knights")]
    [InlineData(null, null, "elves", "knights")]
    [InlineData(null, null, "red-knights", "knights")] // it stands in two places, and nothing says in which
    public void Whoever_says_less_narrows_and_never_moves(string? form, string? code, string? stated, string army) => Assert.Equal(army, Army("Now > Knights > Unit Type", form, code, stated: stated));

    [Fact]
    public void A_range_of_codes_counts_only_for_its_own_games()
    {
        Assert.Equal("elves", Army(code: "99100003001"));
        Assert.Equal("mummies", Army(code: "99100003001", game: "sieges"));
        Assert.Equal("elves", Army(code: "99100003001", game: "sieges, arena")); // the first in the file, not in the product
        Assert.Equal("elves", Army(code: "99100004001", game: "arena, sieges"));
        Assert.Null(Army(code: "99100003001", game: "duel"));
        Assert.Null(Army(code: "99100099001"));
    }

    [Theory]
    [InlineData("Codex: Blue Knights (Français)", "blue-knights")]
    [InlineData("KING’S GUARD", "king-s-guard")]
    [InlineData("Codex: Elves", "knights")] // it only narrows
    [InlineData("Blue Knightshade", "knights")]
    [InlineData("Red Knights and Blue Knights", "knights")]
    public void The_name_narrows_what_is_known(string name, string army) => Assert.Equal(army, Army(code: "99100001001", name: name));

    [Fact]
    public void Where_nothing_is_known_the_stated_army_stands_and_the_name_is_not_asked()
    {
        Assert.Equal("red-knights", Army(stated: "red-knights", name: "Elves"));
        Assert.Equal("somebody", Army(stated: "somebody"));
        Assert.Null(Army(name: "Codex: Elves"));
    }
}
