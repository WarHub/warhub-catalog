using WarHub.CatalogStore;
using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace WarHub.PaintCatalog.Tool.Enrichment;

/// <summary>
/// Applies the hand-maintained overrides file (<c>data/paints/overrides.yaml</c>).
///
/// The file has brand-slug keys at the ROOT carrying per-paint field overrides
/// (<c>{brand-slug}</c> → <c>{Name}|{Set}</c> → fields), plus reserved top-level sections:
/// <c>additions</c> and <c>adopt</c> (this class), and <c>aliases</c>/<c>retract</c> (see
/// PaintOverrideAliases).
///
/// Each section is read INDEPENDENTLY: the document is parsed once into an untyped tree and only
/// the requested node is bound to a typed shape. That matters because the sections have different
/// shapes — before this, one <c>retract:</c> list anywhere in the file made the whole typed parse
/// throw and silently disabled EVERY field override in the file.
/// </summary>
public static class OverrideApplier
{
    /// <summary>Top-level keys that are sections, not brand slugs.</summary>
    internal static readonly IReadOnlySet<string> ReservedSections =
        new HashSet<string>(StringComparer.Ordinal) { "additions", "adopt", "aliases", "formerIds", "retract" };

    private static readonly IDeserializer YamlDeserializer = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    // Used to re-emit ONE parsed node so it can be bound to a typed shape (see Bind). The shared
    // catalog serializer is deliberate: its QuotingEventEmitter keeps a scalar like the EAN
    // '0011921153770' or the code '0605' a quoted STRING across the round trip, instead of letting
    // it re-emit plain and come back as an integer with its leading zeros eaten.
    private static readonly ISerializer NodeSerializer = CatalogSerializer.CreateSerializer();

    /// <summary>
    /// Loads overrides from a YAML file and applies them to the paint list.
    /// Override key format: "{brand-slug}" → "{Name}|{Set}" → override fields, or
    /// "{Name}|{Set}|{ProductCode}" for one of several paints that share a name and a set.
    /// When hex is overridden, R/G/B are recomputed to stay in sync.
    /// </summary>
    public static IReadOnlyList<Paint> Apply(IReadOnlyList<Paint> paints, string brandSlug, string? overridesPath)
    {
        Dictionary<string, PaintOverride>? brandOverrides = Section(overridesPath, brandSlug);
        if (brandOverrides is null)
            return paints;

        return paints.Select(p => Find(p, brandOverrides) is var (key, over) ? ApplyOne(p, brandSlug, key, over) : p).ToList();
    }

    /// <summary>
    /// Gives each paint the name, set and code its override corrects them to, and remembers what the
    /// source called it, which is what <see cref="Apply"/> then finds the override by.
    ///
    /// It runs before the enrichment chain, because everything there is looked up by name: the
    /// harvest and the swatches are written from the published archive, so they key a paint by its
    /// corrected name, and the volume, role and kind tables know the corrected range. Correcting the
    /// name last, with the other fields, left a renamed paint without its barcode, picture and size.
    ///
    /// Safe to call again after paints were added: one that was already corrected is left alone, so a
    /// corrected name that is another paint's old name is not corrected twice.
    /// </summary>
    public static IReadOnlyList<Paint> CorrectIdentities(IReadOnlyList<Paint> paints, string brandSlug, string? overridesPath)
    {
        Dictionary<string, PaintOverride>? brandOverrides = Section(overridesPath, brandSlug);
        if (brandOverrides is null)
            return paints;

        return paints.Select(p =>
        {
            if (p.SourceIdentity is not null)
                return p;
            Paint known = p with { SourceIdentity = (p.Name, p.Set, p.ProductCode) };
            return Find(p, brandOverrides) is var (_, over)
                ? known with { Name = over.Name ?? p.Name, Set = over.Set ?? p.Set, ProductCode = over.ProductCode ?? p.ProductCode }
                : known;
        }).ToList();
    }

