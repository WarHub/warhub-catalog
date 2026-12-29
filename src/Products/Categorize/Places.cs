using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>Where a product belongs: its games, its army and its settings. What it has is added to and not replaced; a contradiction is for people.</summary>
internal sealed class Places(Taxonomy taxonomy, Membership membership, ProductOverrides decided)
{
    private readonly Dictionary<string, Armies> armies = taxonomy.Armies.ToDictionary(file => file.Key, file => new Armies(file.Value, taxonomy.Factions), StringComparer.Ordinal);

    /// <summary>
    /// The games of the shop's shelves together with those that the maker prints in the name. The maker's codes only say what
    /// a product probably is, so they speak where nothing else does. But a day is no guess: no shelf of today knows an old game.
    /// </summary>
    public Product Games(Product product, Subject subject)
    {
        // The maker's table can say that a code names no game, as for a novel. Then a guess is wrong.
        if (product.GameSystemsBasis == Basis.Classified && subject.MakersTable?.IsSilenced(Question.GameSystems) == true)
            product = product with { GameSystems = [], GameSystemsBasis = Basis.Unknown };

        var inName = (subject.MakersTable?.All(Question.GameSystems) ?? []).Where(answer => answer.Clause.NameMatches is not null || answer.Clause.IsDated);
        List<Answer> claim = [.. OfBestSource(subject, Question.GameSystems), .. inName];
        var isGuess = claim.Count == 0;
        if (isGuess && !IsGeneric(subject) && subject.MakersTable?.First(Question.GameSystems) is { } byCode) claim.Add(byCode);
        if (claim.Count == 0) return product;

        var games = claim.SelectMany(answer => answer.Clause.GameSystems);
        // A game that is stated counts with them, unless all who state it are believed more than anybody here: then it stands against them.
        if (!isGuess && StatedGame(product, subject) is { } stated && claim.Min(answer => answer.Rank) <= stated.Rank) games = games.Append(stated.Game);
        var proposed = Join.Sorted(games);
        // The word for all games yields to any game, and a guess from the name to what a shelf or the box says.
        var yields = product.GameSystems.All(game => taxonomy.Games[game].CatchAll) || (product.GameSystemsBasis == Basis.Classified && !isGuess);
        return Takes(subject, "gameSystem-disagreement", product.GameSystems, product.GameSystemsBasis, proposed, claim, yields)
            ? product with { GameSystems = proposed, GameSystemsBasis = claim[0].Basis }
            : product;
    }

    /// <summary>The game that the product has from a source's own words, and the least believed of the sources that state it.</summary>
    private (string Game, SourceKind Rank)? StatedGame(Product product, Subject subject)
    {
        if (product.GameSystemsBasis != Basis.Stated || product.GameSystems is not [var game] || taxonomy.Games[game].CatchAll) return null;
        return subject.Rows.LastOrDefault(row => Statements.HintOf(row, "gameSystem").Text == game) is { } row ? (game, row.Speaker) : null;
    }

    /// <summary>A pot, a bare base and a spare part are for any army, whatever word the name borrows: "Contrast: Ork Flesh".</summary>
    public Product Army(Product product, Subject subject)
    {
        if (decided.Products.GetValueOrDefault(product.Id)?.Decides("faction") == true) return product;
        if (product.Category == "paint" || product.Role is Role.Basing or Role.Build) return product with { Faction = null };
        var stated = product.Faction ?? subject.First(Question.Faction)?.Clause.Faction;
        return product with { Faction = armies.TryGetValue(product.Manufacturer, out var tree) ? tree.Of(product, subject.Rows, stated) : stated };
    }

    /// <summary>The settings follow from the games. Only of a product without one, such as a novel, are the tables asked.</summary>
    public Product Settings(Product product, Subject subject)
    {
        var claim = OfBestSource(subject, Question.Settings);
        if (claim.Count == 0 && !IsGeneric(subject) && subject.MakersTable?.First(Question.Settings) is { } byCode) claim = [byCode];
        if (claim.Count == 0) return product;
        var proposed = Join.Sorted(claim.SelectMany(answer => answer.Clause.Settings));
        if (membership.HasGame(product))
        {
            var derived = taxonomy.SettingsOf(product.GameSystems);
            if (derived.Count > 0 && proposed.Except(derived, StringComparer.Ordinal).Any())
                subject.Report("setting-disagreement", $"the games say {string.Join('+', derived)}; {Why(claim)} says {string.Join('+', proposed)}");
            return product;
        }
        return Takes(subject, "setting-disagreement", product.Settings, product.SettingsBasis, proposed, claim, yields: false)
            ? product with { Settings = proposed, SettingsBasis = claim[0].Basis }
            : product;
    }

    /// <summary>A table can say that a product is for no game and no setting. Against any that it has this says nothing.</summary>
    public static Product Nowhere(Product product, Subject subject)
    {
        if (product.GameSystems.Count > 0 || product.Settings.Count > 0 || !(IsGeneric(subject) || subject.MakersTable?.IsGeneric == true)) return product;
        return product with
        {
            GameSystemsBasis = product.GameSystemsBasis == Basis.Override ? Basis.Override : Basis.NotApplicable,
            SettingsBasis = product.SettingsBasis == Basis.Override ? Basis.Override : Basis.NotApplicable,
        };
    }

    /// <summary>Whether the best placed source that says anything about games or settings says that there are none.</summary>
    private static bool IsGeneric(Subject subject)
    {
        var speaker = subject.SourceTables.FirstOrDefault(table => table.IsGeneric || table.First(Question.GameSystems) is not null || table.First(Question.Settings) is not null)?.Table;
        return subject.SourceTables.Any(table => table.Table == speaker && table.IsGeneric);
    }

    /// <summary>All that the shelves of the best placed source say, for a kit can be for two games. A row on a shelf for any game says nothing.</summary>
    private static List<Answer> OfBestSource(Subject subject, Question question)
    {
        if (IsGeneric(subject)) return [];
        var answers = subject.SourceTables.Where(table => !table.IsGeneric).SelectMany(table => table.All(question)).ToList();
        return [.. answers.Where(answer => answer.Who == answers[0].Who)];
    }

    /// <summary>
    /// Whether the proposal is written: when it adds to what is there, or when that <paramref name="yields"/>. Another one is
    /// reported, but not against a person's decision.
    /// </summary>
    private static bool Takes(Subject subject, string type, IReadOnlyList<string> now, Basis? basis, IReadOnlyList<string> proposed, List<Answer> claim, bool yields)
    {
        var isNew = proposed.Except(now, StringComparer.Ordinal).Any();
        var isLost = now.Except(proposed, StringComparer.Ordinal).Any();
        // A guess that the shelves confirm is written again, because it rests on them now.
        if (basis == Basis.Override || (!isNew && !isLost && basis != Basis.Classified)) return false;
        if (yields || (isNew && !isLost)) return true;
        if (isNew || isLost) subject.Report(type, $"catalog says {string.Join('+', now.Order(StringComparer.Ordinal))} ({Json.WordOf(basis!.Value)}); {Why(claim)} says {string.Join('+', proposed)}");
        return false;
    }

    private static string Why(IEnumerable<Answer> claim) =>
        string.Join("; ", claim.GroupBy(answer => answer.Who, StringComparer.Ordinal).Select(who => $"{who.Key} {string.Join("; ", Join.Sorted(who.Select(answer => answer.Clause.ToString())))}"));
}
