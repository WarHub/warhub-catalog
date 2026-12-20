namespace WarHub.CatalogStore;

/// <summary>
/// What the lineage rule reads from one paint record: its brand and stored id, the name and set
/// its transitional key is built from, its two lineage fields exactly as archived, and how to name
/// it in a message. A neutral shape so the rule needs neither tool's record type.
/// </summary>
public sealed record PaintLineageSubject(
    string BrandSlug, string Id, string Name, string Set,
    IReadOnlyList<string>? Supersedes, string? SupersededBy, string Where);

/// <summary>
/// One record's lineage as paint ids: <see cref="Supersedes"/> distinct and ordered, null rather
/// than empty, and <see cref="SupersededBy"/> null when the record has no successor.
/// </summary>
public sealed record PaintLineageLinks(IReadOnlyList<string>? Supersedes, string? SupersededBy);

/// <summary>The links of every subject, in input order, and every way the lineage is broken.</summary>
public sealed record PaintLineageResult(IReadOnlyList<PaintLineageLinks> Links, IReadOnlyList<string> Problems);

/// <summary>
/// Paint lineage (<c>supersedes</c> / <c>supersededBy</c>) across every brand. The paint tool checks
/// it before it writes an archive (LineageInvariant) and the publisher before it publishes one, so
/// an archive the tool writes publishes; it lives here so the two cannot disagree.
///
/// A value is the paint id of any brand -- a Citadel Colour pot is superseded by its Warhammer
/// Colour relabel -- or, TRANSITIONALLY, the same-brand <c>{Name}|{Set}</c> key the paint tool
/// writes for an overrides.yaml declaration until a lineage linker stores ids. An id contains no
/// '|', so the two forms cannot be confused. The key omits code and hex, so it can name several
/// paints (variant ranges ship one colour name under several codes); such a key names none.
///
/// Every value must name exactly one OTHER paint, and the two directions must agree:
/// A.supersededBy = B exactly when A is in B.supersedes. Agreement is checked only once every value
/// resolves, so a broken link is reported once rather than again as a disagreement.
///
/// Agreement is NOT something one declaration guarantees. It holds only once lineage is linked
/// over the whole finished brand: OverrideApplier.LinkSupersessions links the records a source
/// produced in that run, so when a superseded predecessor's upstream row disappears, the
/// predecessor keeps its supersededBy while its fresh successor loses the back-link.
/// </summary>
public static class PaintLineage
{
    /// <summary>
    /// Every subject's lineage resolved to ids, in input order, plus one line per problem (empty
    /// when the lineage holds). A value that does not resolve is left out of the links.
    /// </summary>
    /// <exception cref="ArgumentException">Two subjects share an id; both callers refuse that first.</exception>
    public static PaintLineageResult Resolve(IReadOnlyList<PaintLineageSubject> paints)
    {
        var indexById = new Dictionary<string, int>(StringComparer.Ordinal);
        // `{brand}|{name}|{set}` -> id, with null marking a key several paints share.
        var idByKey = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < paints.Count; i++)
        {
            PaintLineageSubject p = paints[i];
            if (!indexById.TryAdd(p.Id, i))
                throw new ArgumentException($"paint id '{p.Id}' is held by two records", nameof(paints));
            string key = $"{p.BrandSlug}|{p.Name}|{p.Set}";
            idByKey[key] = idByKey.ContainsKey(key) ? null : p.Id;
        }

        var problems = new List<string>();
        var links = new PaintLineageLinks[paints.Count];
        for (int i = 0; i < paints.Count; i++)
        {
            PaintLineageSubject p = paints[i];
            List<string>? supersedes = p.Supersedes is { Count: > 0 } prior
                ? [.. prior
                    .Select(value => Link(value, p, indexById, idByKey, problems))
                    .OfType<string>()
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal)]
                : null;
            string? supersededBy = string.IsNullOrWhiteSpace(p.SupersededBy)
                ? null
                : Link(p.SupersededBy, p, indexById, idByKey, problems);
            links[i] = new PaintLineageLinks(supersedes is { Count: > 0 } ? supersedes : null, supersededBy);
        }

        if (problems.Count > 0)
            return new PaintLineageResult(links, problems);

        for (int i = 0; i < paints.Count; i++)
        {
            PaintLineageSubject p = paints[i];
            if (links[i].SupersededBy is { } successor
                && links[indexById[successor]].Supersedes?.Contains(p.Id, StringComparer.Ordinal) != true)
            {
                problems.Add($"{p.Where}: superseded by '{successor}', which does not list '{p.Id}' in its supersedes");
            }
            foreach (string predecessor in links[i].Supersedes ?? [])
            {
                string? back = links[indexById[predecessor]].SupersededBy;
                if (!string.Equals(back, p.Id, StringComparison.Ordinal))
                {
                    problems.Add(
                        $"{p.Where}: supersedes '{predecessor}', whose supersededBy is '{back ?? "absent"}', not '{p.Id}'");
                }
            }
        }

        return new PaintLineageResult(links, problems);
    }

    /// <summary>The id one archived value names, or null after recording why it names no other paint.</summary>
    private static string? Link(
        string value, PaintLineageSubject self, Dictionary<string, int> indexById,
        Dictionary<string, string?> idByKey, List<string> problems)
    {
        string v = value.Trim();
        string? resolved;
        if (v.Contains('|'))
        {
            if (!idByKey.TryGetValue($"{self.BrandSlug}|{v}", out resolved))
            {
                problems.Add($"{self.Where}: lineage '{v}' names no paint in '{self.BrandSlug}'");
                return null;
            }
            if (resolved is null)
            {
                problems.Add($"{self.Where}: lineage '{v}' names more than one paint in '{self.BrandSlug}'; name it by id");
                return null;
            }
        }
        else if (indexById.ContainsKey(v))
        {
            resolved = v;
        }
        else
        {
            problems.Add($"{self.Where}: lineage id '{v}' names no paint");
            return null;
        }

        if (string.Equals(resolved, self.Id, StringComparison.Ordinal))
        {
            problems.Add($"{self.Where}: lineage '{v}' names the record itself");
            return null;
        }
        return resolved;
    }
}
