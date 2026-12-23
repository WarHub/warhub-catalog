using System.Text.RegularExpressions;
using WarHub.CatalogStore;
using WarHub.CatalogStore.Reconcile;
using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Reconcile;

/// <summary>
/// Adapts <see cref="PaintRecord"/> to the generic reconciler.
///
/// TWO IDENTITIES. A record a roster built (it carries a <see cref="PaintRecord.ReleaseKey"/>) is
/// the release that key names, whatever its name, codes or colour say this run: its identity is
/// <c>release:</c> plus the normalized key, and a fresh roster record merges onto it through
/// <see cref="MergeRelease"/>. Every other record keeps the composite identity
/// <c>set|name|productCode|hex</c> and today's <see cref="Merge"/>.
/// </summary>
/// <param name="nameSources">
/// Release key -> where the fresh name came from (<see cref="NameSources"/>) for the brand being
/// reconciled; it decides whether a fresh name may replace an archived one. Not archived, so it
/// travels beside the records rather than on them. Null for a brand built without a roster.
/// </param>
public sealed partial class PaintRecordAdapter(IReadOnlyDictionary<string, string>? nameSources = null)
    : ICatalogRecordAdapter<PaintRecord>
{
    private const string ReleasePrefix = "release:";

    public string IdentityKey(PaintRecord r) => string.IsNullOrWhiteSpace(r.ReleaseKey)
        ? CompositeKey(r)
        : ReleasePrefix + NameNormalizer.Normalize(r.ReleaseKey);

    /// <summary>The composite identity <c>set|name|productCode|hex</c>, normalized per component.</summary>
    public static string CompositeKey(PaintRecord r) => string.Join('|',
        NameNormalizer.Normalize(r.Details.Set),
        NameNormalizer.Normalize(r.Name),
        NameNormalizer.Normalize(r.ProductCode ?? ""),
        NameNormalizer.Normalize(r.Details.Hex));

    /// <summary>
    /// Where a record sits in its brand file: the composite key, then the release key and the id
    /// to break ties. Not the identity, so a record a roster adopts keeps its place in the file and
    /// the diff of that run shows what changed on it, not a reordered file.
    /// </summary>
    public static string FileOrderKey(PaintRecord r) => string.Join('\u0001',
        CompositeKey(r), NameNormalizer.Normalize(r.ReleaseKey ?? ""), r.Id ?? "");

    // Composite key is strong; product codes / image URLs are non-unique/empty in paint data,
    // so URL-based rename detection is disabled. Genuine renames use aliases: overrides.
    public string? Url(PaintRecord r) => null;

    /// <summary>
    /// Where an archived picture is now, or null when its site no longer serves any. A picture is kept
    /// when a run has none, so a dead link would otherwise stay for good. Vallejo's former site sends
    /// every one of its pictures to its new shop, which answers 404. Green Stuff World's shop answers
    /// 404 too, and its image server has the picture under the same number (both 2026-12-23).
    /// </summary>
    private static string? Living(string? imageUrl) =>
        imageUrl is null || imageUrl.StartsWith("https://acrylicosvallejo.com/", StringComparison.OrdinalIgnoreCase)
            ? null
            : FormerGreenStuffWorldPicture().Replace(imageUrl, "https://cdn.greenstuffworld.com/products/originals/$1.jpg");

    [GeneratedRegex(@"^https://www\.greenstuffworld\.com/(\d+)-large_default/.+$", RegexOptions.IgnoreCase)]
    private static partial Regex FormerGreenStuffWorldPicture();

    public PaintRecord Merge(PaintRecord existing, PaintRecord fresh) =>
        string.IsNullOrWhiteSpace(fresh.ReleaseKey) ? MergeClassic(existing, fresh) : MergeRelease(existing, fresh);

    /// <summary>
    /// A fresh ROSTER record onto the archived record of the same release. The roster is the
    /// manufacturer's own evidence, so it is authoritative for everything it states, in both
    /// directions -- status with its basis and date, lineage, SKUs, dates, colour family, group and
    /// tone, code, set, pot size, and the barcodes, which may SHRINK when a barcode moves to the
    /// release that now holds it (PaintCatalogApp refuses a run that would lose one outright).
    /// What the roster cannot state is kept: the id and first sighting, a colour (taken from
    /// fresh only when fresh has one, with the basis that came with it), a gradient, an image or a
    /// price this run carries none of. The name is replaced only by GW's own storefront spelling or
    /// an overrides.yaml rename, and only when it differs beyond case and spacing; the old name then
    /// becomes a former name. A name the roster derived from a trade description never replaces one.
    /// The declarations (lineage links, soldSeparately, colourless) and the derived facets follow
    /// <see cref="MergeClassic"/>.
    /// </summary>
    public PaintRecord MergeRelease(PaintRecord existing, PaintRecord fresh)
    {
        bool authoritativeName = fresh.ReleaseKey is { } key
            && nameSources?.GetValueOrDefault(key) is NameSources.Storefront or NameSources.Override;
        bool renamed = authoritativeName
            && NameNormalizer.Normalize(fresh.Name) != NameNormalizer.Normalize(existing.Name);
        string name = renamed ? fresh.Name : existing.Name;
        // A colourless record has no colour to keep: the roster or override that says so clears it
        // here as it does on every other path. Otherwise a colour is taken only from a fresh record
        // that has one, and its basis travels with it.
        bool colourless = fresh.Colourless == true;
        bool freshColour = !string.IsNullOrWhiteSpace(fresh.Details.Hex);
        PaintDetails colour = colourless
            ? fresh.Details with { R = 0, G = 0, B = 0, Hex = "", HexBasis = null }
            : freshColour ? fresh.Details : existing.Details;

        return existing with
        {
            Name = name,
            Id = string.IsNullOrWhiteSpace(existing.Id) ? fresh.Id : existing.Id,
            // The two keys are equal by identity; like the id, a key once stored is kept.
            ReleaseKey = Pick(existing.ReleaseKey, fresh.ReleaseKey),
            Status = fresh.Status,
            StatusBasis = fresh.StatusBasis,
            StatusDate = fresh.StatusDate,
            Availability = fresh.Availability,
            Introduced = fresh.Introduced,
            Lineage = fresh.Lineage,
            FormerNames = FormerNames(name, existing.FormerNames, renamed ? [existing.Name] : [], fresh.FormerNames),
            ProductCode = fresh.ProductCode,
            Ean = fresh.Ean,
            AdditionalEans = fresh.AdditionalEans is { Count: > 0 } extra ? [.. extra] : null,
            Skus = fresh.Skus,
            ImageUrl = Pick(fresh.ImageUrl, existing.ImageUrl),
            PriceGbp = fresh.PriceGbp ?? existing.PriceGbp,
            PriceUsd = fresh.PriceUsd ?? existing.PriceUsd,
            PriceEur = fresh.PriceEur ?? existing.PriceEur,
            PriceCad = fresh.PriceCad ?? existing.PriceCad,
            Supersedes = fresh.Supersedes,
            SupersededBy = fresh.SupersededBy,
            SoldSeparately = fresh.SoldSeparately,
            Colourless = fresh.Colourless,
            Role = Pick(fresh.Role, existing.Role),
            Details = existing.Details with
            {
                Set = fresh.Details.Set,
                R = colour.R,
                G = colour.G,
                B = colour.B,
                Hex = colour.Hex,
                HexBasis = colour.HexBasis,
                Gradient = colourless ? null : fresh.Details.Gradient ?? existing.Details.Gradient,
                ColourFamily = fresh.Details.ColourFamily,
                ColourGroup = fresh.Details.ColourGroup,
                Tone = fresh.Details.Tone,
                // The net contents are the roster's whole claim (NetContents: a claim is atomic),
                // silence included: a release whose size GW does not state has none. The container
                // is the VolumeTable's word for the set, kept when the set has no row.
                VolumeMl = fresh.Details.VolumeMl,
                WeightG = fresh.Details.WeightG,
                Container = Pick(fresh.Details.Container, existing.Details.Container),
                Type = Pick(fresh.Details.Type, existing.Details.Type),
                Finish = Pick(fresh.Details.Finish, existing.Details.Finish),
            },
        };
    }

    /// <summary>
    /// Every former name once, the first spelling of each kept, none equal to the current name
    /// (all compared normalized), ordinal-sorted; null when there are none.
    /// </summary>
    private static List<string>? FormerNames(string current, params IEnumerable<string>?[] sources)
    {
        string self = NameNormalizer.Normalize(current);
        var seen = new HashSet<string>(StringComparer.Ordinal) { self };
        var names = new List<string>();
        foreach (string name in sources.SelectMany(s => s ?? []))
        {
            if (!string.IsNullOrWhiteSpace(name) && seen.Add(NameNormalizer.Normalize(name)))
                names.Add(name.Trim());
        }
        return names.Count > 0 ? [.. names.Order(StringComparer.Ordinal)] : null;
    }

    /// <summary>Today's merge, for every record no roster built.</summary>
    public PaintRecord MergeClassic(PaintRecord existing, PaintRecord fresh)
    {
        // THE ARCHIVE MUST BE ABLE TO FORGET A VOLUME. Until 2026-08-06 this block was
        // `VolumeMl = fresh ?? existing` plus `Pick` on the container, so a value once committed
        // could never be withdrawn -- and the two Green Stuff World tubs measured in grams would
        // have kept re-inheriting the `volumeMl: 17` already on disk even after every upstream
        // writer stopped producing it. NetContents makes a stated mass replace the pair, in
        // exactly the same shape it does in OverrideApplier, so the two cannot drift.
        NetContents.Claim contents = NetContents.Merge(
            new NetContents.Claim(fresh.Details.VolumeMl, fresh.Details.WeightG, fresh.Details.Container),
            new NetContents.Claim(existing.Details.VolumeMl, existing.Details.WeightG, existing.Details.Container));

        // A harvest that finds the paint nowhere at its maker's only suspects the end of it, so it
        // does not take back a withdrawal.
        bool freshStatusWins = fresh.Status is "discontinued" or "delisted"
            || (fresh.Status == "suspected-discontinued" && existing.Status != "discontinued");
        return existing with
        {
            // FirstSeen, Category and the identity components (Set/Hex/ProductCode) are immutable. The
            // name is too, up to its capitals and spacing, which the identity key does not see: there
            // this run's spelling wins, or a correction like `Blue Fs15044` -> `Blue FS15044` could
            // never arrive.
            Name = NameNormalizer.Normalize(fresh.Name) == NameNormalizer.Normalize(existing.Name) ? fresh.Name : existing.Name,
            // The stored id is immutable, and it survives ApplyRename too, which is the point of storing
            // it: a renamed or re-coloured paint keeps the id consumers already hold. No source
            // produces an id, so fresh can only offer one where the archive has none. The release
            // key ties the record to its roster row and is kept the same way.
            Id = string.IsNullOrWhiteSpace(existing.Id) ? fresh.Id : existing.Id,
            ReleaseKey = Pick(existing.ReleaseKey, fresh.ReleaseKey),
            Status = freshStatusWins ? fresh.Status : existing.Status,
            // The basis and date describe whichever status was kept, so they travel with it.
            StatusBasis = freshStatusWins ? fresh.StatusBasis : existing.StatusBasis,
            StatusDate = freshStatusWins ? fresh.StatusDate : existing.StatusDate,
            // Manufacturer evidence, kept like a price: a fresh value wins, a run whose source says
            // nothing keeps the last known one. No classic source states any of these.
            Introduced = Pick(fresh.Introduced, existing.Introduced),
            Lineage = Pick(fresh.Lineage, existing.Lineage),
            FormerNames = fresh.FormerNames ?? existing.FormerNames,
            Skus = fresh.Skus ?? existing.Skus,
            Availability = Pick(fresh.Availability, existing.Availability) ?? "unknown",
            Ean = Enrichment.BarcodeSet.Canonical(Pick(fresh.Ean, existing.Ean)),
            // Non-destructive re-barcoding. EAN is not part of the identity key (set|name|productCode|
            // hex), so a fresh harvest carrying a DIFFERENT barcode lands on this same record and
            // `Pick` hands the primary slot to fresh -- which previously destroyed the stored barcode
            // outright. Keep it: a paint bought years ago must stay resolvable by the barcode on the
            // pot the owner actually has.
            AdditionalEans = Enrichment.BarcodeSet.Union(
                Pick(fresh.Ean, existing.Ean), existing.AdditionalEans, fresh.AdditionalEans, [existing.Ean])
                is { Count: > 0 } merged ? [.. merged] : null,
            ImageUrl = Pick(Living(fresh.ImageUrl), Living(existing.ImageUrl)),
            // Price is EVIDENCE (a harvest bridge / hand override), so it behaves like Ean and ImageUrl:
            // a fresh figure wins, a run that simply carries no price keeps the last known one rather
            // than blanking a record because this run's bridge did not quote it.
            PriceGbp = fresh.PriceGbp ?? existing.PriceGbp,
            PriceUsd = fresh.PriceUsd ?? existing.PriceUsd,
            PriceEur = fresh.PriceEur ?? existing.PriceEur,
            PriceCad = fresh.PriceCad ?? existing.PriceCad,
            // Lineage and set-exclusivity are DECLARATIONS (overrides.yaml), not evidence: fresh is
            // authoritative in both directions, INCLUDING clearing. Withdrawing the declaration must
            // actually withdraw the link -- mirroring the product side, where the resolver recomputes
            // it from matches.yaml every run. Records absent from `fresh` never reach Merge, so
            // nothing else can be cleared.
            Supersedes = fresh.Supersedes,
            SupersededBy = fresh.SupersededBy,
            // `soldSeparately` was MISSING from this with-list until 2026-08-11, so the declaration
            // could only ever land on the INSERT path -- the one run that mints a brand-new record.
            // A pot already in the archive could never GAIN it (existing `null` won), and one that
            // had it could never LOSE it. AK17082 carries `false` today only because that was the
            // run that created it. Note this is a BARE assignment and not `fresh ?? existing`: the
            // tri-state's `false` is a claim a named source made in words, so deleting the source
            // has to restore `null` ("no source said"), exactly as for the two lines above. Coalesce
            // here and withdrawal becomes impossible in the other direction instead.
            SoldSeparately = fresh.SoldSeparately,
            // Declarative like SoldSeparately: it comes from the override block, so the FRESH
            // side is authoritative and a cleared block must clear the record.
            Colourless = fresh.Colourless,
            // DERIVED every run by RoleClassifier from brand, range and name -- none of which
            // change under a composite-key match -- or declared by a `role:` override, so fresh
            // is authoritative whenever it says anything: a rule change must reach every live
            // record. `Pick` rather than a bare assignment only so that a fresh record carrying
            // no role at all (a unit test's, never the tool's) cannot blank an archived one.
            Role = Pick(fresh.Role, existing.Role),
            Details = existing.Details with
            {
                // The hex itself is part of the identity key, so both sides hold the same one;
                // a basis this run's fill states wins, and a run that states none (the upstream
                // row now carries the very hex a chart once filled) keeps the one recorded.
                HexBasis = Pick(fresh.Details.HexBasis, existing.Details.HexBasis),
                Gradient = fresh.Details.Gradient ?? existing.Details.Gradient,
                ColourFamily = Pick(fresh.Details.ColourFamily, existing.Details.ColourFamily),
                ColourGroup = Pick(fresh.Details.ColourGroup, existing.Details.ColourGroup),
                Tone = fresh.Details.Tone ?? existing.Details.Tone,
                VolumeMl = contents.VolumeMl,
                WeightG = contents.WeightG,
                Container = contents.Container,
                Type = Pick(fresh.Details.Type, existing.Details.Type),
                Finish = Pick(fresh.Details.Finish, existing.Details.Finish),
            },
        };
    }

    public PaintRecord WithFirstSeen(PaintRecord r, string isoDate) => r with { FirstSeen = isoDate };

    public bool HasFirstSeen(PaintRecord r) => !string.IsNullOrWhiteSpace(r.FirstSeen);

    // A rename/alias moves the record to FRESH's identity — the stored record must carry the
    // identity fields its new key was computed from, or the key and the record disagree and
    // the alias has to fire again every run forever. For a pure name rename these assignments
    // are no-ops (identity fields matched); for a colour backfill (empty-hex archive record
    // aliased to its hex-carrying fresh twin — see the auto-alias pass in PaintCatalogApp)
    // they are what actually lands the colour. History (FirstSeen, status, availability
    // backfills) still comes from `existing` via Merge, and the declarations (lineage,
    // soldSeparately) from `fresh` via that same call -- an aliased record needs no separate
    // handling here precisely because every field decision is made once, in Merge.
    public PaintRecord ApplyRename(PaintRecord existing, PaintRecord fresh)
    {
        PaintRecord merged = Merge(existing, fresh);
        return merged with
        {
            Name = fresh.Name,
            ProductCode = fresh.ProductCode,
            Details = merged.Details with
            {
                Set = fresh.Details.Set,
                Hex = fresh.Details.Hex,
                // The basis describes the hex it came with, so it moves with it -- null included.
                HexBasis = fresh.Details.HexBasis,
                R = fresh.Details.R,
                G = fresh.Details.G,
                B = fresh.Details.B,
            },
        };
    }

    private static string? Pick(string? fresh, string? existing) =>
        string.IsNullOrWhiteSpace(fresh) ? existing : fresh;
}

/// <summary>Where a fresh roster record's name came from (see PaintRecordAdapter.MergeRelease).</summary>
public static class NameSources
{
    /// <summary>GW's own storefront spelling: replaces an archived name.</summary>
    public const string Storefront = "storefront";
    /// <summary>Derived from a trade description: never replaces an archived name.</summary>
    public const string Trade = "trade";
    /// <summary>The spelling of GW's former webstore: never replaces an archived name.</summary>
    public const string Archive = "archive";
    /// <summary>An overrides.yaml <c>name:</c>: the last word, like every field override.</summary>
    public const string Override = "override";
}
