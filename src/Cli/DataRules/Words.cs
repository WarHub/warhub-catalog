using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli.DataRules;

/// <summary>
/// The files that people write name makers, sources, games, armies and kinds by their slugs. A name that nobody has either
/// goes into the catalog as it is, or is passed over without a word. The games of the tables and the armies of the trees are
/// compared where the taxonomy is read.
/// </summary>
public static class Words
{
    public static IEnumerable<Problem> AreKnown(DataFolder data)
    {
        var all = data.Taxonomy;
        var words = new Known(all.Makers.ContainsKey, data.Sources.ContainsKey, all.Games.ContainsKey, all.Settings.ContainsKey, all.Factions.ContainsKey,
            all.Words.Categories.Select(word => word.Slug).ToHashSet(StringComparer.Ordinal).Contains, all.Words.Packaging.Select(word => word.Slug).ToHashSet(StringComparer.Ordinal).Contains);
        IEnumerable<(string File, IEnumerable<string?> Unknown)> uses =
        [
            .. data.Sources.Values.Select(source => (DataFolder.SourceFile(source.Id), OfSource(source, words))),
            .. all.Tables.Values.Select(table => ($"catalog/taxonomy/category-rules/{table.About}.yaml", OfTable(table, words))),
            .. all.Mappings.Select(mapping => ($"catalog/mappings/{mapping.Key}.yaml", OfMapping(mapping.Key, mapping.Value, words))),
            .. all.Armies.Values.Select(armies => ($"catalog/taxonomy/armies/{armies.Manufacturer}.yaml", OfArmies(armies, words))),
            ("catalog/taxonomy/category-lexicon.yaml", all.Lexicon.Entries.Select(entry => words.Category(entry.Category))),
            (DataFolder.WordsFile, all.Words.Categories.Select(word => words.Category(word.MapsTo)).Concat(all.Words.Packaging.Select(word => words.Packaging(word.MapsTo)))),
            ("catalog/classifications/products.yaml", data.Classifications.Values.Select(product => words.Game(product.GameSystem))), // an army we do not know is none
            (DataFolder.MatchesFile, data.Matches.ReassignManufacturer.Values.Select(words.Maker).Concat(data.Matches.RejectEansByCode.Keys.Select(words.Source))),
            ("catalog/set-refs.yaml", data.SetRefs.Ranges.Keys.Select(words.Maker)),
            .. data.PaintMakers.Select(brand => ($"paints/makers/{brand.Key}.yaml", brand.Value.BoxesOf.Select(words.Maker))), // of some brands we have no products, and so no maker
            // The maker that a reader states goes in unread. For the other words of a product, `products` and `publish` ask.
            .. data.Products.Select(product => product.Manufacturer).Distinct(StringComparer.Ordinal).Select(maker => ($"{DataFolder.ProductsFolder}/{maker}.yaml", new[] { words.Maker(maker) }.AsEnumerable())),
        ];
        return uses.SelectMany(use => use.Unknown.OfType<string>().Distinct(StringComparer.Ordinal).Select(word => new Problem($"data/{use.File}", null, $"there is no {word}"))).Concat(RolesOfOneSide(all));
    }

    /// <summary>The rules are written for each role, so the program has a list of its own, and people read the other.</summary>
    private static IEnumerable<Problem> RolesOfOneSide(Taxonomy all)
    {
        var (known, listed) = (Enum.GetValues<Role>().Select(Core.Json.WordOf).ToList(), all.Words.Roles.Select(word => word.Slug).ToList());
        return known.Except(listed, StringComparer.Ordinal).Concat(listed.Except(known, StringComparer.Ordinal))
            .Select(role => new Problem($"data/{DataFolder.WordsFile}", null, $"the role '{role}' must stand here and in src/Core/Records/Vocabulary.cs"));
    }

    private static IEnumerable<string?> OfSource(Source source, Known words) =>
        source.Makes.Concat(source.MakerBySku.Values).Concat(source.MakerByVendor.Values).Select(words.Maker)
            .Append(words.Category(source.CrossoverToProducts?.Category)).Concat(source.CrossoverToProducts?.AnyOf.SelectMany(clause => OfClause(clause, words)) ?? []);

    private static IEnumerable<string?> OfTable(RuleTable table, Known words) =>
        table.Clauses.SelectMany(clause => OfClause(clause, words)).Append(table.Source is { } source ? words.Source(source) : words.Maker(table.Manufacturer));

    private static IEnumerable<string?> OfClause(Clause clause, Known words) =>
        clause.Settings.Select(words.Setting).Concat([words.Faction(clause.Faction), words.Category(clause.Category), words.Packaging(clause.Packaging)]);

    private static IEnumerable<string?> OfMapping(string source, Mapping mapping, Known words) =>
        mapping.GameSystem.Values.Select(words.Game).Concat(mapping.Faction.Values.Select(words.Faction)).Concat(mapping.Category.Values.Select(words.Category)).Append(words.Source(source));

    private static IEnumerable<string?> OfArmies(ArmiesFile file, Known words) =>
        file.Codes.Games.Values.SelectMany(games => games).Select(words.Game).Concat(file.Sources.Keys.Select(words.Source)).Append(words.Maker(file.Manufacturer));

    /// <summary>Each method gives what is wrong with a word, or null when it is known or absent.</summary>
    private sealed record Known(Func<string, bool> Makers, Func<string, bool> Sources, Func<string, bool> Games, Func<string, bool> Settings, Func<string, bool> Factions, Func<string, bool> Categories, Func<string, bool> Packagings)
    {
        public string? Maker(string? word) => Unknown("maker", word, Makers);
        public string? Source(string? word) => Unknown("source", word, Sources);
        public string? Game(string? word) => Unknown("game", word, Games);
        public string? Setting(string? word) => Unknown("setting", word, Settings);
        public string? Faction(string? word) => Unknown("army", word, Factions);
        public string? Category(string? word) => Unknown("category", word, Categories);
        public string? Packaging(string? word) => Unknown("packaging", word, Packagings);

        private static string? Unknown(string kind, string? word, Func<string, bool> isKnown) => word is null || isKnown(word) ? null : $"{kind} '{word}'";
    }
}
