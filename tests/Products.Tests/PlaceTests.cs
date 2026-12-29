using WarHub.Catalog.Core;
using static WarHub.Catalog.Products.Tests.Bench;

namespace WarHub.Catalog.Products.Tests;

/// <summary>Where a product belongs: games, army and settings.</summary>
public class PlaceTests
{
    private static readonly string[] Shops = [.. new[] { "maker", "shop", "old", "legacy" }.Select(source => $$"""
        source: {{source}}
        clauses:
          - {hintContainsAny: {shelf: [arena]}, gameSystems: [arena]}
          - {hintContainsAny: {shelf: [duel]}, gameSystems: [duel]}
          - {hintContainsAny: {shelf: [misc]}, gameSystems: [other]}
          - {hintContainsAny: {shelf: [past]}, settings: [past]}
          - {hintContainsAny: {shelf: [future]}, settings: [future]}
          - {hintContainsAny: {shelf: [dice]}, generic: true}
          - {hintContainsAny: {shelf: [red]}, faction: red-knights}
        """)];

    private const string Maker = """
        manufacturer: iron
        noneOf: [{codeMatches: '^8', blocks: [gameSystems]}]
        clauses:
          - {codeMatches: '^[78]', gameSystems: [sieges]}
          - {codeMatches: '7$', gameSystems: [chess]}
          - {nameMatches: ^siege, gameSystems: [sieges]}
          - {nameMatches: checkmate, gameSystems: [chess]}
          - {codeMatches: '^9', generic: true}
          - {codeMatches: '^[56]', settings: [past]}
          - {codeMatches: '^4', faction: elves}
        """;

    private static Product In(string games, Basis basis) => Found with { GameSystems = [.. games.Split('+', StringSplitOptions.RemoveEmptyEntries)], GameSystemsBasis = basis };

    [Theory]
    [InlineData("", Basis.Unknown, "arena Mapped", null)]
    [InlineData("arena", Basis.Stated, "arena Stated", null)] // it agrees, so the statement stays
    [InlineData("other", Basis.Stated, "arena Mapped", null)] // the word for all other games gives way, also when the shop says it
    [InlineData("duel", Basis.Classified, "arena Mapped", null)] // and so does a guess
    [InlineData("arena", Basis.Classified, "arena Mapped", null)]
    [InlineData("duel", Basis.Override, "duel Override", null)]
    [InlineData("duel", Basis.Stated, "duel Stated", "catalog says duel (stated); shop shelf~arena says arena")]
    [InlineData("duel+chess", Basis.Stated, "duel+chess Stated", "catalog says chess+duel (stated); shop shelf~arena says arena")]
    [InlineData("other+arena", Basis.Stated, "other+arena Stated", "catalog says arena+other (stated); shop shelf~arena says arena")]
    public void A_shelf_adds_to_the_games_and_never_takes_one_away(string games, Basis basis, string after, string? conflict)
    {
        var decided = new Bench { Tables = Shops, Rows = [Row("shop", "{shelf: arena, gameSystem: other}")] }.Decide(In(games, basis));
        Assert.Equal(after, decided.Games);
        Assert.Equal(conflict is null ? [] : [$"gameSystem-disagreement: {conflict}"], decided.Conflicts);
    }

    [Fact]
    public void All_shelves_of_the_best_source_and_the_makers_word_in_the_name_count_together()
    {
        var bench = new Bench { Tables = [.. Shops, Maker], Rows = [Row("old", "{shelf: arena}"), Row("shop", "{shelf: duel}")] };
        Assert.Equal("duel Mapped", bench.Decide().Games);
        bench.Rows.Add(Row("shop", "{shelf: [arena, past]}", id: "2"));
        Assert.Equal("arena+duel Mapped", bench.Decide().Games);
        Assert.Equal("arena+duel+sieges Mapped", bench.Decide(Found with { Name = "Siege Box" }).Games);
        Assert.Equal("arena+chess+duel+sieges Mapped", bench.Decide(Found with { Name = "Siege: Checkmate" }).Games);
        Assert.Equal("sieges Code", new Bench { Tables = [Maker] }.Decide(Found with { Name = "Siege Box" }).Games);
        Assert.Equal("other Stated", new Bench { Tables = Shops, Rows = [Row("shop", "{shelf: misc}")] }.Decide(In("other", Basis.Stated)).Games); // a statement that is confirmed stays one
        Assert.Equal(["gameSystem-disagreement: catalog says chess (stated); shop shelf~arena; shelf~duel; iron name~^siege says arena+duel+sieges"],
            bench.Decide(In("chess", Basis.Stated) with { Name = "Siege Box" }).Conflicts);
    }

