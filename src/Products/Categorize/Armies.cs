using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>
/// Which army a product is for, from every shelf its maker has it on. The armies are a tree, and a place in it is written as
/// the path from the root, <c>chaos/armies-of-chaos/death-guard/</c>, so one place is in another when its path begins with it.
/// The root, which is empty, holds everything: whoever says nothing says the root.
/// </summary>
internal sealed class Armies
{
    private readonly ArmiesFile file;
    private readonly IReadOnlyDictionary<string, string> labels;
    private readonly List<(string Slug, string Place)> places = [];

    public Armies(ArmiesFile file, IReadOnlyDictionary<string, string> labels)
    {
        (this.file, this.labels) = (file, labels);
        Plant(file.Tree, "");
    }

    private void Plant(ArmyTree tree, string above)
    {
        foreach (var (slug, parts) in tree.Armies)
        {
            places.Add((slug, $"{above}{slug}/"));
            Plant(parts, $"{above}{slug}/");
        }
    }

    /// <summary>
    /// What is known so far. A product on the shelves of several armies is for all that hold them, unless a source that says
    /// less names one of them; on their common shelf as well, there is nothing to choose.
    /// </summary>
    /// <param name="Choice">Null: a later source may name any place in this one. A list: only one in these. An empty list: none.</param>
    private sealed record Known(string Place, IReadOnlyList<string>? Choice = null)
    {
        /// <summary>A later answer narrows or chooses, and never moves.</summary>
        public Known Then(Known next) => (Choice ?? [Place]).Any(place => IsIn(next.Place, place)) ? next : this;
    }

    /// <param name="stated">The army that another shop or a table names.</param>
    public string? Of(Product product, IReadOnlyList<Listing> rows, string? stated)
    {
        var known = new Known("");
        foreach (var (source, shelves) in file.Sources) known = known.Then(OnShelves(shelves, rows.Where(row => row.Source.Id == source)));
        known = known.Then(new(PlaceOfCode(product)));
        if (known.Choice is null)
        {
            // An army that stands in several places does not say where.
            if (places.Where(army => army.Slug == stated).ToList() is [var only] && IsIn(only.Place, known.Place)) known = new(only.Place);
            if (known.Place == "") return stated;
        }
        var name = product.Name.Replace('’', '\'');
        var inName = places.Where(army => army.Place != known.Place && IsIn(army.Place, known.Place) && DataPattern.Words(labels[army.Slug]).IsMatch(name))
            .Select(army => army.Place).ToList();
        var place = Common(inName) is { Length: > 0 } narrower ? narrower : known.Place;
        return place.Split('/') is [.., var army, _] ? army : null;
    }

    private Known OnShelves(ArmyShelves rules, IEnumerable<Listing> rows)
    {
        var shelves = rows.SelectMany(row => row.Stated.Hints[rules.Hint].Texts).Select(Html.Spaced).Distinct(StringComparer.Ordinal).ToList();
        // "Chaos" is said again by "Chaos > Death Guard".
        var found = shelves.Where(shelf => !shelves.Any(other => other.StartsWith(shelf + rules.Separator, StringComparison.Ordinal))).Select(shelf => PlaceOfShelf(shelf, rules)).ToList();
        // Somewhere in a part says nothing beside an army in that part.
        var all = found.Where(shelf => shelf.IsArmy || (shelf.Place != "" && !found.Any(other => other.IsArmy && IsIn(other.Place, shelf.Place))))
            .Select(shelf => shelf.Place).Distinct(StringComparer.Ordinal).ToList();
        var narrowest = all.Where(place => !all.Any(other => other != place && IsIn(other, place))).ToList();
        var holder = Common(narrowest);
        if (narrowest.Count < 2) return new(holder);
        return new(holder, found.Any(shelf => shelf.IsArmy && shelf.Place == holder) ? [] : all);
    }

    /// <summary>The longest beginning of the shelf that the file names decides. A shelf for a kind of unit is no army, only somewhere in the part it is in.</summary>
    private (string Place, bool IsArmy) PlaceOfShelf(string shelf, ArmyShelves rules)
    {
        var steps = shelf.Split(rules.Separator);
        for (var depth = steps.Length; depth > 0; depth--)
        {
            var head = string.Join(rules.Separator, steps[..depth]);
            if (rules.As.TryGetValue(head, out var army)) return (FirstPlace(army), true);
            if (!rules.Under.TryGetValue(head, out var part)) continue;
            var named = depth == steps.Length ? null : part.Armies.Select(root => Labelled(steps[depth], FirstPlace(root))).FirstOrDefault(place => place is not null);
            if (named is not null) return (named, true);
            return (part.IsTheArmys ? FirstPlace(part.Armies[0]) : "", false);
        }
        return ("", false);
    }

    private string? Labelled(string word, string root) =>
        places.Where(army => IsIn(army.Place, root) && NameKey.Letters(labels[army.Slug]) == NameKey.Letters(word)).Select(army => army.Place).FirstOrDefault();

    /// <summary>A range of codes counts only for its own games: the same number was the Wood Elves in one and is another army in the next.</summary>
    private string PlaceOfCode(Product product) =>
        DataPattern.Find(file.Codes.Range).Match(product.ProductCode ?? "") is { Success: true } match
        && file.Codes.Armies.TryGetValue(match.Groups[1].Value, out var army)
        && file.Codes.Games.GetValueOrDefault(match.Groups[1].Value[..2], []).Intersect(product.GameSystems, StringComparer.Ordinal).Any()
            ? FirstPlace(army) : "";

    private string FirstPlace(string slug) => places.First(army => army.Slug == slug).Place;

    private static bool IsIn(string place, string other) => place.StartsWith(other, StringComparison.Ordinal);

    /// <summary>The narrowest place that holds them all.</summary>
    private static string Common(IReadOnlyList<string> places)
    {
        if (places.Count == 0) return "";
        var common = places[0];
        foreach (var place in places) common = common[..common.AsSpan().CommonPrefixLength(place)];
        return common[..(common.AsSpan().LastIndexOf('/') + 1)];
    }
}
