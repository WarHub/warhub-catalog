using System.Text.RegularExpressions;

namespace WarHub.CatalogStore;

/// <summary>
/// What the paint id rule reads from one record: its stored id, if it has one, and the identity
/// fields an id is built from. A neutral shape so the rule needs neither tool's record type.
/// </summary>
public sealed record PaintIdSubject(
    string? Id, string Name, string Set, string? ProductCode, string Hex, string? ReleaseKey = null);

/// <summary>
/// Paint ids: <c>brand-slug/paint-slug</c>, all-lowercase, unique across the catalog. STORED on
/// every archive record (the paint tool's <c>id:</c> key) and published verbatim; a stored id never
/// changes, and an id that left the archive is retired and never handed to another paint.
///
/// THE RULE THAT MINTS ONE is the rule the publisher used to run over every brand on every build,
/// unchanged, so the first seeding reproduced every published id (8,521 of 8,521 on the
/// 2026-12-17 release):
/// <list type="bullet">
/// <item>a record whose name slug no other record of its brand shares gets the bare
///   <c>brand/slug(name)</c>;</item>
/// <item>otherwise it is qualified by <c>-slug(set)</c>; records whose candidates still clash gain
///   <c>-slug(productCode)</c> (<c>-unknown</c> when there is none), then <c>-hex</c>, then
///   <c>-slug(releaseKey)</c>.</item>
/// </list>
/// A candidate clashes when another newcomer wants it too -- then BOTH escalate, so nobody keeps
/// the contested value and the result does not depend on the order records are met in -- or when
/// it is already taken: a stored id, a retired id, or an id minted earlier in the same call. While
/// ids were recomputed on every publish, inserting a second "Baal Red" re-qualified the published
/// bare <c>citadel-colour/baal-red</c> so that nobody kept it; now the stored record keeps it and
/// only the newcomer is qualified.
/// </summary>
public static partial class PaintIds
{
    /// <summary>The published grammar (paint-catalog.json <c>$defs/paint/properties/id</c>).</summary>
    public const string Pattern = "^[a-z0-9-]+/[a-z0-9-]+$";

    // Pattern with its end anchored by \z, which is what the check runs. In .NET, `$` also matches
    // just before a final "\n", so Pattern itself would accept "citadel-colour/foo\n": an id that
    // passes every check here and in the schema (JsonSchema.Net matches with the same semantics),
    // publishes verbatim, does not count as taken for the visually identical bare id, and is
    // rejected by an ECMA-262 validator, where `$` means the end of the input. The published
    // pattern string stays as it is, because under ECMA-262 the two are the same grammar.
    [GeneratedRegex(@"^[a-z0-9-]+/[a-z0-9-]+\z")]
    private static partial Regex Grammar();

    // The qualifiers in the order they are applied. Each returns "" when it has nothing to add.
    // Set and code ALWAYS add something (Slug.Make never returns "", it says "unknown"), exactly as
    // the publisher's rule did; hex and release key add nothing when blank.
    private static readonly Func<PaintIdSubject, string>[] Qualifiers =
    [
        p => Slug.Make(p.Set),
        p => Slug.Make(p.ProductCode ?? ""),
        p => (p.Hex ?? "").Trim().ToLowerInvariant().TrimStart('#'),
        p => string.IsNullOrWhiteSpace(p.ReleaseKey) ? "" : Slug.Make(p.ReleaseKey),
    ];

    /// <summary>True when the record carries no usable stored id.</summary>
    public static bool IsMissing(string? id) => string.IsNullOrWhiteSpace(id);

    /// <summary>
    /// What is wrong with a stored id for a record of <paramref name="brandSlug"/>, or null when
    /// nothing is: it must be present, match <see cref="Pattern"/> up to the very end of the string
    /// (no trailing newline), and be prefixed by the brand's own slug -- the prefix is what
    /// partitions the catalog, and a record filed under another brand's prefix would publish into
    /// the wrong file.
    /// </summary>
    public static string? Problem(string? id, string brandSlug)
    {
        if (IsMissing(id))
            return "no stored id";
        if (!Grammar().IsMatch(id!))
            return $"id '{Escaped(id!)}' does not match {Pattern}";
        if (!id!.StartsWith(brandSlug + "/", StringComparison.Ordinal))
            return $"id '{id}' is not prefixed by its brand slug '{brandSlug}/'";
        return null;
    }

