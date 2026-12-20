using WarHub.CatalogStore;
using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Roster;

/// <summary>
/// What adoption did to one brand's archive: the records (adopted ones stamped with their release
/// key, every other record as it was), how many each tier adopted, and every reason the run must
/// not go on.
/// </summary>
public sealed record AdoptionResult(
    List<PaintRecord> Records,
    IReadOnlyDictionary<string, int> Adopted,
    IReadOnlyList<string> Violations);

/// <summary>
/// FIRST CONTACT between a roster and an archive that predates it. A roster record merges onto
/// the archived record holding its release key; an archive built before the brand had a roster
/// holds none, so before reconciliation every archived record without a release key is matched
/// to a release by evidence, strongest first, and stamped with that release's key. Once stamped,
/// a record is that release for good, and later runs match it by key alone.
///
/// Tiers: (1a) the record's ean is one of the release's barcodes; (1b) one of its additionalEans
/// is; (2) its product code is one of the release's codes; (3) the same normalized name and set,
/// a set's <c>(discontinued)</c> suffix aside. Each tier accepts only pairs that are unique in BOTH
/// directions among the records and releases still unmatched when the tier starts, so evidence
/// that fits two candidates adopts neither, and a weaker tier gets the chance to tell them apart.
///
/// The escape hatch runs first: overrides.yaml <c>adopt: {&lt;slug&gt;: {"&lt;Name&gt;|&lt;Set&gt;": &lt;releaseKey&gt;}}</c>
/// names the release for one archived record. The key may be the record's stored id instead,
/// which is the only name that tells apart two records sharing a name and set (an id never holds
/// a <c>|</c>, so the two forms cannot be confused). And the run is REFUSED when a release nothing
/// adopted has an unadopted archived twin (same normalized name and set): inserting it would
/// publish one paint twice, so it needs an <c>adopt:</c> entry or corrected evidence first.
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
        IReadOnlyDictionary<string, string> adoptions)
    {
        var records = existing.ToList();
        var violations = new List<string>();
        var adopted = new SortedDictionary<string, int>(StringComparer.Ordinal)
        {
            [ByOverride] = 0, [ByEan] = 0, [ByAdditionalEan] = 0, [ByCode] = 0, [ByNameAndSet] = 0,
        };
        Dictionary<string, RosterRelease> releases = roster.Releases.ToDictionary(r => r.ReleaseKey, StringComparer.Ordinal);

        // Release key -> the record already holding it. Two records holding one key would be one
        // identity twice: the reconciler would keep only one of them.
        var holder = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < records.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(records[i].ReleaseKey))
                continue;
            if (!holder.TryAdd(records[i].ReleaseKey!, i))
            {
                violations.Add($"{brandSlug}: release '{records[i].ReleaseKey}' is held by two archived records, "
                    + $"{Describe(records[holder[records[i].ReleaseKey!]])} and {Describe(records[i])}");
            }
        }

        var unmatched = new SortedSet<int>(Enumerable.Range(0, records.Count).Where(i => string.IsNullOrWhiteSpace(records[i].ReleaseKey)));
        var open = new SortedSet<string>(releases.Keys.Where(k => !holder.ContainsKey(k)), StringComparer.Ordinal);

        void Stamp(int index, string releaseKey, string tier)
        {
            records[index] = records[index] with { ReleaseKey = releaseKey };
            holder[releaseKey] = index;
            unmatched.Remove(index);
            open.Remove(releaseKey);
            adopted[tier]++;
        }

        foreach ((string nameAndSet, string releaseKey) in adoptions.OrderBy(a => a.Key, StringComparer.Ordinal))
        {
            string where = $"{brandSlug}: overrides.yaml adopt '{nameAndSet}' -> '{releaseKey}'";
            List<int> named = [.. Enumerable.Range(0, records.Count).Where(i =>
                records[i].Id == nameAndSet || $"{records[i].Name}|{records[i].Details.Set}" == nameAndSet)];
            if (!releases.ContainsKey(releaseKey))
                violations.Add($"{where}: the roster has no such release");
            else if (named.Any(i => records[i].ReleaseKey == releaseKey) || HeldUnderAFormerName(records, nameAndSet, releaseKey))
                continue;   // adopted on an earlier run (and perhaps renamed since): the entry has done its work
            else if (named.Count == 0)
                violations.Add($"{where}: names no archived record");
            else if (named.Count > 1)
                violations.Add($"{where}: names {named.Count} archived records; key the entry by the record's id instead");
            else if (!string.IsNullOrWhiteSpace(records[named[0]].ReleaseKey))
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

        // An open release with an unadopted twin would be one paint inserted beside itself.
        ILookup<string, int> twins = unmatched.ToLookup(i => NameAndSet(records[i].Name, records[i].Details.Set), StringComparer.Ordinal);
        foreach (string key in open)
        {
            RosterRelease release = releases[key];
            foreach (int i in twins[NameAndSet(release.Name, release.Set)])
            {
                violations.Add($"{brandSlug}: release '{key}' '{release.Name}' [{release.Set}] matched no archived record, "
                    + $"but {Describe(records[i])} has no release key and the same name and set; adopt it with "
                    + "overrides.yaml `adopt:` (by its id when another record shares its name and set) or correct the evidence");
            }
        }

        return new AdoptionResult(records, adopted, violations);
    }

    /// <summary>
    /// An <c>adopt:</c> entry keeps naming the record by the name it had when the entry was
    /// written; once adopted, the record may take GW's storefront spelling and keep the old one as a
    /// former name.
    /// </summary>
    private static bool HeldUnderAFormerName(List<PaintRecord> records, string nameAndSet, string releaseKey)
    {
        int bar = nameAndSet.LastIndexOf('|');
        if (bar < 0)
            return false;
        string name = nameAndSet[..bar], set = nameAndSet[(bar + 1)..];
        return records.Any(r => r.ReleaseKey == releaseKey && r.Details.Set == set
            && (r.FormerNames ?? []).Contains(name, StringComparer.Ordinal));
    }

    /// <summary>Normalized name and set, the set's <c>(discontinued)</c> suffix dropped.</summary>
    public static string NameAndSet(string name, string set)
    {
        string bareSet = set.Trim();
        const string suffix = "(discontinued)";
        if (bareSet.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            bareSet = bareSet[..^suffix.Length];
        return NameNormalizer.Normalize(name) + "|" + NameNormalizer.Normalize(bareSet);
    }

    private static IEnumerable<string> One(string? value) =>
        string.IsNullOrWhiteSpace(value) ? [] : [value.Trim()];

    private static string Describe(PaintRecord r) =>
        $"'{r.Name}' [{r.Details.Set}]" + (string.IsNullOrWhiteSpace(r.Id) ? "" : $" ({r.Id})");
}
