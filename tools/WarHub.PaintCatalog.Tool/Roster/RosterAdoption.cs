using WarHub.CatalogStore;
using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;

namespace WarHub.PaintCatalog.Tool.Roster;

/// <summary>
/// What adoption did to one brand's archive: the records (adopted and re-keyed ones stamped with
/// their release key, every other record as it was), how many records without a key each tier
/// adopted, every record whose stale key was replaced, and every reason the run must not go on.
/// </summary>
public sealed record AdoptionResult(
    List<PaintRecord> Records,
    IReadOnlyDictionary<string, int> Adopted,
    IReadOnlyList<Rekey> Rekeyed,
    IReadOnlyList<string> Violations);

/// <summary>
/// A record that held a release key the roster no longer carries, and the release <paramref name="Tier"/>
/// tied it to instead (<paramref name="Record"/> describes it for the log).
/// </summary>
public sealed record Rekey(string Record, string From, string To, string Tier);

/// <summary>
/// FIRST CONTACT between a roster and an archive that predates it. A roster record merges onto
/// the archived record holding its release key; an archive built before the brand had a roster
/// holds none, so before reconciliation every archived record without a release key is matched
/// to a release by evidence, strongest first, and stamped with that release's key. Once stamped,
/// a record is that release, and later runs match it by key alone.
///
/// Tiers: (1a) the record's ean is one of the release's barcodes; (1b) one of its additionalEans
/// is; (2) its product code is one of the release's codes; (3) the same normalized name and set,
/// a set's <c>(discontinued)</c> suffix aside. Each tier accepts only pairs that are unique in BOTH
/// directions among the records and releases still unmatched when the tier starts, so evidence
/// that fits two candidates adopts neither, and a weaker tier gets the chance to tell them apart.
///
/// A KEY THE ROSTER NO LONGER CARRIES is no key: the generator re-keys a release when its pot size
/// becomes attested (<c>gw:23-07/dry</c> -> <c>gw:23-07/dry/12ml</c>), when the release moves set
/// or brand, or when it is folded into another. Its record goes back through the tiers with the
/// records that have no key, so evidence can tie it to its release's new key (a re-key, reported);
/// a record nothing ties again fails the run, because it would otherwise sit outside both the
/// roster and the liveness ledger with its last status forever, while its release, under the new
/// key, was inserted beside it as a second record of one paint.
///
/// The escape hatch runs first: overrides.yaml <c>adopt: {&lt;slug&gt;: {"&lt;Name&gt;|&lt;Set&gt;": &lt;releaseKey&gt;}}</c>
/// names the release for one archived record (one without a key, or one whose key the roster no
/// longer carries). The key may be the record's stored id instead, which is the only name that
/// tells apart two records sharing a name and set (an id never holds a <c>|</c>, so the two forms
/// cannot be confused). And the run is REFUSED when a release nothing adopted has an unadopted
/// archived twin: the same set and the same normalized name, or a name that begins the other
/// (GW's trade register cuts descriptions short: <c>AIR: SIGISMUND YELLOW CL (24ML)</c> is
/// Sigismund Yellow Clear). Inserting it would publish one paint twice, so it needs an
/// <c>adopt:</c> entry or corrected evidence first.
///
/// A record overrides.yaml <c>retract:</c> removes (by the identity it has as loaded) is leaving
/// the archive: nothing adopts it, it is nobody's twin, and its stale key is no violation.
/// </summary>
public static class RosterAdoption
{
    public const string ByOverride = "adopt";
    public const string ByEan = "1a";
    public const string ByAdditionalEan = "1b";
    public const string ByCode = "2";
    public const string ByNameAndSet = "3";

