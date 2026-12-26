using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>Which of the barcodes that a product's rows state is the primary one, and how sure that is. The others are published too.</summary>
/// <param name="Doubt">The remark that several barcodes compete, and a person has to decide.</param>
internal sealed record BarcodeChoice(string? Primary, EanConfidence? Confidence, IReadOnlyList<string> Others, Remark? Doubt = null)
{
    /// <param name="code">The product's code.</param>
    /// <param name="preferred">The primary one, where a person decided it.</param>
    public static BarcodeChoice Of(Entity entity, string? code, string? preferred)
    {
        var candidates = entity.Members.Where(row => row.Barcode is not null).GroupBy(row => row.Barcode!, StringComparer.Ordinal).Select(rows => new Candidate(rows.Key, [.. rows], code))
            .OrderBy(candidate => candidate.IsLiveByMaker ? 0 : candidate.IsLive ? 1 : 2).ThenBy(candidate => candidate.Best).ThenByDescending(candidate => candidate.Sources.Count)
            .ThenBy(candidate => candidate.Ean, StringComparer.Ordinal).ToList();
        if (candidates.Count == 0) return new(null, null, []);

        var decided = candidates.Find(candidate => candidate.Ean == Barcode.Canonical(preferred));
        var primary = decided ?? candidates[0];
        var others = candidates.Where(candidate => candidate != primary).OrderBy(candidate => candidate.Ean, StringComparer.Ordinal).ToList();
        // A maker who sells it under one barcode has settled it, unless another barcode came only with another product's code.
        var isSettled = others.Count == 0 || (decided is null && candidates.Count(candidate => candidate.IsLiveByMaker) == 1 && !others.Exists(candidate => candidate.IsOfAnotherCode));
        var doubt = isSettled || decided is not null ? null : new Remark
        {
            Type = "ean-mismatch", Entity = entity.Id, Chosen = primary.Ean,
            Assertions = [.. candidates.OrderBy(candidate => candidate.Ean, StringComparer.Ordinal).Select(candidate => new StatedBarcode(candidate.Ean, candidate.Sources))],
        };
        return new(primary.Ean, isSettled ? primary.Grade : EanConfidence.Conflicted, [.. others.Select(candidate => candidate.Ean)], doubt);
    }

    /// <summary>A barcode and the rows that state it.</summary>
    private sealed class Candidate(string ean, IReadOnlyList<Listing> rows, string? code)
    {
        public string Ean { get; } = ean;
        public IReadOnlyList<string> Sources { get; } = Join.Sorted(rows.Select(row => row.Source.Id));
        /// <summary>The most believed who states it.</summary>
        public SourceKind Best { get; } = rows.Min(row => row.Speaker);
        public bool IsLive => rows.Any(IsForSale);
        public bool IsLiveByMaker => rows.Any(row => IsForSale(row) && row.Speaker == SourceKind.Manufacturer && (code is null || row.FiledCode == code));
        public bool IsOfAnotherCode => code is not null && rows.All(row => row.FiledCode != code);

        /// <summary>The maker's word is enough, and so are two sources, of which one has more than numbers.</summary>
        public EanConfidence Grade =>
            Best <= SourceKind.Manufacturer || (Sources.Count > 1 && Best < SourceKind.BarcodeDb) ? EanConfidence.Confirmed : EanConfidence.Provisional;

        private static bool IsForSale(Listing row) =>
            row is { Speaker: SourceKind.Manufacturer or SourceKind.Retailer, Stated: { Archived: false, MissStreak: < Statements.MissesUntilGone } };
    }
}
