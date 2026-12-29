using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>
/// Which product took the place of which, by Games Workshop's registers of changed codes. A row names the codes that its own
/// code replaced; whether that can be declared in <c>matches.yaml</c> is told by the bucket.
/// </summary>
public static class Proposals
{
    private const string Ready = "ready", Merged = "merged-with-survivor", Conflicting = "conflicting", Stale = "stale-register-row",
        Contradicts = "contradicts-declared", OtherEdition = "other-edition", RetiredElsewhere = "retired-already-declared", Unobserved = "unobserved-retired-code",
        Regional = "regional-variant", SameCode = "same-code", Declared = "already-declared", NoSurvivor = "surviving-entity-unresolved";

    // In the order of the file.
    private static readonly string[] Buckets = [Ready, Merged, Conflicting, Stale, Contradicts, OtherEdition, RetiredElsewhere, Unobserved, Regional, SameCode, Declared, NoSurvivor];

    /// <summary>An entry of the hint <c>supersedes</c>.</summary>
    private sealed record OldCode(string ProductCode, string? Ean = null, string? Ssc = null, string? ChangedOn = null);

    /// <summary>That <paramref name="Code"/> became <paramref name="NewCode"/>, as the row <paramref name="By"/> says.</summary>
    /// <param name="Survivor">The product that the row is about.</param>
    private sealed record Claim(string Maker, string Code, string? NewCode, OldCode Old, Listing By, Product? Survivor)
    {
        /// <summary>The short code, which stays the same when a product gets a new one.</summary>
        public string? NewSsc => By.Stated.Hints["sscCode"].Text;
    }

    /// <param name="listings">All of them, also those that no product has: what they say of codes counts.</param>
    /// <param name="supersessions">By the id of a product, the one that took its place, as people declared it.</param>
    public static ProposalsFile Of(IReadOnlyList<Product> products, IReadOnlyList<Listing> listings, IReadOnlyDictionary<string, string> supersessions, MakerCodes codes)
    {
        // What a shop shows counts as well, but only between two products.
        var declared = products.Where(product => product.SupersededBy is not null).ToDictionary(product => product.Id, product => product.SupersededBy!, StringComparer.Ordinal);
        foreach (var (retired, survivor) in supersessions) declared[retired] = survivor;

        var productOf = products.SelectMany(product => product.Evidence, (product, key) => (Key: key, Product: product)).ToDictionary(row => row.Key, row => row.Product, StringComparer.Ordinal);
        var claims = listings.Where(row => row.Maker is not null).SelectMany(ClaimsOf).DistinctBy(claim => (claim.Maker, claim.Code, claim.Survivor?.Id)).ToList();
        var rivals = claims.Where(claim => claim.Survivor is not null).ToLookup(claim => (claim.Maker, claim.Code));

        // By code, the products that publish it, and those that have a row with it, which may be old or a shop's mistake.
        var makers = claims.Select(claim => claim.Maker).ToHashSet(StringComparer.Ordinal);
        var withCode = products.ToLookup(product => (product.Manufacturer, product.ProductCode), product => product.Id);
        var byId = products.ToDictionary(product => product.Id, StringComparer.Ordinal);
        var withRow = listings.Where(row => row.Maker is not null && makers.Contains(row.Maker) && productOf.ContainsKey(row.Stated.Key))
            .ToLookup(row => (row.Maker!, codes.Normalize(row.Maker!, row.Stated.Sku)), row => productOf[row.Stated.Key].Id);

        var proposals = new List<Proposal>();
        foreach (var claim in claims)
        {
            var code = (claim.Maker, (string?)claim.Code);
            var retired = withCode[code].FirstOrDefault() ?? withRow[code].Where(id => id != claim.Survivor?.Id).Order(StringComparer.Ordinal).FirstOrDefault();
            var bucket = Bucket(claim, retired, SuccessorOf(claim, [.. rivals[(claim.Maker, claim.Code)]]), declared, withRow[code]);
            if (bucket == Ready && !IsOneEdition(byId[retired!], claim.Survivor!)) bucket = OtherEdition;
            proposals.Add(new()
            {
                Bucket = bucket,
                Manufacturer = claim.Maker,
                RetiredCode = claim.Code,
                RetiredEan = claim.Old.Ean,
                RetiredSsc = claim.Old.Ssc,
                SurvivingSsc = claim.NewSsc,
                RetiredEntity = bucket is Merged or Unobserved ? null : retired,
                SurvivingEntity = claim.Survivor?.Id,
                SurvivingCode = claim.NewCode,
                SurvivingName = claim.Survivor?.Name,
                SurvivingEan = claim.Survivor?.Ean,
                ChangedOn = claim.Old.ChangedOn,
                AssertedBy = claim.By.Stated.Key,
            });
        }
        return File(WithoutCircles(proposals, declared));

        IEnumerable<Claim> ClaimsOf(Listing row) => (row.Stated.Hints["supersedes"].As<List<OldCode>>() ?? []).Select(old => new Claim(
            row.Maker!, codes.Normalize(row.Maker!, old.ProductCode) ?? old.ProductCode, codes.Normalize(row.Maker!, row.Stated.Sku), old, row, productOf.GetValueOrDefault(row.Stated.Key)));
    }