    public static AdoptionResult Adopt(
        string brandSlug, IReadOnlyList<PaintRecord> existing, PaintRoster roster,
        IReadOnlyDictionary<string, string> adoptions, ISet<string>? retracted = null)
    {
        var records = existing.ToList();
        var violations = new List<string>();
        var rekeyed = new List<Rekey>();
        var adopted = new SortedDictionary<string, int>(StringComparer.Ordinal)
        {
            [ByOverride] = 0, [ByEan] = 0, [ByAdditionalEan] = 0, [ByCode] = 0, [ByNameAndSet] = 0,
        };
        Dictionary<string, RosterRelease> releases = roster.Releases.ToDictionary(r => r.ReleaseKey, StringComparer.Ordinal);

        var identity = new PaintRecordAdapter();
        var leaving = new HashSet<int>(Enumerable.Range(0, records.Count)
            .Where(i => retracted?.Contains(identity.IdentityKey(records[i])) == true));

        // Release key -> the record already holding it. Two records holding one key would be one
        // identity twice: the reconciler would keep only one of them. A key no release carries
        // holds nothing; its record is stale.
        var holder = new Dictionary<string, int>(StringComparer.Ordinal);
        var stale = new SortedDictionary<int, string>();
        for (int i = 0; i < records.Count; i++)
        {
            if (leaving.Contains(i) || string.IsNullOrWhiteSpace(records[i].ReleaseKey))
                continue;
            string key = records[i].ReleaseKey!;
            if (!releases.ContainsKey(key))
                stale[i] = key;
            else if (!holder.TryAdd(key, i))
            {
                violations.Add($"{brandSlug}: release '{key}' is held by two archived records, "
                    + $"{Describe(records[holder[key]])} and {Describe(records[i])}");
            }
        }

        var unmatched = new SortedSet<int>(Enumerable.Range(0, records.Count)
            .Where(i => !leaving.Contains(i) && (string.IsNullOrWhiteSpace(records[i].ReleaseKey) || stale.ContainsKey(i))));
        var open = new SortedSet<string>(releases.Keys.Where(k => !holder.ContainsKey(k)), StringComparer.Ordinal);

        void Stamp(int index, string releaseKey, string tier)
        {
            if (stale.Remove(index, out string? from))
                rekeyed.Add(new Rekey(Describe(records[index]), from, releaseKey, tier));
            else
                adopted[tier]++;
            records[index] = records[index] with { ReleaseKey = releaseKey };
            holder[releaseKey] = index;
            unmatched.Remove(index);
            open.Remove(releaseKey);
        }

        foreach ((string entry, string releaseKey) in adoptions.OrderBy(a => a.Key, StringComparer.Ordinal))
        {
            string where = $"{brandSlug}: overrides.yaml adopt '{entry}' -> '{releaseKey}'";
            List<int> all = [.. Enumerable.Range(0, records.Count).Where(i => Names(entry, records[i]))];
            List<int> named = [.. all.Where(i => !leaving.Contains(i))];
            if (!releases.ContainsKey(releaseKey))
                violations.Add($"{where}: the roster has no such release");
            else if (holder.TryGetValue(releaseKey, out int done) && HasDoneItsWork(entry, records, done, unmatched))
                continue;   // adopted on an earlier run (and perhaps renamed or moved to the release's set since)
            else if (all.Count > 0 && named.Count == 0)
                violations.Add($"{where}: overrides.yaml retracts the record it names");
            else if (named.Count == 0)
                violations.Add($"{where}: names no archived record");
            else if (named.Count > 1)
                violations.Add($"{where}: names {named.Count} archived records; key the entry by the record's id instead");
            else if (!string.IsNullOrWhiteSpace(records[named[0]].ReleaseKey) && !stale.ContainsKey(named[0]))
                violations.Add($"{where}: the record already holds release '{records[named[0]].ReleaseKey}'");
            else if (holder.TryGetValue(releaseKey, out int other))
                violations.Add($"{where}: the release is already held by {Describe(records[other])}");
            else
                Stamp(named[0], releaseKey, ByOverride);
        }

        (string Tier, Func<PaintRecord, IEnumerable<string>> Record, Func<RosterRelease, IEnumerable<string>> Release)[] tiers =
        [
            (ByEan, r => One(r.Ean), rel => rel.Barcodes()),
            (ByAdditionalEan, r => (r.AdditionalEans ?? []).Select(e => e.Trim()), rel => rel.Barcodes()),
            (ByCode, r => One(r.ProductCode), rel => rel.Codes()),
            (ByNameAndSet, r => [NameAndSet(r.Name, r.Details.Set)], rel => [NameAndSet(rel.Name, rel.Set)]),
        ];
        foreach (var (tier, recordKeys, releaseKeys) in tiers)
        {
            // Evidence key -> the open releases carrying it.
            var byKey = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
            foreach (string key in open)
            {
                foreach (string evidence in releaseKeys(releases[key]).Distinct(StringComparer.Ordinal))
                {
                    if (!byKey.TryGetValue(evidence, out SortedSet<string>? set))
                        byKey[evidence] = set = new SortedSet<string>(StringComparer.Ordinal);
                    set.Add(key);
                }
            }

            var candidates = new Dictionary<int, SortedSet<string>>();
            var claimants = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            foreach (int i in unmatched)
            {
                var found = new SortedSet<string>(StringComparer.Ordinal);
                foreach (string evidence in recordKeys(records[i]).Where(e => e.Length > 0))
                {
                    if (byKey.TryGetValue(evidence, out SortedSet<string>? set))
                        found.UnionWith(set);
                }
                if (found.Count == 0)
                    continue;
                candidates[i] = found;
                foreach (string key in found)
                {
                    if (!claimants.TryGetValue(key, out List<int>? list))
                        claimants[key] = list = [];
                    list.Add(i);
                }
            }

            // Unique in both directions, decided on the state the tier started from.
            List<(int Index, string Key)> pairs = [.. candidates
                .Where(c => c.Value.Count == 1 && claimants[c.Value.Min!].Count == 1)
                .Select(c => (c.Key, c.Value.Min!))];
            foreach ((int index, string key) in pairs)
                Stamp(index, key, tier);
        }

        // An open release beside an unadopted twin would be one paint inserted beside itself. The
        // twin is a record of the same set whose name is the release's, or begins it, or is begun
        // by it: a trade name is GW's register description, and the register cuts names short.
        ILookup<string, int> bySet = unmatched.ToLookup(i => BareSet(records[i].Details.Set), StringComparer.Ordinal);
        foreach (string key in open)
        {
            RosterRelease release = releases[key];
            string name = NameNormalizer.Normalize(release.Name);
            foreach (int i in bySet[BareSet(release.Set)])
            {
                string archived = NameNormalizer.Normalize(records[i].Name);
                if (!archived.StartsWith(name, StringComparison.Ordinal) && !name.StartsWith(archived, StringComparison.Ordinal))
                    continue;
                string state = stale.TryGetValue(i, out string? old)
                    ? $"holds release '{old}', which the roster no longer carries,"
                    : "has no release key";
                string alike = archived == name
                    ? "the same name and set"
                    : "the same set, and one of the two names begins the other (GW's register cuts trade names short)";
                violations.Add($"{brandSlug}: release '{key}' '{release.Name}' [{release.Set}] matched no archived record, "
                    + $"but {Describe(records[i])} {state} and {alike}; adopt it with overrides.yaml `adopt:` "
                    + "(by its id when another record shares its name and set) or correct the evidence");
            }
        }

        // A record whose key no release carries, and that nothing tied to another, would keep its
        // last status outside both the roster and the liveness ledger for good. Its evidence may
        // still fit a release another record holds -- what a fold looks like -- and the message
        // names it, so the reader need not search the roster for it.
        foreach ((int i, string key) in stale)
        {
            List<string> held = [.. HeldReleasesItFits(records[i], releases, holder)
                .Select(k => $"'{k}', which {Describe(records[holder[k]])} holds")];
            string fits = held.Count == 0 ? "" : $" (its barcode, code or name fits {string.Join(", and ", held)})";
            violations.Add($"{brandSlug}: {Describe(records[i])} holds release '{key}', which the roster no longer carries, "
                + $"and no barcode, code or name ties it to a release no other record holds{fits}; re-key it with overrides.yaml "
                + $"`adopt:` (by its id), retract it (`retract:` 'release:{NameNormalizer.Normalize(key)}') if its release was "
                + "folded into another, or correct the evidence");
        }

        return new AdoptionResult(records, adopted, rekeyed, violations);
    }