    /// <summary>The override written for this paint under the name its source gives it: by name, set and code, or else by name and set.</summary>
    private static (string Key, PaintOverride Override)? Find(Paint p, Dictionary<string, PaintOverride> brandOverrides)
    {
        (string name, string set, string? code) = p.SourceIdentity ?? (p.Name, p.Set, p.ProductCode);
        foreach (string key in (string[])[$"{name}|{set}|{code}", $"{name}|{set}"])
        {
            if (brandOverrides.TryGetValue(key, out PaintOverride? over) && over is not null)
                return (key, over);
        }
        return null;
    }

    /// <summary>
    /// The field overrides for a brand built from a roster, whose records change spelling: GW's
    /// storefront name replaces the archived (Arcturus) one, which is kept as a former name, and
    /// adoption moves a record to its release's set. A key written against an earlier spelling has
    /// to keep naming its record, or the correction silently stops applying, as
    /// <c>Nurgles Rot|Technical</c>, <c>'Ardcoat|Technical</c> and <c>Stormshield|Technical</c> did
    /// once GW's spelling took over. So each paint answers to the keys <see cref="OverrideKeys"/>
    /// finds for it, by its own name and set and every other one <paramref name="alsoKnownAs"/>
    /// gives it, short of a key <paramref name="namesAnother"/> gives to another record. Two keys
    /// naming one paint are a mistake in the file: neither applies, and a violation says so.
    /// <see cref="RosterOverrides.Matched"/> holds every key that named a paint, so the caller can
    /// report the keys that named none.
    /// </summary>
    public static RosterOverrides ApplyByAnyName(
        IReadOnlyList<Paint> paints, string brandSlug, string? overridesPath,
        Func<Paint, IEnumerable<(string Name, string Set)>> alsoKnownAs, Func<Paint, string, bool>? namesAnother = null)
    {
        Dictionary<string, PaintOverride>? brandOverrides = Section(overridesPath, brandSlug);
        if (brandOverrides is null)
            return new RosterOverrides([.. paints], new HashSet<string>(StringComparer.Ordinal), []);

        var keys = new OverrideKeys(brandOverrides.Keys);
        var matched = new HashSet<string>(StringComparer.Ordinal);
        var violations = new List<string>();
        var result = new List<Paint>(paints.Count);
        foreach (Paint p in paints)
        {
            IReadOnlyList<string> found = keys.Find(p.Name, p.Set, alsoKnownAs(p), key => namesAnother?.Invoke(p, key) == true);
            matched.UnionWith(found);
            if (found.Count > 1)
            {
                violations.Add($"{brandSlug}: overrides.yaml names '{p.Name}' [{p.Set}]"
                    + (string.IsNullOrWhiteSpace(p.ReleaseKey) ? "" : $" ({p.ReleaseKey})")
                    + $" by {found.Count} keys ({string.Join(", ", found.Select(k => $"'{k}'"))}); keep one");
            }
            result.Add(found.Count == 1 && brandOverrides[found[0]] is { } over ? ApplyOne(p, brandSlug, found[0], over) : p);
        }
        return new RosterOverrides(result, matched, violations);
    }

    /// <summary>
    /// <see cref="ApplyByAnyName"/> for the archived records of a roster brand that no fresh record
    /// matched this run, each known also by its former names: the counterpart of
    /// <see cref="ApplyToArchived"/>, through the same lossless round trip.
    /// </summary>
    public static (List<PaintRecord> Records, RosterOverrides Applied) ApplyToArchivedByAnyName(
        IReadOnlyList<PaintRecord> records, string brandSlug, string? overridesPath, Func<Paint, string, bool>? namesAnother = null)
    {
        RosterOverrides applied = ApplyByAnyName(
            [.. records.Select(PaintRecordMapper.ToPaint)], brandSlug, overridesPath,
            p => (p.FormerNames ?? []).Select(f => (f, p.Set)), namesAnother);
        return ([.. applied.Paints.Select(PaintRecordMapper.ToRecord)], applied);
    }

