using System.Text.RegularExpressions;
using WarHub.CatalogStore;
using WarHub.PaintCatalog.Tool.Configuration;
using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;

namespace WarHub.PaintCatalog.Tool.Roster;

/// <summary>
/// One brand's roster, <c>data/paints/rosters/&lt;brandSlug&gt;.yaml</c>: every release of the
/// brand's paints the manufacturer's own evidence attests, one row per release (a brand label,
/// range and pot size of one colour). Written by
/// <c>tools/acquisition/scripts/gen_gw_paint_roster.py</c> as a pure function of committed evidence:
/// GW's own, and the barcodes shops state for GW's pots; this tool only reads it. A brand with a roster takes its fresh records from it, and
/// from nothing else (PaintCatalogApp's <c>--rosters</c>).
/// </summary>
public sealed class PaintRoster
{
    public string Brand { get; set; } = "";
    public string BrandSlug { get; set; } = "";
    public List<RosterRelease> Releases { get; set; } = [];
}

/// <summary>One release as the roster states it. Null and empty keys are omitted from the file.</summary>
public sealed class RosterRelease
{
    public string ReleaseKey { get; set; } = "";
    public string? Lineage { get; set; }
    public string Name { get; set; } = "";
    /// <summary>
    /// <c>storefront</c> when <see cref="Name"/> is GW's own storefront spelling, <c>trade</c> when it
    /// was derived from a trade description, <c>archive</c> when GW's former webstore spelled it so.
    /// Decides whether the name may replace an archived one (PaintRecordAdapter.MergeRelease).
    /// </summary>
    public string NameSource { get; set; } = "";
    public List<string>? FormerNames { get; set; }
    public string Set { get; set; } = "";
    public int? VolumeMl { get; set; }
    public string Status { get; set; } = "";
    public string StatusBasis { get; set; } = "";
    public string? StatusDate { get; set; }
    public string? Introduced { get; set; }
    public string? ProductCode { get; set; }
    public string? Ean { get; set; }
    public List<string>? AdditionalEans { get; set; }
    /// <summary>
    /// The barcodes among <see cref="Ean"/> and <see cref="AdditionalEans"/> that shops state and GW
    /// does not. The archive takes them like the others; who said so stays in the roster.
    /// </summary>
    public List<RosterShopBarcode>? ShopBarcodes { get; set; }
    public List<RosterSku>? Skus { get; set; }
    public string? ColourFamily { get; set; }
    public bool? Colourless { get; set; }
    public string? ColourGroup { get; set; }
    public int? Tone { get; set; }
    public string? ImageUrl { get; set; }
    public List<RosterLink>? Supersedes { get; set; }
    /// <summary>The ONE release that replaced this one, or null; the roster reports conflicts instead of writing two.</summary>
    public RosterLink? SupersededBy { get; set; }

    /// <summary>Every barcode of the release: its ean, its additional eans and its SKUs' eans.</summary>
    public IEnumerable<string> Barcodes() =>
        new[] { Ean }.Concat(AdditionalEans ?? []).Concat((Skus ?? []).Select(s => s.Ean))
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => e!.Trim());

    /// <summary>Every trade code of the release: its product code and its SKUs' codes.</summary>
    public IEnumerable<string> Codes() =>
        new[] { ProductCode }.Concat((Skus ?? []).Select(s => s.Code))
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c!.Trim());
}

/// <summary>A barcode of a release that no GW evidence states, and the sources that do.</summary>
public sealed class RosterShopBarcode
{
    public string Ean { get; set; } = "";
    public List<string>? StatedBy { get; set; }
}

/// <summary>One trade code of a release. <see cref="Listed"/> is the roster's own (not archived).</summary>
public sealed class RosterSku
{
    public string Code { get; set; } = "";
    public string? Ean { get; set; }
    public string? Region { get; set; }
    public string? Introduced { get; set; }
    public string? Withdrawn { get; set; }
    public bool? Listed { get; set; }
}

/// <summary>A release of any roster brand, named by its brand slug and release key.</summary>
public sealed class RosterLink
{
    public string BrandSlug { get; set; } = "";
    public string ReleaseKey { get; set; } = "";
    /// <summary><c>relabel</c> (brand label changed), <c>resize</c> (pot size) or <c>range</c> (set).</summary>
    public string Reason { get; set; } = "";
}

/// <summary>
/// Loads the roster directory. STRICT, like a brand archive and for the same reason in reverse:
/// the roster is a contract between two programs, and a key this tool does not know, a value
/// outside a vocabulary or a repeated release key is a generator this tool has not caught up with,
/// so the run stops (refuse rather than guess) instead of building records from half a row.
/// </summary>
public static partial class RosterLoader
{
    public static readonly IReadOnlySet<string> NameSources =
        new HashSet<string>(StringComparer.Ordinal) { "storefront", "trade", "archive" };