    /// <summary>
    /// Whether an <c>adopt:</c> entry has done its work: the release is held by the record the
    /// entry names. An id names its record for good. A <c>"{Name}|{Set}"</c> entry keeps naming the
    /// record by the name and set it had when the entry was written, and adoption may since have
    /// given it GW's storefront spelling (the old one kept as a former name) and the release's
    /// set; so the holder is the named record when its name or a former name is the entry's, and
    /// the entry names no record still waiting for a release (that one would be the record the
    /// entry means, and the release held by another a conflict the caller reports).
    /// </summary>
    private static bool HasDoneItsWork(string entry, List<PaintRecord> records, int holder, IReadOnlySet<int> unmatched)
    {
        PaintRecord held = records[holder];
        if (held.Id == entry)
            return true;
        int bar = entry.LastIndexOf('|');
        if (bar < 0)
            return false;
        string name = NameNormalizer.Normalize(entry[..bar]);
        bool sameName = NameNormalizer.Normalize(held.Name) == name
            || (held.FormerNames ?? []).Any(f => NameNormalizer.Normalize(f) == name);
        string nameAndSet = NameAndSet(entry[..bar], entry[(bar + 1)..]);
        return sameName && !unmatched.Any(i => NameAndSet(records[i].Name, records[i].Details.Set) == nameAndSet);
    }