    /// <summary>Every <c>{Name}|{Set}</c> key of the brand's field-override section; empty when it has none.</summary>
    public static IReadOnlyCollection<string> Keys(string? overridesPath, string brandSlug) =>
        Section(overridesPath, brandSlug)?.Keys.ToList() ?? [];

    /// <summary>
    /// The keys of the brand's field overrides that state a discontinuation (<c>isDiscontinued</c>,
    /// either way): a status a maintainer decided is the last word, which no rule may replace.
    /// </summary>
    public static OverrideKeys DiscontinuationKeys(string? overridesPath, string brandSlug) =>
        new((Section(overridesPath, brandSlug) ?? []).Where(o => o.Value?.IsDiscontinued is not null).Select(o => o.Key));

    /// <summary>The brand's field-override section, or null (none, a reserved name, or a section that does not bind).</summary>
    private static Dictionary<string, PaintOverride>? Section(string? overridesPath, string brandSlug) =>
        ReservedSections.Contains(brandSlug)
            ? null
            : Bind<Dictionary<string, PaintOverride>>(LoadRoot(overridesPath), brandSlug);

    /// <summary>One override entry, keyed <paramref name="key"/>, applied to one paint.</summary>
    private static Paint ApplyOne(Paint p, string brandSlug, string key, PaintOverride over)
    {
        bool colourless = (over.Colourless ?? p.Colourless) == true;
        // A role outside the closed vocabulary is a typo in a hand-edited file, and a typo
        // that silently published would be worse than a run that stopped: fail loudly here.
        if (over.Role is not null && !RoleClassifier.Vocabulary.Contains(over.Role))
        {
            throw new InvalidOperationException(
                $"overrides.yaml {brandSlug} '{key}': role '{over.Role}' is not in the vocabulary "
                + $"({string.Join(", ", RoleClassifier.Roles)})");
        }
        string newHex = over.Hex ?? p.Hex;
        int newR = p.R;
        int newG = p.G;
        int newB = p.B;

        // When hex is overridden, recompute RGB to keep them in sync
        if (over.Hex is not null && TryParseHex(over.Hex, out int r, out int g, out int b))
        {
            newR = r;
            newG = g;
            newB = b;
        }

        // The one path that can say "this is sold by WEIGHT, not by volume". It has to be a
        // fold and not a coalesce: `over.VolumeMl ?? p.VolumeMl` cannot express a clear (an
        // absent key and an explicit `volumeMl: null` are the same thing to YamlDotNet on an
        // `int?`), and VolumeEnricher has already written the table's guess into `p` by the
        // time this runs, so a weight assertion sitting beside it would publish `weightG: 250`
        // next to a still-wrong `volumeMl: 17`. See NetContents for the rule and for why the
        // container travels with it.
        NetContents.Claim contents = NetContents.Merge(
            new NetContents.Claim(over.VolumeMl, over.WeightG, over.Packaging),
            new NetContents.Claim(p.VolumeMl, p.WeightG, p.Packaging));

        // `suspected-discontinued` already reads as not on sale, so the flag alone would leave the
        // suspicion standing; an override that states the discontinuation settles it.
        bool settled = over.IsDiscontinued == true && p.Status == "suspected-discontinued";

        string name = over.Name ?? p.Name;
        string set = over.Set ?? p.Set;
        string? productCode = over.ProductCode ?? p.ProductCode;
        // The classifier read the paint as the source files it. One the override moves is read
        // again as what it is: a paint corrected out of a primer range is no primer.
        bool moved = (name, set, productCode) != (p.Name, p.Set, p.ProductCode);
        string? role = moved ? RoleClassifier.Classify(brandSlug, set, name, productCode) : p.Role;

        return p with
        {
            Status = settled ? "discontinued" : p.Status,
            StatusBasis = settled && p.StatusBasis is not null ? "override" : p.StatusBasis,
            StatusDate = settled ? null : p.StatusDate,
            Availability = settled ? "out_of_stock" : p.Availability,
            // Name/Set move the record's IDENTITY, so they are settled before the reconciler
            // sees it -- see PaintOverride.Name. A fresh paint has them already
            // (CorrectIdentities); an archived one gets them here.
            Name = name,
            Set = set,
            ProductCode = productCode,
            // COLOURLESS CLEARS THE COLOUR, and does it here rather than at the call sites.
            // The assertion and its consequence cannot be separated: a varnish that keeps a
            // #FFFFFF stand-in is still a node in the equivalence graph no matter what the
            // flag says. Doing it in this step also undoes any fill SwatchApplier made in
            // PaintCatalogApp, which runs BEFORE this one and cannot see the override.
            // An explicit `hex:` in the same block would be contradictory, so it loses.
            Hex = colourless ? "" : newHex,
            // A hand-set hex says where it came from; a cleared one has no basis left. Any
            // other hex keeps the basis the step that set it recorded (SwatchApplier).
            HexBasis = colourless ? null : over.Hex is not null ? HexBases.Override : p.HexBasis,
            // A gradient is a colour too, so it goes with the hex.
            Gradient = colourless ? null : p.Gradient,
            R = colourless ? 0 : newR,
            G = colourless ? 0 : newG,
            B = colourless ? 0 : newB,
            Colourless = over.Colourless ?? p.Colourless,
            // The per-record last word over the classifier. RoleInvariant checks the pair afterwards.
            Role = over.Role ?? role,
            VolumeMl = contents.VolumeMl,
            WeightG = contents.WeightG,
            Packaging = contents.Container,
            Ean = over.Ean ?? p.Ean,
            // Non-destructive: an override that supplies a NEW primary keeps the barcode it
            // displaced (plus any the override itself lists) instead of dropping it.
            AdditionalEans = BarcodeSet.Union(over.Ean ?? p.Ean, p.AdditionalEans, over.AdditionalEans, [p.Ean]),
            // Authoritative in BOTH directions, like every other field here: `bool?` makes an
            // explicit `false` distinguishable from an absent key, so writing one is a
            // deliberate statement that the source is wrong, not an accident.
            IsDiscontinued = over.IsDiscontinued ?? p.IsDiscontinued,
            // Same bool? discipline as IsDiscontinued above, and for the same reason: an
            // explicit `false` ("a source says this is set-exclusive") must stay
            // distinguishable from an absent key ("nobody said").
            SoldSeparately = over.SoldSeparately ?? p.SoldSeparately,
            PriceGbp = over.PriceGbp ?? p.PriceGbp,
            PriceUsd = over.PriceUsd ?? p.PriceUsd,
            PriceEur = over.PriceEur ?? p.PriceEur,
            PriceCad = over.PriceCad ?? p.PriceCad,
            SupersededBy = Blank(over.SupersededBy) ?? p.SupersededBy,
        };
    }

