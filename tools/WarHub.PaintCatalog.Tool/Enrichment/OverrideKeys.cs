using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Roster;

namespace WarHub.PaintCatalog.Tool.Enrichment;

/// <summary>
/// The <c>{Name}|{Set}</c> keys of one brand's overrides.yaml section, and which of them name a
/// record of a brand built from a roster. Such a record changes spelling: GW's storefront name
/// replaces the archived (Arcturus) one, which is kept in <c>formerNames</c>, and adoption moves a
/// record to its release's set. A key keeps naming the record it was written for:
///
/// <list type="number">
/// <item>its own exact <c>{Name}|{Set}</c>, as every other brand's records are named;</item>
/// <item>otherwise any key that names it by one of its names (the current one or a former one,
/// with its set), compared as <see cref="RosterAdoption.NameAndSet"/> compares them: normalized,
/// the set's <c>(discontinued)</c> suffix dropped, unless that key is another record's own exact
/// <c>{Name}|{Set}</c>, which stays that record's.</item>
/// </list>
///
/// Two keys naming one record are a mistake in the file, so <see cref="Find"/> returns every key it
/// finds and the caller refuses to choose.
/// </summary>
public sealed class OverrideKeys
{
    private readonly HashSet<string> keys;
    private readonly ILookup<string, string> byLoose;

    public OverrideKeys(IEnumerable<string> keys)
    {
        this.keys = new HashSet<string>(keys, StringComparer.Ordinal);
        byLoose = this.keys.Where(k => k.Contains('|')).ToLookup(Loose, StringComparer.Ordinal);
    }

    /// <summary>
    /// Every key naming the record called <paramref name="name"/> [<paramref name="set"/>], also
    /// known as <paramref name="alsoKnownAs"/>: its own exact key first, then the keys that name it
    /// loosely and that <paramref name="namesAnother"/> does not give to another record.
    /// </summary>
    public IReadOnlyList<string> Find(
        string name, string set, IEnumerable<(string Name, string Set)> alsoKnownAs, Func<string, bool>? namesAnother = null)
    {
        string own = Key(name, set);
        var found = new List<string>();
        if (keys.Contains(own))
            found.Add(own);
        IEnumerable<string> names = alsoKnownAs.Select(a => Loose(a.Name, a.Set)).Prepend(Loose(name, set));
        foreach (string key in names.SelectMany(n => byLoose[n]).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (key != own && namesAnother?.Invoke(key) != true)
                found.Add(key);
        }
        return found;
    }

    /// <summary>
    /// For a roster brand's records this run, whether a key is the own exact <c>{Name}|{Set}</c> of
    /// a record other than the one asking. A fresh roster record and the archived record holding its
    /// release are one record (they merge), so both answer to the release key; a record holding no
    /// release answers to its id.
    /// </summary>
    public static Func<Paint, string, bool> OwnedByAnother(IEnumerable<Paint> fresh, IEnumerable<PaintRecord> archived)
    {
        var owners = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        void Own(string key, string owner)
        {
            if (!owners.TryGetValue(key, out HashSet<string>? set))
                owners[key] = set = new HashSet<string>(StringComparer.Ordinal);
            set.Add(owner);
        }
        foreach (Paint p in fresh)
            Own(Key(p.Name, p.Set), Owner(p.ReleaseKey, p.Id, p.Name, p.Set));
        foreach (PaintRecord r in archived)
            Own(Key(r.Name, r.Details.Set), Owner(r.ReleaseKey, r.Id, r.Name, r.Details.Set));
        return (p, key) => owners.TryGetValue(key, out HashSet<string>? set)
            && set.Any(o => o != Owner(p.ReleaseKey, p.Id, p.Name, p.Set));
    }

    private static string Owner(string? releaseKey, string? id, string name, string set) =>
        !string.IsNullOrWhiteSpace(releaseKey) ? "release:" + releaseKey
        : !string.IsNullOrWhiteSpace(id) ? "id:" + id
        : "name:" + Key(name, set);

    public static string Key(string name, string set) => $"{name}|{set}";

    private static string Loose(string name, string set) => RosterAdoption.NameAndSet(name, set);

    private static string Loose(string key)
    {
        int bar = key.LastIndexOf('|');
        return Loose(key[..bar], key[(bar + 1)..]);
    }
}
