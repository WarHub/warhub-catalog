using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>
/// Names for comparing. A shop that sells many games writes the game or the maker before the name: "Necromunda: Goliath Dice"
/// at one is "Goliath Dice" at the other, and never "Blood Bowl: Goliath Dice".
/// </summary>
internal sealed class Titles(Taxonomy taxonomy)
{
    private readonly List<(string Words, string Game)> games = LongestFirst(taxonomy.Games.Values
        .SelectMany(game => new[] { game.Slug, Slug.Product(game.Label) }.Distinct(StringComparer.Ordinal), (game, words) => (words, game.Slug)));
    private readonly Dictionary<string, List<(string Words, string Game)>> makers = taxonomy.Makers.Values
        .ToDictionary(maker => maker.Slug, maker => LongestFirst(maker.VendorNames.Prepend(maker.Name).Select(name => (Slug.Product(name), ""))), StringComparer.Ordinal);

    public Title Of(Listing row)
    {
        var whole = Slug.Product(row.Name);
        var (name, game) = (whole, "");
        while (games.Concat(makers.GetValueOrDefault(row.Maker!, [])).FirstOrDefault(before => name.StartsWith($"{before.Words}-", StringComparison.Ordinal)) is { Words: { } words } found)
            (name, game) = (name[(words.Length + 1)..], found.Game.Length > 0 ? found.Game : game);
        return new(whole, name, game);
    }

    private static List<(string, string)> LongestFirst(IEnumerable<(string Words, string)> names) => [.. names.OrderByDescending(name => name.Words.Length).ThenBy(name => name.Words, StringComparer.Ordinal)];
}

/// <param name="Name">What is left when the game and the maker are taken off the beginning.</param>
/// <param name="Game">The game that stood there, or nothing.</param>
internal readonly record struct Title(string Whole, string Name, string Game)
{
    public bool IsOf(Title other) => Name == other.Name && (Game == other.Game || Game.Length == 0 || other.Game.Length == 0);
}