    [Fact]
    public void The_makers_code_is_a_guess_that_yields()
    {
        var bench = new Bench { Tables = [.. Shops, Maker] };
        var coded = Found with { ProductCode = "77" };
        Assert.Equal("sieges Code", bench.Decide(coded).Games); // the first clause alone
        Assert.Equal("duel Classified", bench.Decide(coded with { GameSystems = ["duel"], GameSystemsBasis = Basis.Classified }).Games);
        Assert.Empty(bench.Decide(coded with { GameSystems = ["sieges"], GameSystemsBasis = Basis.Classified }).Conflicts);
        bench.Rows.Add(Row("shop", "{gameSystem: duel}"));
        var stated = bench.Decide(coded with { GameSystems = ["duel"], GameSystemsBasis = Basis.Stated });
        Assert.Equal("duel Stated", stated.Games);
        Assert.Equal(["gameSystem-disagreement: catalog says duel (stated); iron code~^[78] says sieges"], stated.Conflicts);
        bench.Rows[0] = Row("shop", "{shelf: arena}");
        Assert.Equal("arena Mapped", bench.Decide(coded).Games);
        bench.Rows[0] = Row("shop", "{shelf: [dice, arena]}");
        Assert.Equal(" NotApplicable", bench.Decide(coded).Games);
    }

    [Theory]
    [InlineData("listed 2014-01-01 last 2015-01-01", null, "duel Code")]
    [InlineData("listed 2014-01-01 withdrawn 2015-01-01", null, "duel Code")]
    [InlineData("last 2015-07-03", null, "duel Code")]
    [InlineData("listed 2014-01-01 last 2015-07-04", null, "arena+duel Code")]
    [InlineData("released 2015-07-03", null, "arena+duel Code")] // it is still sold
    [InlineData("released 2015-07-04", null, "arena Code")]
    [InlineData("last 2016-01-01", null, "arena Code")] // whether it is so old nobody knows
    [InlineData("", null, "arena Code")]
    [InlineData("listed 2014-01-01", "arena", "arena+duel Mapped")] // the shelf of today does not know the old game
    [InlineData("released 2016-01-01", "arena", "arena Mapped")]
    public void A_code_that_two_games_had_is_read_by_the_day(string days, string? shelf, string games)
    {
        const string Dated = """
            manufacturer: iron
            clauses:
              - {codeMatches: '^7', goneBy: 2015-07-04, gameSystems: [duel]}
              - {codeMatches: '^7', soldThrough: 2015-07-04, gameSystems: [arena, duel]}
              - {codeMatches: '^7', gameSystems: [arena]}
            """;
        var said = days.Split(' ', StringSplitOptions.RemoveEmptyEntries).Chunk(2).ToDictionary(pair => pair[0], pair => (DateOnly?)DateOnly.ParseExact(pair[1], "yyyy-MM-dd"), StringComparer.Ordinal);
        var product = Found with
        {
            ProductCode = "7", ReleaseDate = said.GetValueOrDefault("released"), FirstListed = said.GetValueOrDefault("listed"), LastListed = said.GetValueOrDefault("last"), WithdrawnDate = said.GetValueOrDefault("withdrawn"),
        };
        Assert.Equal(games, new Bench { Tables = [.. Shops, Dated], Rows = shelf is null ? [] : [Row("shop", $"{{shelf: {shelf}}}")] }.Decide(product).Games);
    }

