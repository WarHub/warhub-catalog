using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products.Tests;

public class MembershipTests
{
    private static readonly Membership Membership = new(new Bench().Taxonomy);

    private static string Settled(Product product)
    {
        var settled = Membership.Settle(product);
        return $"{string.Join('+', settled.GameSystems)} {settled.GameSystemsBasis}, {string.Join('+', settled.Settings)} {settled.SettingsBasis}";
    }

    [Theory]
    [InlineData("sieges,arena", "future+past Derived")]
    [InlineData("sieges,duel,other", "past Derived")]
    [InlineData("chess", " NotApplicable")]
    public void The_settings_follow_from_the_games(string games, string settings)
    {
        var product = Bench.Found with { GameSystems = games.Split(','), GameSystemsBasis = Basis.Stated, Settings = ["old"], SettingsBasis = Basis.Mapped };
        Assert.Equal($"{games.Replace(',', '+')} Stated, {settings}", Settled(product));
        Assert.EndsWith(", old Override", Settled(product with { SettingsBasis = Basis.Override }), StringComparison.Ordinal);
    }

    [Fact]
    public void A_product_with_a_setting_and_no_game_belongs_to_the_setting()
    {
        var novel = Bench.Found with { Settings = ["past"], SettingsBasis = Basis.Mapped };
        Assert.Equal(" Setting, past Mapped", Settled(novel));
        Assert.Equal(" Override, past Mapped", Settled(novel with { GameSystemsBasis = Basis.Override }));
        Assert.Equal("other Stated, past Mapped", Settled(novel with { GameSystems = ["other"], GameSystemsBasis = Basis.Stated }));
    }

    [Theory]
    [InlineData("miniatures", "Box", Basis.Unknown)]
    [InlineData("paint", "Red", Basis.NotApplicable)]
    [InlineData("paint-set", "Red and Blue", Basis.NotApplicable)]
    [InlineData("hobby-auxiliary", "Brush", Basis.NotApplicable)]
    [InlineData("paint-set", "ARENA: Paints + Tools", Basis.Unknown)] // it names a game
    [InlineData("paint", "Arena Red 18ml", Basis.NotApplicable)] // but this is one colour
    [InlineData("paint", "Arena Red (6-pack)", Basis.NotApplicable)]
    [InlineData("paint", "Arena Red x6", Basis.NotApplicable)]
    [InlineData("paint", "Arena Spray Red", Basis.NotApplicable)]
    [InlineData("paint", "Arenas Red", Basis.NotApplicable)] // a whole word only
    public void A_paint_without_a_game_needs_none(string category, string name, Basis basis)
    {
        var product = Bench.Found with { Category = category, Name = name };
        Assert.Equal($" {basis},  {basis}", Settled(product));
        Assert.Equal($"other Stated,  {basis}", Settled(product with { GameSystems = ["other"], GameSystemsBasis = Basis.Stated }));
        Assert.Equal(" NotApplicable,  Override", Settled(product with { GameSystemsBasis = Basis.NotApplicable, SettingsBasis = Basis.Override }));
    }
}