    /// <summary>
    /// The same field overrides, for records the reconciler carries forward UNCHANGED -- every
    /// record of a brand no source produced this run (a run without --harvest), and any
    /// pot a source stopped listing. <see cref="Apply"/> runs on the fresh working list before
    /// reconciliation, so until this existed a `colourless:` or `role:` line for such a record
    /// could never land, and the invariant's advice to declare one was advice that could not
    /// work for exactly the records the archive keeps longest.
    ///
    /// Routed through <see cref="Apply"/> itself rather than re-implemented, so the two cannot
    /// drift: each record is mapped to the working shape, overridden, and mapped back. That round
    /// trip is lossless (PaintRecordMapper); <c>status</c> and <c>availability</c> come back as
    /// archived unless the override itself changed the discontinuation, in which case the
    /// override's reading of it wins, exactly as it does on the fresh path, and a record whose
    /// status had a basis gets the basis <c>override</c>. An override that
    /// clears a stand-in hex or corrects a name moves the record's identity key IN PLACE here;
    /// there is no fresh twin to stitch to, so no alias is needed, and the next run in which a
    /// source produces the brand matches the corrected key directly.
    ///
    /// Only the FIELD overrides run here. `additions:` mint records that need the enrichment
    /// chain and a first-seen stamp, and `aliases:`/`retract:` belong to the reconciler, so all
    /// three still need a run in which a source produces the brand.
    /// </summary>
    public static IReadOnlyList<PaintRecord> ApplyToArchived(
        IReadOnlyList<PaintRecord> records, string brandSlug, string? overridesPath)
    {
        if (records.Count == 0 || string.IsNullOrEmpty(overridesPath) || !File.Exists(overridesPath))
            return records;

        List<Paint> working = records.Select(PaintRecordMapper.ToPaint).ToList();
        return Apply(working, brandSlug, overridesPath).Select(PaintRecordMapper.ToRecord).ToList();
    }

