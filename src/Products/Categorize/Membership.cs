using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>
/// What the games of a product say of its settings, and what it means that it has neither: a pot of paint is for no game,
/// of anything else it is not known. What a person or a source stated stays.
/// </summary>
public sealed partial class Membership(Taxonomy taxonomy)
{
    private readonly List<Regex> gameNames = [.. taxonomy.Games.Values.Select(game => DataPattern.Words(game.Label))];

    /// <summary>The word for all games without one of their own places nothing.</summary>
    public bool HasGame(Product product) => product.GameSystems.Any(game => !taxonomy.Games[game].CatchAll);

    public IReadOnlyList<string> SettingsOf(IEnumerable<string> games) => Join.Sorted(games.Select(game => taxonomy.Games[game].Setting).OfType<string>());

    public Product Settle(Product product)
    {
        if (HasGame(product))
        {
            var settings = SettingsOf(product.GameSystems);
            return product.SettingsBasis == Basis.Override ? product
                : product with { Settings = settings, SettingsBasis = settings.Count > 0 ? Basis.Derived : Basis.NotApplicable };
        }
        if (product.Settings.Count > 0)
            return product.GameSystems.Count > 0 || product.GameSystemsBasis == Basis.Override ? product : product with { GameSystemsBasis = Basis.Setting };
        return product with
        {
            GameSystemsBasis = product.GameSystems.Count > 0 ? product.GameSystemsBasis : WhyNone(product.GameSystemsBasis, product),
            SettingsBasis = WhyNone(product.SettingsBasis, product),
        };
    }

    // That a shelf is for no game was read off the shelf, and a guess from the name does not take it back.
    private Basis? WhyNone(Basis? now, Product product) =>
        now is Basis.Override or Basis.NotApplicable ? now : IsForAnyGame(product) ? Basis.NotApplicable : Basis.Unknown;

    /// <summary>"CONTRAST: BLACK LEGION (18ML)" is a colour, "Warhammer 40,000: Paints + Tools" a box for a game.</summary>
    private bool IsForAnyGame(Product product) =>
        product.Category is "paint" or "paint-set" or "hobby-auxiliary"
        && (OneColour().IsMatch(product.Name) || !gameNames.Any(game => game.IsMatch(product.Name)));

    [GeneratedRegex(@"[0-9]+\s*ml\b|\(\s*[0-9]+\s*[- ]?pack\s*\)|\bx\s?[0-9]+\b|\bspray\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex OneColour();
}