    public static readonly IReadOnlySet<string> Statuses =
        new HashSet<string>(StringComparer.Ordinal) { "current", "upcoming", "suspected-discontinued", "discontinued" };

    /// <summary>
    /// What a roster may name as the basis of a status: the archive's vocabulary without
    /// <c>override</c>, which only this tool writes (an overrides.yaml flip).
    /// </summary>
    public static readonly IReadOnlySet<string> StatusBases = new HashSet<string>(StringComparer.Ordinal)
    {
        "gw-storefront", "gw-register", "gw-trade", "gw-code-map", "superseded", "absent-from-gw-storefront",
    };

    public static readonly IReadOnlySet<string> LinkReasons =
        new HashSet<string>(StringComparer.Ordinal) { "relabel", "resize", "range" };

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex IsoDate();

    /// <summary>
    /// Every <c>&lt;slug&gt;.yaml</c> under <paramref name="directory"/>, keyed by brand slug. A
    /// missing or unnamed directory is no rosters at all (every brand then builds as before); a
    /// file that is malformed, names another brand or breaks a rule below throws
    /// <see cref="InvalidDataException"/>.
    /// </summary>
    public static IReadOnlyDictionary<string, PaintRoster> Load(string? directory)
    {
        var rosters = new Dictionary<string, PaintRoster>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            return rosters;

        foreach (string file in Directory.GetFiles(directory, "*.yaml").Order(StringComparer.Ordinal))
        {
            string slug = Path.GetFileNameWithoutExtension(file);
            PaintRoster? roster;
            try
            {
                roster = CatalogSerializer.CreateStrictDeserializer().Deserialize<PaintRoster>(File.ReadAllText(file));
            }
            catch (YamlDotNet.Core.YamlException ex)
            {
                throw new InvalidDataException($"roster {file}: {ex.Message}", ex);
            }
            if (roster is null)
                throw new InvalidDataException($"roster {file}: empty");
            List<string> problems = Problems(roster, slug);
            if (problems.Count > 0)
                throw new InvalidDataException($"roster {file}:\n  " + string.Join("\n  ", problems));
            rosters[slug] = roster;
        }
        return rosters;
    }

    /// <summary>Every rule the roster breaks, one line each; empty when it is usable.</summary>
    public static List<string> Problems(PaintRoster roster, string fileSlug)
    {
        var problems = new List<string>();
        if (roster.BrandSlug != fileSlug)
            problems.Add($"brandSlug '{roster.BrandSlug}' is not the file's name '{fileSlug}'");
        if (BrandRegistry.GetBySlug(roster.BrandSlug) is not { } brand)
            problems.Add($"brandSlug '{roster.BrandSlug}' is not a registered brand");
        else if (roster.Brand != brand.DisplayName)
            problems.Add($"brand '{roster.Brand}' is not the registry's '{brand.DisplayName}'");
        if (roster.Releases is not { Count: > 0 })
            problems.Add("no releases");

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (RosterRelease r in roster.Releases ?? [])
        {
            string where = $"release '{r.ReleaseKey}'";
            if (string.IsNullOrWhiteSpace(r.ReleaseKey))
                problems.Add("a release has no releaseKey");
            else if (!keys.Add(r.ReleaseKey))
                problems.Add($"{where} is listed twice");
            if (string.IsNullOrWhiteSpace(r.Name))
                problems.Add($"{where}: no name");
            if (string.IsNullOrWhiteSpace(r.Set))
                problems.Add($"{where}: no set");
            if (!NameSources.Contains(r.NameSource))
                problems.Add($"{where}: nameSource '{r.NameSource}' is not one of {string.Join(", ", NameSources.Order())}");
            if (!Statuses.Contains(r.Status))
                problems.Add($"{where}: status '{r.Status}' is not one of {string.Join(", ", Statuses.Order())}");
            if (!StatusBases.Contains(r.StatusBasis))
                problems.Add($"{where}: statusBasis '{r.StatusBasis}' is not one of {string.Join(", ", StatusBases.Order())}");
            if (r.VolumeMl is <= 0)
                problems.Add($"{where}: volumeMl {r.VolumeMl} is not a volume");
            if (r.Tone is < 1)
                problems.Add($"{where}: tone {r.Tone} is below 1");
            foreach ((string field, string? value) in new[] { ("statusDate", r.StatusDate), ("introduced", r.Introduced) })
            {
                if (value is not null && !IsoDate().IsMatch(value))
                    problems.Add($"{where}: {field} '{value}' is not YYYY-MM-DD");
            }
            foreach (RosterSku sku in r.Skus ?? [])
            {
                if (string.IsNullOrWhiteSpace(sku.Code))
                    problems.Add($"{where}: a SKU has no code");
                foreach ((string field, string? value) in new[] { ("introduced", sku.Introduced), ("withdrawn", sku.Withdrawn) })
                {
                    if (value is not null && !IsoDate().IsMatch(value))
                        problems.Add($"{where}: SKU {sku.Code} {field} '{value}' is not YYYY-MM-DD");
                }
                // The archive's rule (PaintRecord.Skus): a SKU barcode is one the record's two
                // barcode fields hold, or no scan would find it.
                if (!string.IsNullOrWhiteSpace(sku.Ean) && sku.Ean != r.Ean && r.AdditionalEans?.Contains(sku.Ean) != true)
                    problems.Add($"{where}: SKU {sku.Code}'s barcode {sku.Ean} is in neither ean nor additionalEans");
            }
            foreach (RosterShopBarcode shop in r.ShopBarcodes ?? [])
            {
                if (shop.Ean != r.Ean && r.AdditionalEans?.Contains(shop.Ean) != true)
                    problems.Add($"{where}: the shops' barcode {shop.Ean} is in neither ean nor additionalEans");
            }
            IEnumerable<RosterLink> links = (r.Supersedes ?? []).Concat(r.SupersededBy is { } by ? [by] : []);
            foreach (RosterLink link in links)
            {
                if (BrandRegistry.GetBySlug(link.BrandSlug) is null)
                    problems.Add($"{where}: a link names brand '{link.BrandSlug}', which is not registered");
                if (string.IsNullOrWhiteSpace(link.ReleaseKey))
                    problems.Add($"{where}: a link names no releaseKey");
                if (!LinkReasons.Contains(link.Reason))
                    problems.Add($"{where}: link reason '{link.Reason}' is not one of {string.Join(", ", LinkReasons.Order())}");
                if (link.BrandSlug == roster.BrandSlug && link.ReleaseKey == r.ReleaseKey)
                    problems.Add($"{where}: links to itself");
            }
        }
        return problems;
    }
}