    // A refused id is quoted with its line breaks and tabs escaped, so the message shows the
    // character that broke the grammar instead of a line that seems to end early.
    private static string Escaped(string id) => id
        .Replace("\r", @"\r", StringComparison.Ordinal)
        .Replace("\n", @"\n", StringComparison.Ordinal)
        .Replace("\t", @"\t", StringComparison.Ordinal);

    /// <summary>
    /// The publisher's former rule over a whole brand, every stored id ignored: what the ids would
    /// be if nothing had ever been stored. One id per record, in input order.
    /// </summary>
    public static IReadOnlyList<string> Seed(string brandSlug, IReadOnlyList<PaintIdSubject> paints) =>
        AssignMissing(brandSlug, [.. paints.Select(p => p with { Id = null })]);

    /// <summary>
    /// One id per record, in input order: the stored id where the record has one (verbatim, valid
    /// or not -- judging it is the invariant's job), a newly minted one where it does not. For a
    /// brand with no stored and no retired ids this is <see cref="Seed"/>.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Two newcomers are still indistinguishable after every qualifier: same name slug, set, code,
    /// hex and release key. The archive's identity key would already have folded them into one
    /// record, so reaching this means the input was not an archive.
    /// </exception>
    public static IReadOnlyList<string> AssignMissing(
        string brandSlug, IReadOnlyList<PaintIdSubject> paints, IEnumerable<string>? retired = null)
    {
        var ids = new string[paints.Count];
        var taken = new HashSet<string>(retired ?? [], StringComparer.Ordinal);
        for (int i = 0; i < paints.Count; i++)
        {
            if (!IsMissing(paints[i].Id))
            {
                ids[i] = paints[i].Id!;
                taken.Add(paints[i].Id!);
            }
        }

        IEnumerable<IGrouping<string, int>> groups = Enumerable.Range(0, paints.Count)
            .GroupBy(i => $"{brandSlug}/{Slug.Make(paints[i].Name)}", StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal);
        foreach (IGrouping<string, int> group in groups)
        {
            int[] newcomers = [.. group.Where(i => IsMissing(paints[i].Id))];
            if (newcomers.Length == 0)
                continue;

            // The bare id only for a name no other record of the brand shares, stored or new.
            bool contested = group.Count() > 1;
            var candidate = newcomers.ToDictionary(
                i => i, i => contested ? $"{group.Key}-{Qualifiers[0](paints[i])}" : group.Key);
            int next = contested ? 1 : 0;

            while (true)
            {
                var shared = candidate.Values
                    .GroupBy(v => v, StringComparer.Ordinal)
                    .Where(g => g.Count() > 1)
                    .Select(g => g.Key)
                    .ToHashSet(StringComparer.Ordinal);
                int[] clashing = [.. newcomers.Where(i => shared.Contains(candidate[i]) || taken.Contains(candidate[i]))];
                if (clashing.Length == 0)
                    break;
                if (next == Qualifiers.Length)
                {
                    PaintIdSubject p = paints[clashing[0]];
                    throw new InvalidOperationException(
                        $"cannot mint a unique id for '{p.Name}' [{p.Set}] in '{brandSlug}': "
                        + $"'{candidate[clashing[0]]}' is still taken after every qualifier");
                }
                foreach (int i in clashing)
                {
                    string extra = Qualifiers[next](paints[i]);
                    if (extra.Length > 0)
                        candidate[i] = $"{candidate[i]}-{extra}";
                }
                next++;
            }

            foreach (int i in newcomers)
            {
                ids[i] = candidate[i];
                taken.Add(candidate[i]);
            }
        }

        return ids;
    }
}