    /// <summary>
    /// The brand's <c>adopt:</c> entries -- <c>"{Name}|{Set}"</c> or the stored id of an archived
    /// record -> the roster release key it is -- for RosterAdoption's escape hatch. Empty when there
    /// are none.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Adoptions(string? overridesPath, string brandSlug)
    {
        var adopt = Bind<Dictionary<string, Dictionary<string, string>>>(LoadRoot(overridesPath), "adopt");
        return adopt?.GetValueOrDefault(brandSlug) is { } entries
            ? new Dictionary<string, string>(entries, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>
    /// The <c>formerIds:</c> entries of one brand: a retired id -> the id of the paint its record
    /// became, or null where it named something that is no paint.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> FormerIds(string? overridesPath, string brandSlug)
    {
        var former = Bind<Dictionary<string, Dictionary<string, string?>>>(LoadRoot(overridesPath), "formerIds");
        var declared = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach ((string retired, string? current) in former?.GetValueOrDefault(brandSlug) ?? [])
            declared[retired] = Blank(current);
        return declared;
    }

    /// <summary>
    /// The brand's declared successors: <c>"{Name}|{Set}"</c> -> the <c>supersededBy</c> its field
    /// override names (the same-brand <c>{Name}|{Set}</c> of the successor, or an id). The
    /// LineageLinker gives these precedence over a roster's links and a stored value.
    /// </summary>
    public static IReadOnlyDictionary<string, string> DeclaredSuccessors(string? overridesPath, string brandSlug)
    {
        var declared = new Dictionary<string, string>(StringComparer.Ordinal);
        if (ReservedSections.Contains(brandSlug))
            return declared;
        Dictionary<string, PaintOverride>? brandOverrides =
            Bind<Dictionary<string, PaintOverride>>(LoadRoot(overridesPath), brandSlug);
        foreach ((string key, PaintOverride? over) in brandOverrides ?? [])
        {
            if (Blank(over?.SupersededBy) is { } successor)
                declared[key] = successor.Trim();
        }
        return declared;
    }

    /// <summary>How many <c>additions:</c> entries the brand has (a roster brand mints none).</summary>
    public static int AdditionCount(string? overridesPath, string brandSlug) =>
        Bind<Dictionary<string, List<PaintAddition>>>(LoadRoot(overridesPath), "additions")
            ?.GetValueOrDefault(brandSlug)?.Count ?? 0;

    /// <summary>
    /// Appends MINTED paints from the overrides file's <c>additions</c> section — records a
    /// maintainer researched that no upstream source supplies at all (a range move, a
    /// reformulation), as opposed to <c>data/paints/harvest/*.yaml</c> additions, which are
    /// GENERATED from observed manufacturer-catalog listings and are overwritten wholesale by the
    /// next generator run.
    ///
    /// Shape (mirrors the harvest additions it sits beside):
    /// <code>
    /// additions:
    ///   citadel-colour:
    ///     - name: Hexwraith Flame
    ///       set: Contrast
    ///       productCode: '99189960060'
    /// </code>
    ///
    /// Called at the same point in the pipeline as the harvest additions — BEFORE the enrichment
    /// chain — so a minted paint picks up volume/container/type/finish/barcodes from the same
    /// tables a native paint does, and the field-override section below still gets the last word.
    /// A minted paint carries no colour (<c>hex: ""</c>, R/G/B 0) exactly like a harvest addition:
    /// the swatch-extraction pass or an explicit hex override fills it later.
    /// Idempotent on <c>{Name}|{Set}|{ProductCode}</c>, so it is a no-op once upstream catches up.
    /// </summary>
    public static IReadOnlyList<Paint> AppendAdditions(
        IReadOnlyList<Paint> paints, string brandSlug, string? overridesPath)
    {
        Dictionary<string, object?>? root = LoadRoot(overridesPath);
        var additions = Bind<Dictionary<string, List<PaintAddition>>>(root, "additions");
        if (additions is null ||
            !additions.TryGetValue(brandSlug, out List<PaintAddition>? brandAdditions) ||
            brandAdditions is not { Count: > 0 })
        {
            return paints;
        }

        var existing = new HashSet<string>(
            paints.Select(p => $"{p.Name}|{p.Set}|{p.ProductCode}"), StringComparer.OrdinalIgnoreCase);

        List<Paint> result = paints.ToList();
        foreach (PaintAddition addition in brandAdditions)
        {
            if (addition is null || Blank(addition.Name) is null || Blank(addition.Set) is null)
                continue;
            string code = Blank(addition.ProductCode) ?? "";
            if (!existing.Add($"{addition.Name}|{addition.Set}|{code}"))
                continue;

            result.Add(new Paint
            {
                Name = addition.Name!,
                Set = addition.Set!,
                ProductCode = Blank(addition.ProductCode),
                R = 0,
                G = 0,
                B = 0,
                Hex = "",
                Ean = Blank(addition.Ean),
                ImageUrl = Blank(addition.ImageUrl),
                SupersededBy = Blank(addition.SupersededBy),
                SoldSeparately = addition.SoldSeparately,
                VolumeMl = addition.VolumeMl,
                Packaging = Blank(addition.Packaging),
                Status = Blank(addition.Status),
                IsDiscontinued = PaintRecordMapper.CountsAsDiscontinued(addition.Status),
            });
        }

        return result;
    }

    internal static bool TryParseHex(string hex, out int r, out int g, out int b)
    {
        r = g = b = 0;
        string value = hex.StartsWith('#') ? hex[1..] : hex;
        if (value.Length != 6) return false;

        if (int.TryParse(value[0..2], System.Globalization.NumberStyles.HexNumber, null, out r) &&
            int.TryParse(value[2..4], System.Globalization.NumberStyles.HexNumber, null, out g) &&
            int.TryParse(value[4..6], System.Globalization.NumberStyles.HexNumber, null, out b))
        {
            return true;
        }

        r = g = b = 0;
        return false;
    }

    /// <summary>Parses the whole file into an untyped tree; null when absent or malformed.</summary>
    private static Dictionary<string, object?>? LoadRoot(string? overridesPath)
    {
        if (string.IsNullOrEmpty(overridesPath) || !File.Exists(overridesPath))
            return null;
        try
        {
            return YamlDeserializer.Deserialize<Dictionary<string, object?>>(File.ReadAllText(overridesPath));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Binds ONE top-level node to a typed shape. A section that fails to bind yields null and
    /// leaves every other section readable — the file is hand-edited, and one mistyped section
    /// must not take the rest of it down with it.
    /// </summary>
    private static T? Bind<T>(Dictionary<string, object?>? root, string key) where T : class
    {
        if (root is null || !root.TryGetValue(key, out object? node) || node is null)
            return null;
        try
        {
            return YamlDeserializer.Deserialize<T>(NodeSerializer.Serialize(node));
        }
        catch
        {
            return null;
        }
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}

/// <summary>
/// What <see cref="OverrideApplier.ApplyByAnyName"/> did: the paints, every key that named one of
/// them, and every paint two keys named (neither applied).
/// </summary>
public sealed record RosterOverrides(List<Paint> Paints, IReadOnlySet<string> Matched, IReadOnlyList<string> Violations);

/// <summary>
/// Override entry for a single paint. Null fields are not overridden.
/// </summary>
public record PaintOverride
{
    /// <summary>
    /// States that this product has no colour -- see <see cref="Models.PaintRecord.Colourless"/>.
    /// Writing it also CLEARS the record's hex and R/G/B, so it is the one override that removes
    /// data rather than supplying it; that is deliberate, because the stand-in greys it removes
    /// are what put mediums and varnishes into the colour-equivalence graph.
    /// </summary>
    public bool? Colourless { get; init; }

    /// <summary>
    /// States what this product is FOR -- see <see cref="Models.PaintRecord.Role"/> -- when the
    /// <see cref="RoleClassifier"/> gets it wrong for one record. Must be a slug from
    /// <see cref="RoleClassifier.Roles"/>; anything else fails the run. A varnish, medium or
    /// cleaner declared here still needs <see cref="Colourless"/> beside it, or
    /// <see cref="RoleInvariant"/> refuses the archive.
    /// </summary>
    public string? Role { get; init; }

    /// <summary>
    /// Corrected NAME, and with <see cref="Set"/> the last of the four identity components to get
    /// a pre-reconciliation rewrite. Identity is `set|name|productCode|hex`, and until now only
    /// productCode and hex could be moved here — so a base-sourced record whose upstream NAME was
    /// wrong could not be corrected at all. Not for want of a rule: `aliases:` stitches a rename
    /// to its old record, but only if the old identity key is VACATED, and
    /// <see cref="CatalogReconciler"/> seeds `consumed` with every key the fresh parse re-asserts
    /// (CatalogReconciler.cs:38-46). The base re-asserts the misspelled name every run, so the
    /// alias was refused and the run minted a duplicate with today's firstSeen instead.
    ///
    /// Writing it here fixes that the same way the army-painter `Brainmatter Beige` code
    /// correction already does: <see cref="OverrideApplier.CorrectIdentities"/> runs before anything
    /// else reads the paint, so the old key is never asserted and the paired `aliases:` entry fires.
    /// A rename therefore still REQUIRES its alias — without one the reconciler sees an unknown
    /// key, mints, and strands the original.
    ///
    /// THE LOOKUP KEY IS THE OLD NAME AND STAYS THAT WAY. An override is found by
    /// `{Name}|{Set}` as the BASE emits it, so a block that renames must keep the misspelling as
    /// its own key forever; "tidying" it to the corrected name silently disables the correction.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>Corrected SET. Same mechanism and same alias requirement as <see cref="Name"/>.</summary>
    public string? Set { get; init; }

    public string? ProductCode { get; init; }
    public string? Hex { get; init; }
    public int? VolumeMl { get; init; }
    /// <summary>
    /// NET CONTENTS in grams — and the only mechanism in the pipeline that can retire a volume.
    /// Writing it is a statement that this product is measured by mass, so
    /// <see cref="NetContents.Merge"/> drops <see cref="VolumeMl"/> and <see cref="Packaging"/>
    /// rather than leaving the record claiming both (see that class for why the coalesce every
    /// other field here uses cannot do the job).
    /// </summary>
    public int? WeightG { get; init; }
    public string? Packaging { get; init; }
    /// <summary>See PaintRecord.SoldSeparately. `false` states set-exclusivity; null is unstated.</summary>
    public bool? SoldSeparately { get; init; }
    public string? Ean { get; init; }
    /// <summary>Extra barcodes for this paint (see PaintRecord.AdditionalEans).</summary>
    public List<string>? AdditionalEans { get; init; }

    /// <summary>
    /// Marks a paint the manufacturer no longer sells, which drives `status: discontinued` and
    /// `availability: out_of_stock` via PaintRecordMapper. It exists as an override because
    /// discontinuation is an ABSENCE -- the upstream source simply stops listing a paint, so it
    /// cannot assert it. A researched, cited decision recorded as data is the honest shape. A brand
    /// built from a roster is the exception: GW's evidence states its status, and an override that
    /// flips one is reported every run (PaintCatalogApp).
    /// </summary>
    public bool? IsDiscontinued { get; init; }
    /// <summary>
    /// Manufacturer list price. Availability deliberately does not travel with it: price evidence
    /// carries no stock signal, and one paint identity spans several retail SKUs whose stock
    /// differs.
    /// </summary>
    public decimal? PriceGbp { get; init; }
    public decimal? PriceUsd { get; init; }
    public decimal? PriceEur { get; init; }
    public decimal? PriceCad { get; init; }
    /// <summary>
    /// <c>{Name}|{Set}</c> of the paint that replaced this one (same brand), or its id (any brand).
    /// The ONE declared lineage direction, and it wins over a roster's link; LineageLinker resolves
    /// it to an id and derives the reverse (`supersedes`).
    /// </summary>
    public string? SupersededBy { get; init; }
}

/// <summary>A minted paint from the overrides file's <c>additions</c> section.</summary>
public record PaintAddition
{
    /// <summary>See PaintRecord.SoldSeparately. Written only when a source states it.</summary>
    public bool? SoldSeparately { get; init; }
    public string? Name { get; init; }
    public string? Set { get; init; }
    public string? ProductCode { get; init; }
    public string? Ean { get; init; }
    public string? ImageUrl { get; init; }
    public string? SupersededBy { get; init; }
    /// <summary>The bottle's own size, where the range is also sold in another (<see cref="Configuration.VolumeTable"/>).</summary>
    public int? VolumeMl { get; init; }
    public string? Packaging { get; init; }
    /// <inheritdoc cref="HarvestApplier.HarvestEntry.Status"/>
    public string? Status { get; init; }
    /// <summary>Provenance for the human reader; not consumed by the pipeline.</summary>
    public string? Source { get; init; }
    public string? SourceUrl { get; init; }
}

/// <summary>Barcode-set helpers shared by the enrichers and the reconciler.</summary>
public static class BarcodeSet
{
    /// <summary>
    /// The one spelling both catalogs give a barcode: 13 digits, a 12-digit UPC-A behind a zero, as
    /// <c>warhub_acquisition/ean.py</c> writes the products'. The 8 digits of an EAN-8 stay 8. Null for
    /// a blank.
    /// </summary>
    public static string? Canonical(string? barcode)
    {
        string trimmed = barcode?.Trim() ?? "";
        return trimmed.Length == 0 ? null : trimmed.Length == 12 && trimmed.All(char.IsAsciiDigit) ? "0" + trimmed : trimmed;
    }

    /// <summary>
    /// Every extra barcode in its <see cref="Canonical"/> spelling, deduped and ordinal-sorted, with
    /// the primary removed and blanks dropped. Returns null (never an empty list) so the key is omitted
    /// from YAML/JSON rather than churning every archive file with `additionalEans: []`.
    /// </summary>
    public static List<string>? Union(string? primary, params IEnumerable<string?>?[] sources)
    {
        string? own = Canonical(primary);
        var set = new SortedSet<string>(StringComparer.Ordinal);
        foreach (IEnumerable<string?>? source in sources)
        {
            if (source is null) continue;
            foreach (string? value in source)
            {
                if (Canonical(value) is { } extra && extra != own)
                    set.Add(extra);
            }
        }
        return set.Count > 0 ? set.ToList() : null;
    }
}
