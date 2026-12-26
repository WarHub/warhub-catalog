using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>Which release took the place of which.</summary>
internal static class Successors
{
    /// <summary>
    /// A new code for a pot of another release leads from the one to the other. Where no code does, the dates may tell the order.
    /// Two successors are none, because nothing says which of them is right.
    /// </summary>
    public static void Find(IReadOnlyList<Pot> pots, ISet<string> refused)
    {
        var potOf = pots.SelectMany(pot => pot.Codes, (pot, code) => (code.Number, Pot: pot))
            .ToDictionary(held => held.Number, held => held.Pot, StringComparer.Ordinal);
        var byCode = pots.SelectMany(pot => pot.Codes)
            .SelectMany(code => code.Replaced, (code, old) => (Older: potOf.GetValueOrDefault(old), Newer: potOf[code.Number]))
            .Where(link => link.Older is not null && link.Older != link.Newer && !GoesBack(link.Older, link.Newer))
            .Distinct().ToLookup(link => link.Older!, link => link.Newer);
        var byDate = pots.GroupBy(pot => (pot.Brand, pot.ShortCode)).SelectMany(paint => ByDate([.. paint], refused))
            .ToDictionary(link => link.Older, link => link.Newer);
        foreach (var pot in pots)
        {
            var newer = byCode[pot].ToList();
            if (newer.Count < 2) pot.Successor = newer.FirstOrDefault() ?? byDate.GetValueOrDefault(pot);
            else refused.Add($"{pot} got new codes as {string.Join(" and as ", newer)}, so it has no successor");
        }
        foreach (var pot in pots.Where(FollowsItself).ToList())
        {
            refused.Add($"{pot} leads by way of {pot.Successor} back to itself, so it has no successor");
            pot.Successor = null;
        }
    }

    public static Succession Reason(Pot older, Pot newer) =>
        older.Brand != newer.Brand ? Succession.Relabel : older.Set != newer.Set ? Succession.Range : Succession.Resize;

    /// <summary>For two weeks Games Workshop sold a paint under its new label, then under the old one again. That made nothing older.</summary>
    private static bool GoesBack(Pot older, Pot newer) => older.Brand == GwRoster.Warhammer && newer.Brand == GwRoster.Citadel;

    /// <summary>
    /// In one set, a size follows another when it began later and the other is withdrawn. A set follows another only when the
    /// register withdrew the last size of the one before it introduced the first size of the other.
    /// </summary>
    private static IEnumerable<(Pot Older, Pot Newer)> ByDate(IReadOnlyList<Pot> paint, ISet<string> refused)
    {
        var sets = paint.GroupBy(pot => pot.Set, StringComparer.Ordinal)
            .Select(set => set.OrderBy(pot => pot.Began).ToList()).OrderBy(set => set[0].Began).ToList();
        var inTurn = sets.Where(set => Neighbours(set).All(pair =>
            pair.Older.Withdrawal is not null && pair.Newer.Began is { } began && !(pair.Older.Began >= began))).ToList();
        var between = Neighbours(sets).Select(pair => (Older: pair.Older[^1], Newer: pair.Newer[0])).ToList();
        var areSetsInTurn = inTurn.Count == sets.Count && between.All(pair => pair.Older.Withdrawal?.Date <= pair.Newer.Introduced);
        if (!areSetsInTurn) refused.Add($"nothing says in which order these came: {string.Join(", ", paint)}");
        return inTurn.SelectMany(Neighbours).Concat(areSetsInTurn ? between : []);
    }

    private static IEnumerable<(T Older, T Newer)> Neighbours<T>(IReadOnlyList<T> inOrder) => inOrder.Zip(inOrder.Skip(1));

    private static bool FollowsItself(Pot pot)
    {
        var seen = new HashSet<Pot>();
        for (var next = pot.Successor; next is not null && seen.Add(next); next = next.Successor)
            if (next == pot) return true;
        return false;
    }
}
