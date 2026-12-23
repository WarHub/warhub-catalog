using WarHub.CatalogStore;
using WarHub.PaintCatalog.Tool.Enrichment;
using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Roster;

namespace WarHub.PaintCatalog.Tool.Reconcile;

/// <summary>The written archives with their lineage linked, every reason not to write them, and notes for the log.</summary>
public sealed record LineageLinkResult(
    List<BrandArchive> Archives, IReadOnlyList<string> Violations, IReadOnlyList<string> Notes);

/// <summary>
/// LINKS LINEAGE ACROSS EVERY BRAND AT ONCE, after every brand is final and before the invariants:
/// each record's successor is decided once, resolved to a paint id, and the reverse direction
/// (<c>supersedes</c>) is derived from those forward links (<see cref="PaintLineage.Link"/>), so the
/// two directions agree by construction and may cross brands (a Citadel Colour pot is superseded
/// by its Warhammer Colour relabel).
///
/// This is where the <c>{Name}|{Set}</c> that overrides.yaml may name a successor by becomes an id.
/// It is resolved among the records of the same brand, before the lineage rule sees it, because
/// that rule (<see cref="PaintLineage"/>) and the archive know ids only. The key omits code and
/// hex, so it can name several paints (variant ranges ship one colour name under several codes);
/// one that names several, or none, is a violation.
///
/// A record's successor, first that applies:
/// <list type="number">
/// <item>its overrides.yaml <c>supersededBy</c> (a same-brand <c>{Name}|{Set}</c> or an id): a
/// maintainer's decision wins. The entry's key names the record by its name and set; on a brand
/// built from a roster, also by a former name, as <see cref="OverrideKeys"/> compares them, because
/// GW's spelling replaces the archive's;</item>
/// <item>its roster's link: the release's own <c>supersededBy</c>, or another release's
/// <c>supersedes</c> naming it (brand slug + release key, resolved to the record holding that
/// key; two different successors are a conflict);</item>
/// <item>the value the record already carries: the id it stores, or the overrides.yaml value that
/// came with it when no key names it here (a minted <c>additions:</c> entry's, or that of an entry
/// that also renames its record). The two are told apart by form alone, so a <c>{Name}|{Set}</c>
/// is resolved here wherever it came from.</item>
/// </list>
/// A record of a brand this run only reads (a --brand run's other brands) keeps its stored value,
/// which must be an id; a roster link it would contradict is a violation, because the record cannot
/// be rewritten. A value that names no paint or the record itself is a violation as well.
/// </summary>
public static class LineageLinker
{
    /// <param name="written">Every archive this run writes; their lineage is rewritten.</param>
    /// <param name="readOnly">Archives this run only reads; they resolve links and keep their values.</param>
    /// <param name="rosters">The rosters this run built brands from, by brand slug.</param>
    /// <param name="declaredSuccessors">A brand's overrides.yaml <c>supersededBy</c> by <c>{Name}|{Set}</c>.</param>
    public static LineageLinkResult Link(
        IReadOnlyList<BrandArchive> written,
        IReadOnlyList<BrandArchive> readOnly,
        IReadOnlyDictionary<string, PaintRoster> rosters,
        Func<string, IReadOnlyDictionary<string, string>> declaredSuccessors)
    {
        var violations = new List<string>();
        var notes = new List<string>();

        // (brand, release key) -> the id of the record holding it.
        var idByRelease = new Dictionary<(string, string), string>();
        foreach (BrandArchive archive in written.Concat(readOnly))
        {
            foreach (PaintRecord r in archive.Paints)
            {
                if (string.IsNullOrWhiteSpace(r.ReleaseKey) || string.IsNullOrWhiteSpace(r.Id))
                    continue;
                if (!idByRelease.TryAdd((archive.BrandSlug, r.ReleaseKey), r.Id))
                    violations.Add($"{archive.BrandSlug}: release '{r.ReleaseKey}' is held by {idByRelease[(archive.BrandSlug, r.ReleaseKey)]} and {r.Id}");
            }
        }

        // (brand, release key) -> the successor releases the rosters name for it, and who said so.
        var rosterSuccessors = new Dictionary<(string, string), SortedSet<(string, string)>>();
        void Declare((string, string) predecessor, (string, string) successor)
        {
            if (!rosterSuccessors.TryGetValue(predecessor, out SortedSet<(string, string)>? set))
                rosterSuccessors[predecessor] = set = [];
            set.Add(successor);
        }
        foreach ((string slug, PaintRoster roster) in rosters.OrderBy(r => r.Key, StringComparer.Ordinal))
        {
            foreach (RosterRelease release in roster.Releases)
            {
                if (release.SupersededBy is { } by)
                    Declare((slug, release.ReleaseKey), (by.BrandSlug, by.ReleaseKey));
                foreach (RosterLink older in release.Supersedes ?? [])
                    Declare((older.BrandSlug, older.ReleaseKey), (slug, release.ReleaseKey));
            }
        }

        // A roster link whose ends this run does not hold names nothing it can link.
        var rosterSuccessorId = new Dictionary<(string, string), string>();
        foreach (((string brand, string key) predecessor, SortedSet<(string, string)> successors) in rosterSuccessors
            .OrderBy(p => p.Key.Item1, StringComparer.Ordinal).ThenBy(p => p.Key.Item2, StringComparer.Ordinal))
        {
            string where = $"roster link from {predecessor.brand} '{predecessor.key}'";
            if (successors.Count > 1)
            {
                violations.Add($"{where}: the rosters name {successors.Count} successors ("
                    + string.Join(", ", successors.Select(s => $"{s.Item1} '{s.Item2}'")) + ")");
                continue;
            }
            (string brand, string key) successor = successors.Min;
            if (!idByRelease.ContainsKey(predecessor))
            {
                violations.Add($"{where}: no record holds that release");
                continue;
            }
            if (!idByRelease.TryGetValue(successor, out string? successorId))
            {
                violations.Add($"{where}: its successor {successor.brand} '{successor.key}' is held by no record");
                continue;
            }
            rosterSuccessorId[predecessor] = successorId;
        }

        // Every record's forward value, then one pass that resolves them and derives the reverse.
        var subjects = new List<PaintLineageSubject>();
        var slots = new List<(int Archive, int Record)>();
        var readOnlyStart = written.Count;
        BrandArchive[] all = [.. written, .. readOnly];
        var rosterIdOf = new Dictionary<int, string>();   // subject index -> the roster's successor id
        for (int a = 0; a < all.Length; a++)
        {
            BrandArchive archive = all[a];
            bool writable = a < readOnlyStart;
            IReadOnlyDictionary<string, string> declared = writable
                ? declaredSuccessors(archive.BrandSlug)
                : new Dictionary<string, string>();
            var declaredKeys = new OverrideKeys(declared.Keys);
            Dictionary<string, string?> idByKey = writable ? IdsByKey(archive) : [];
            string? Declared(PaintRecord r)
            {
                if (!rosters.ContainsKey(archive.BrandSlug))
                    return declared.GetValueOrDefault($"{r.Name}|{r.Details.Set}");
                IReadOnlyList<string> keys = declaredKeys.Find(
                    r.Name, r.Details.Set, (r.FormerNames ?? []).Select(f => (f, r.Details.Set)),
                    key => archive.Paints.Any(o => o.Id != r.Id && OverrideKeys.Key(o.Name, o.Details.Set) == key));
                if (keys.Count > 1)
                {
                    violations.Add($"{archive.BrandSlug}: overrides.yaml names '{r.Name}' [{r.Details.Set}] ({r.Id}) by {keys.Count} "
                        + $"supersededBy keys ({string.Join(", ", keys.Select(k => $"'{k}'"))}); keep one");
                }
                return keys.Count == 1 ? declared[keys[0]] : null;
            }
            for (int i = 0; i < archive.Paints.Count; i++)
            {
                PaintRecord r = archive.Paints[i];
                if (string.IsNullOrWhiteSpace(r.Id))
                    continue;
                string? rosterId = !string.IsNullOrWhiteSpace(r.ReleaseKey)
                    && rosterSuccessorId.TryGetValue((archive.BrandSlug, r.ReleaseKey), out string? found) ? found : null;
                string where = $"{archive.BrandSlug}: '{r.Name}' [{r.Details.Set}]"
                    + (string.IsNullOrEmpty(r.ProductCode) ? "" : $" {r.ProductCode}");
                // The id a written record's value names; an id is PaintLineage's to judge.
                string? ToId(string? value)
                {
                    if (value?.Trim() is not { } key || !key.Contains('|'))
                        return value;
                    if (!idByKey.TryGetValue(key, out string? id))
                        violations.Add($"{where}: supersededBy '{key}' names no paint in '{archive.BrandSlug}'");
                    else if (id is null)
                        violations.Add($"{where}: supersededBy '{key}' names more than one paint in '{archive.BrandSlug}'; name it by id");
                    return id;
                }
                string? forward;
                if (!writable)
                    forward = r.SupersededBy;
                else if (Declared(r) is { } decided)
                {
                    forward = ToId(decided);
                    if (rosterId is not null)
                        notes.Add($"{archive.BrandSlug}: '{r.Name}' [{r.Details.Set}] overrides.yaml supersededBy '{decided}' wins over the roster's {rosterId}");
                }
                else
                    forward = rosterId ?? ToId(r.SupersededBy);

                if (rosterId is not null)
                    rosterIdOf[subjects.Count] = rosterId;
                subjects.Add(new PaintLineageSubject(r.Id, null, forward, where));
                slots.Add((a, i));
            }
        }

        PaintLineageResult linked;
        try
        {
            linked = PaintLineage.Link(subjects);
        }
        catch (ArgumentException ex)
        {
            // IdInvariant refuses a duplicate id first; reaching here with one is a caller's bug.
            return new LineageLinkResult([.. written], [.. violations, ex.Message], notes);
        }
        violations.AddRange(linked.Problems);

        // A read-only record cannot take the roster's link, so a roster that says otherwise wins
        // nothing: the run stops instead of writing half of the pair.
        foreach ((int index, string rosterId) in rosterIdOf)
        {
            if (slots[index].Archive >= readOnlyStart
                && !string.Equals(linked.Links[index].SupersededBy, rosterId, StringComparison.Ordinal))
            {
                violations.Add($"{subjects[index].Where}: the roster says superseded by {rosterId}, but this run does not "
                    + $"write {all[slots[index].Archive].BrandSlug}; run every roster brand together");
            }
        }

        var rewritten = written.Select(a => a.Paints.ToList()).ToList();
        for (int s = 0; s < subjects.Count; s++)
        {
            (int a, int i) = slots[s];
            if (a >= readOnlyStart)
                continue;
            PaintLineageLinks links = linked.Links[s];
            rewritten[a][i] = rewritten[a][i] with
            {
                Supersedes = links.Supersedes is { Count: > 0 } older ? [.. older] : null,
                SupersededBy = links.SupersededBy,
            };
        }

        List<BrandArchive> archives = [.. written.Select((archive, a) => archive with { Paints = rewritten[a] })];
        return new LineageLinkResult(archives, violations, notes);
    }

    // One brand's `{Name}|{Set}` -> id, null marking a key several records share, which names none.
    private static Dictionary<string, string?> IdsByKey(BrandArchive archive)
    {
        var idByKey = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (PaintRecord r in archive.Paints)
        {
            if (string.IsNullOrWhiteSpace(r.Id))
                continue;
            string key = OverrideKeys.Key(r.Name, r.Details.Set);
            idByKey[key] = idByKey.ContainsKey(key) ? null : r.Id;
        }
        return idByKey;
    }
}