/// <summary>The fresh working paint a roster release becomes.</summary>
public static class RosterPaints
{
    /// <summary>
    /// The release as a fresh <see cref="Paint"/>: its own status (with basis and date), codes,
    /// barcodes, SKUs, dates, colour family and pot size. No colour -- the swatch extraction, an
    /// override or the relabel partner fills a hex later -- and no lineage links: those are
    /// resolved across brands by LineageLinker once every brand is final. The container comes
    /// from the VolumeTable's per-set row (a spray is a spray); its volume is ignored, because the
    /// roster's own is authoritative.
    /// </summary>
    public static Paint ToPaint(RosterRelease r, string brandSlug) => new()
    {
        Name = r.Name.Trim(),
        Set = r.Set.Trim(),
        R = 0,
        G = 0,
        B = 0,
        Hex = "",
        Status = r.Status,
        StatusBasis = r.StatusBasis,
        StatusDate = r.StatusDate,
        IsDiscontinued = PaintRecordMapper.CountsAsDiscontinued(r.Status),
        // A paint the manufacturer stopped listing has genuinely unknown availability, like a
        // ledger flag (PaintCatalogApp); a withdrawn one is out of stock.
        Availability = r.Status == "discontinued" ? "out_of_stock" : "unknown",
        Introduced = r.Introduced,
        ReleaseKey = r.ReleaseKey,
        Lineage = Blank(r.Lineage),
        FormerNames = r.FormerNames is { Count: > 0 } former ? [.. former] : null,
        ProductCode = Blank(r.ProductCode),
        Ean = Blank(r.Ean),
        AdditionalEans = r.AdditionalEans is { Count: > 0 } extra ? [.. extra] : null,
        Skus = r.Skus is { Count: > 0 } skus
            ? [.. skus.OrderBy(s => s.Code, StringComparer.Ordinal).Select(s => new PaintSku
            {
                Code = s.Code,
                Ean = Blank(s.Ean),
                Region = Blank(s.Region),
                Introduced = s.Introduced,
                Withdrawn = s.Withdrawn,
            })]
            : null,
        ImageUrl = Blank(r.ImageUrl),
        ColourFamily = Blank(r.ColourFamily),
        ColourGroup = Blank(r.ColourGroup),
        Tone = r.Tone,
        Colourless = r.Colourless == true ? true : null,
        VolumeMl = r.VolumeMl,
        Packaging = VolumeTable.Lookup(brandSlug, r.Set)?.Packaging,
    };

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
