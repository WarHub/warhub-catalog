using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>In which language a product is, and which products are one in several languages.</summary>
public static class Editions
{
    public static IReadOnlyList<Product> Link(IReadOnlyList<Product> products, Taxonomy taxonomy, ProductOverrides decided)
    {
        var names = new Names(taxonomy.Languages.Values);
        var apart = taxonomy.Makers.Values.Where(maker => maker.NumberedApart is not null).ToDictionary(maker => maker.Slug, maker => DataPattern.Whole(maker.NumberedApart!), StringComparer.Ordinal);
        var ids = products.Select(product => product.Id).ToHashSet(StringComparer.Ordinal);
        var read = products.Select(product => (Product: product, Said: names.Read(product.Name), Coded: OfCode(product))).ToList();
        // By maker and name: the products that have the same but for the language. The English one stands for all.
        var sisters = read.Where(one => one.Coded is null).ToLookup(one => (one.Product.Manufacturer, NameKey.Letters(one.Said.Name)));
        var linked = read.Select(one =>
        {
            var (product, said, coded) = one;
            if (coded is not null)
            {
                var other = coded.Of is null ? null : $"{product.Manufacturer}/{coded.Of}{product.ProductCode![coded.Of.Length..]}";
                return With(product, coded.Language, other is not null && ids.Contains(other) && apart.GetValueOrDefault(product.Manufacturer)?.IsMatch(product.ProductCode!) != true ? other : null);
            }
            if (said.Language is null) return product;
            var family = sisters[(product.Manufacturer, NameKey.Letters(said.Name))].ToList();
            // A model of a Frenchman is in no language. A book is, and so is a box that is there without the word, too.
            if (product.Category is not ("book" or "cards") && !family.Exists(sister => sister.Said.Language is null)) return product;
            var main = family.Where(sister => sister.Said.Language is null or "en").ToList();
            return With(product, said.Language, said.Language != "en" && main is [var english] ? english.Product.Id : null);
        }).ToList();
        DataException.ThrowIfAny([.. linked.Where(product => product.VariantOf is { } id && !ids.Contains(id))
            .Select(product => new Problem($"data/{DataFolder.ProductOverridesFile}", null, $"{product.Id}: there is no product {product.VariantOf} that it could be a variant of"))]);
        var mains = linked.ToDictionary(product => product.Id, StringComparer.Ordinal);
        var translated = linked.Where(product => product.Language is not null).Select(product => product.VariantOf).OfType<string>().ToHashSet(StringComparer.Ordinal);
        return
        [
            .. linked.Select(product => product.VariantOf is { } id ? LikeMain(product, mains[id], field => IsDecided(product, field)) : product)
                .Select(product => product.Language is null && translated.Contains(product.Id) ? With(product, "en", null) : product),
        ];

        bool IsDecided(Product product, string field) => decided.Products.GetValueOrDefault(product.Id)?.Decides(field) == true;

        Product With(Product product, string? language, string? variantOf) => product with
        {
            Language = IsDecided(product, "language") ? product.Language : product.Language ?? language,
            VariantOf = IsDecided(product, "variantOf") ? product.VariantOf : product.VariantOf ?? variantOf,
        };

        Edition? OfCode(Product product) => product.ProductCode is { } code
            ? taxonomy.Makers[product.Manufacturer].Editions.Where(edition => code.StartsWith(edition.Key, StringComparison.Ordinal)).Select(edition => edition.Value).FirstOrDefault() : null;
    }

    /// <summary>What the English edition is and is for, this one is too. More is known of it: the rules read English, and so do we the shops.</summary>
    private static Product LikeMain(Product product, Product main, Func<string, bool> isDecided)
    {
        if (main.Category is not null && !isDecided("category"))
        {
            product = product with { Category = main.Category, CategoryBasis = main.CategoryBasis };
            if (!isDecided("role")) product = product with { Role = main.Role, RoleBasis = main.RoleBasis };
            if (!isDecided("packaging")) product = product with { Packaging = main.Packaging };
        }
        if (main.GameSystems.Count > 0 && !isDecided("gameSystems"))
        {
            product = product with { GameSystems = main.GameSystems, GameSystemsBasis = main.GameSystemsBasis };
            if (!isDecided("settings")) product = product with { Settings = main.Settings, SettingsBasis = main.SettingsBasis };
            if (!isDecided("faction")) product = product with { Faction = main.Faction };
        }
        // The maker's lists have every edition, but its shop is read in English only.
        return product.StatusBasis == Witness.Unverified && main.Status == Status.Current ? product with { Status = Status.Current, StatusBasis = Witness.Edition } : product;
    }

    /// <summary>Finds the language at the end of a name: <c>(English)</c>, <c>– Deutsch</c>, <c>(German Edition)</c>.</summary>
    private sealed class Names(IEnumerable<Language> languages)
    {
        private readonly Dictionary<string, string> slugs = languages.SelectMany(language => language.Words, (language, word) => (word, language.Slug)).ToDictionary(StringComparer.OrdinalIgnoreCase);
        private readonly Regex tail = DataPattern.Find($@"\s*(?:\((?<word>{Any(languages)})(?: (?:edition|version|language))?\)|\s[-–] ?(?<word>{Any(languages)})(?: (?:edition|version|language))?)\z", ignoreCase: true);

        public (string Name, string? Language) Read(string name) =>
            tail.Match(name) is { Success: true } found ? (name[..found.Index], slugs[found.Groups["word"].Value]) : (name, null);

        private static string Any(IEnumerable<Language> languages) => string.Join('|', languages.SelectMany(language => language.Words).Select(Regex.Escape));
    }
}