    [Fact]
    public void A_shelf_for_any_game_silences_the_shelves_but_not_the_name()
    {
        var bench = new Bench { Tables = [.. Shops, Maker], Rows = [Row("shop", "{shelf: [arena, duel, future, dice]}"), Row("old", "{shelf: arena}")] };
        Assert.Equal((" NotApplicable", " NotApplicable"), (bench.Decide().Games, bench.Decide().Settings));
        var decided = bench.Decide(Found with { GameSystemsBasis = Basis.Override, SettingsBasis = Basis.Override });
        Assert.Equal((" Override", " Override"), (decided.Games, decided.Settings));
        Assert.Equal("sieges Code", bench.Decide(Found with { Name = "Siege Dice" }).Games);
        Assert.Equal("duel Stated", bench.Decide(In("duel", Basis.Stated)).Games);
        Assert.Empty(bench.Decide(In("duel", Basis.Stated)).Conflicts);
        // One row on such a shelf is enough, and a veto is about games and not about this.
        Assert.Equal(" NotApplicable", new Bench { Tables = [Shops[1] + "\nnoneOf: [{nameMatches: fake, blocks: [gameSystems]}]"], Rows = [Row("shop", "{shelf: dice}", name: "Fake")] }.Decide().Games);
        Assert.Equal(" NotApplicable", new Bench { Tables = Shops, Rows = [Row("shop", "{shelf: arena}"), Row("shop", "{shelf: dice}", id: "2")] }.Decide().Games);
        // A better placed source that names a game or a setting is believed.
        bench.Rows.Add(Row("maker", "{shelf: duel}"));
        Assert.Equal("duel Mapped", bench.Decide().Games);
        var placed = new Bench { Tables = Shops, Rows = [Row("maker", "{shelf: future}"), Row("shop", "{shelf: [arena, dice]}")] }.Decide();
        Assert.Equal((" Setting", "future Mapped"), (placed.Games, placed.Settings));
        Assert.Equal(" NotApplicable", new Bench { Tables = [Maker] }.Decide(Found with { ProductCode = "9" }).Games);
    }

    [Theory]
    [InlineData("shop", "shop", null, true)] // a shop's word and its shelf are one answer
    [InlineData("maker", "shop", null, true)]
    [InlineData("shop", "maker", null, false)]
    [InlineData("shop", "maker shop2", null, true)] // one that is believed no more is enough
    [InlineData("maker", "shop", "{gameSystem: duel}", false)] // what it says of every row is no statement
    public void The_stated_game_joins_when_the_shelf_is_believed_as_much(string shelf, string states, string? defaults, bool joins)
    {
        var decided = new Bench { Tables = Shops, Rows = [Row(shelf, "{shelf: arena}"), .. states.Split(' ').Select(source => Row(source, "{gameSystem: duel}", id: "2", defaults: defaults))] }.Decide(In("duel", Basis.Stated));
        Assert.Equal(joins ? "arena+duel Mapped" : "duel Stated", decided.Games);
        Assert.Equal(joins ? 0 : 1, decided.Conflicts.Count);
    }

    [Fact]
    public void The_makers_word_in_the_name_is_believed_as_much_as_the_maker()
    {
        var bench = new Bench { Tables = [.. Shops, Maker], Rows = [Row("maker", "{gameSystem: duel}"), Row("shop", "{shelf: arena}")] };
        Assert.Equal("arena+duel+sieges Mapped", bench.Decide(In("duel", Basis.Stated) with { Name = "Siege Box" }).Games);
    }

    [Fact]
    public void A_guess_goes_where_the_makers_code_names_no_game_and_its_setting_stays()
    {
        var decided = new Bench { Tables = [Maker] }.Decide(In("duel", Basis.Classified) with { ProductCode = "8", Faction = "elves" });
        Assert.Equal((" Setting", "past Derived", "elves"), (decided.Games, decided.Settings, decided.Product.Faction));
        Assert.Equal("duel Stated", new Bench { Tables = [Maker] }.Decide(In("duel", Basis.Stated) with { ProductCode = "8" }).Games);
    }