    /// <summary>
    /// The held releases (key order) whose evidence the record's fits by any tier's test: one of
    /// its barcodes, its product code, or its name and set.
    /// </summary>
    private static IEnumerable<string> HeldReleasesItFits(
        PaintRecord record, IReadOnlyDictionary<string, RosterRelease> releases, IReadOnlyDictionary<string, int> holder)
    {
        var barcodes = new HashSet<string>(
            One(record.Ean).Concat((record.AdditionalEans ?? []).SelectMany(One)), StringComparer.Ordinal);
        string? code = One(record.ProductCode).FirstOrDefault();
        string nameAndSet = NameAndSet(record.Name, record.Details.Set);
        return holder.Keys.Order(StringComparer.Ordinal).Where(k =>
            releases[k].Barcodes().Any(barcodes.Contains)
            || (code is not null && releases[k].Codes().Contains(code, StringComparer.Ordinal))
            || NameAndSet(releases[k].Name, releases[k].Set) == nameAndSet);
    }

    /// <summary>Whether an <c>adopt:</c> entry names a record: by its stored id, or by its exact <c>"{Name}|{Set}"</c>.</summary>
    private static bool Names(string entry, PaintRecord r) =>
        r.Id == entry || $"{r.Name}|{r.Details.Set}" == entry;

    /// <summary>Normalized name and set, the set's <c>(discontinued)</c> suffix dropped.</summary>
    public static string NameAndSet(string name, string set) =>
        NameNormalizer.Normalize(name) + "|" + BareSet(set);

    /// <summary>The normalized set, its <c>(discontinued)</c> suffix dropped.</summary>
    private static string BareSet(string set)
    {
        string bareSet = set.Trim();
        const string suffix = "(discontinued)";
        if (bareSet.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            bareSet = bareSet[..^suffix.Length];
        return NameNormalizer.Normalize(bareSet);
    }

    private static IEnumerable<string> One(string? value) =>
        string.IsNullOrWhiteSpace(value) ? [] : [value.Trim()];

    private static string Describe(PaintRecord r) =>
        $"'{r.Name}' [{r.Details.Set}]" + (string.IsNullOrWhiteSpace(r.Id) ? "" : $" ({r.Id})");
}