    /// <summary>What a code became, where several products claim it. <see cref="Unclear"/> is the bucket when there is no answer.</summary>
    private readonly record struct Heir(string? Code, string? Unclear = null);

    /// <summary>
    /// The register names a new code for every region. The one that kept the short code is the successor, or else the one with
    /// the old code's own first two digits, if the codes differ in these alone.
    /// </summary>
    private static Heir SuccessorOf(Claim claim, IReadOnlyList<Claim> rivals)
    {
        if (rivals.Count < 2) return default;
        var ssc = claim.Old.Ssc;
        var ofShortCode = rivals.Where(rival => ssc is not null && rival.NewSsc == ssc).Select(rival => rival.NewCode).Distinct(StringComparer.Ordinal).ToList();
        if (ofShortCode is [{ } kept]) return new(kept);

        var codes = rivals.Select(rival => rival.NewCode).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var differInRegionAlone = codes.Count > 1 && codes.DistinctBy(code => code[2..], StringComparer.Ordinal).Count() == 1;
        var ofRegion = codes.Where(code => claim.Code.StartsWith(code[..2], StringComparison.Ordinal)).ToList();
        if (differInRegionAlone && ofRegion is [var same]) return new(same);

        // The register's short code is an old one when it is known what the products have now, and none has it.
        var known = rivals.Select(rival => rival.NewSsc).OfType<string>().ToList();
        var isStale = ssc is not null && known.Count > 0 && !known.Contains(ssc, StringComparer.Ordinal);
        return new(null, isStale ? Stale : Conflicting);
    }

    /// <summary>What can be done with the claim. The first reason that holds counts.</summary>
    /// <param name="retired">The product with the old code.</param>
    /// <param name="withRow">The products that have a row with the old code.</param>
    private static string Bucket(Claim claim, string? retired, Heir successor, IReadOnlyDictionary<string, string> declared, IEnumerable<string> withRow)
    {
        if (claim.Survivor?.Id is not { } survivor) return NoSurvivor;
        var link = retired is null ? null : declared.GetValueOrDefault(retired);
        if (link == survivor) return Declared;
        if (claim.Code == claim.NewCode) return SameCode;
        if (successor.Unclear is { } reason) return reason;
        if (successor.Code is { } heir && heir != claim.NewCode) return Regional;
        if (link is not null) return RetiredElsewhere;
        if (retired is null || retired == survivor) return withRow.Contains(survivor, StringComparer.Ordinal) ? Merged : Unobserved;
        return declared.GetValueOrDefault(survivor) == retired ? Contradicts : Ready;
    }

    /// <summary>
    /// The register goes by the short code, which every language of a book shares and the White Dwarf of each August has again:
    /// a product takes the place of one in its own language, and with the same numbers in its name.
    /// </summary>
    private static bool IsOneEdition(Product retired, Product survivor)
        => retired.Language == survivor.Language && NumbersIn(retired).SetEquals(NumbersIn(survivor));

    private static HashSet<string> NumbersIn(Product product) => Slug.Product(product.Name).Split('-').Where(word => word.All(char.IsAsciiDigit)).ToHashSet(StringComparer.Ordinal);

    /// <summary>A link that would close a circle is refused when it is declared, so it is not ready.</summary>
    private static List<Proposal> WithoutCircles(List<Proposal> proposals, IReadOnlyDictionary<string, string> declared)
    {
        var next = new Dictionary<string, string>(declared, StringComparer.Ordinal);
        foreach (var proposal in proposals.Where(proposal => proposal.Bucket == Ready)) next.TryAdd(proposal.RetiredEntity!, proposal.SurvivingEntity!);
        return [.. proposals.Select(proposal => proposal.Bucket == Ready && ComesBack(proposal.RetiredEntity!, next) ? proposal with { Bucket = Conflicting } : proposal)];
    }

    private static bool ComesBack(string start, Dictionary<string, string> next)
    {
        var passed = new HashSet<string>(StringComparer.Ordinal);
        for (var at = next[start]; passed.Add(at); at = next[at])
        {
            if (at == start) return true;
            if (!next.ContainsKey(at)) return false;
        }
        return false;
    }

    private static ProposalsFile File(List<Proposal> proposals)
    {
        var sorted = proposals.OrderBy(proposal => Array.IndexOf(Buckets, proposal.Bucket)).ThenBy(proposal => proposal.Manufacturer, StringComparer.Ordinal)
            .ThenBy(proposal => proposal.RetiredCode, StringComparer.Ordinal).ThenBy(proposal => proposal.SurvivingEntity ?? "", StringComparer.Ordinal).ToList();
        return new()
        {
            Summary = Buckets.ToDictionary(bucket => bucket, bucket => sorted.Count(proposal => proposal.Bucket == bucket), StringComparer.Ordinal),
            ReadyToPromote = sorted.Where(proposal => proposal.Bucket == Ready).GroupBy(proposal => proposal.RetiredEntity!, StringComparer.Ordinal).OrderBy(retired => retired.Key, StringComparer.Ordinal)
                .ToDictionary(retired => retired.Key, retired => retired.Last().SurvivingEntity!, StringComparer.Ordinal),
            Proposals = sorted,
        };
    }
}