    [Theory]
    [InlineData("", "", Basis.Unknown, "past Mapped", null)]
    [InlineData("", "future", Basis.Override, "future Override", null)]
    [InlineData("", "future", Basis.Derived, "future Derived", "catalog says future (derived); shop shelf~past says past")]
    [InlineData("other", "", Basis.Unknown, "past Mapped", null)] // a word for all other games places nothing
    [InlineData("duel", "", Basis.Unknown, "past Derived", null)]
    [InlineData("arena", "", Basis.Unknown, "future Derived", "the games say future; shop shelf~past says past")]
    [InlineData("chess", "", Basis.Unknown, " NotApplicable", null)]
    public void The_settings_follow_from_the_games_and_a_shelf_helps_where_there_is_none(string games, string settings, Basis basis, string after, string? conflict)
    {
        var found = In(games, games == "" ? Basis.Unknown : Basis.Stated) with { Settings = [.. settings.Split('+', StringSplitOptions.RemoveEmptyEntries)], SettingsBasis = basis };
        var decided = new Bench { Tables = Shops, Rows = [Row("shop", "{shelf: past}")] }.Decide(found);
        Assert.Equal(after, decided.Settings);
        Assert.Equal(conflict is null ? [] : [$"setting-disagreement: {conflict}"], decided.Conflicts);
    }

    [Fact]
    public void The_makers_code_gives_a_setting_where_no_shelf_does()
    {
        var bench = new Bench { Tables = [.. Shops, Maker] };
        Assert.Equal(("past Code", " Setting"), (bench.Decide(Found with { ProductCode = "5" }).Settings, bench.Decide(Found with { ProductCode = "5" }).Games));
        bench.Rows.Add(Row("shop", "{shelf: future}"));
        Assert.Equal("future Mapped", bench.Decide(Found with { ProductCode = "5" }).Settings);
        Assert.Equal("future Mapped", bench.Decide(Found with { ProductCode = "9" }).Settings); // a code for no game takes no setting away
        bench.Rows[0] = Row("shop", "{shelf: dice}");
        Assert.Equal(" NotApplicable", bench.Decide(Found with { ProductCode = "5" }).Settings);
        Assert.Equal("future Override", bench.Decide(Found with { Settings = ["future"], SettingsBasis = Basis.Override }).Settings);
        bench.Rows[0] = Row("shop", "{shelf: [past, future]}");
        Assert.Equal("future+past Mapped", bench.Decide().Settings);
    }

    [Fact]
    public void An_army_is_decided_by_a_person_then_by_what_was_stated_then_by_a_shelf()
    {
        var bench = new Bench { Tables = Shops, Rows = [Row("shop", "{shelf: red}")] };
        Assert.Equal("red-knights", bench.Decide().Product.Faction);
        Assert.Equal("elves", bench.Decide(Found with { Faction = "elves" }).Product.Faction);
        Assert.Equal("elves", new Bench { Tables = [Maker] }.Decide(Found with { ProductCode = "4" }).Product.Faction);
        var decided = new Bench { Tables = Shops, Rows = bench.Rows, Overrides = "{iron/1: {faction: null}}" };
        Assert.Null(decided.Decide().Product.Faction);
        // A pot, a bare base and a spare part are for any army.
        Assert.Null(bench.Decide(Found with { Category = "paint", CategoryBasis = Basis.Stated, Faction = "elves" }).Product.Faction);
        Assert.All([Role.Basing, Role.Build], role => Assert.Null(bench.Decide(Found with { Category = "hobby-auxiliary", CategoryBasis = Basis.Stated, Role = role, RoleBasis = Basis.Stated }).Product.Faction));
        Assert.Equal("elves", decided.Decide(Found with { Category = "paint", CategoryBasis = Basis.Stated, Faction = "elves" }).Product.Faction);
    }
}
