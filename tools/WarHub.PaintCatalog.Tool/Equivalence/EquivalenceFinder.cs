using WarHub.PaintCatalog.Tool.ColorScience;
using WarHub.PaintCatalog.Tool.Enrichment;
using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Equivalence;

/// <summary>
/// Finds cross-brand paint equivalences using CIEDE2000 Delta E color difference, between paints of
/// one kind: a metallic is only ever matched with a metallic, a paint that lets what is under it
/// show (<see cref="PaintTypeClassifier.SeeThrough"/>, and a clear tint of any range) with another,
/// and an opaque paint with an opaque paint. The colour of a flat swatch says nothing about how
/// the other kinds look on a model: until 2026-12-23 a gold was offered as the closest match of a
/// yellow-brown, and a wash as that of a base coat, in 14,405 matches of 42,239.
/// </summary>
public class EquivalenceFinder
{
    private readonly double _closeThreshold;
    private readonly double _substituteThreshold;
    private readonly int _maxMatchesPerPaint;

    public EquivalenceFinder(
        double closeThreshold = 5.0,
        double substituteThreshold = 10.0,
        int maxMatchesPerPaint = 5)
    {
        _closeThreshold = closeThreshold;
        _substituteThreshold = substituteThreshold;
        _maxMatchesPerPaint = maxMatchesPerPaint;
    }

    /// <summary>
    /// Finds equivalences across all brands. For each colour-bearing paint (including
    /// discontinued ones — see below), finds the best cross-brand matches within the threshold.
    /// </summary>
    public EquivalencesFile FindEquivalences(
        IReadOnlyList<BrandCatalog> catalogs)
    {
        // Build flat list of (paint, brand info) pairs, excluding only paints with no known colour
        // (harvested additions carry Hex = "" until an override or swatch-extraction pass fills it
        // — their R/G/B of 0 would otherwise make them match every genuinely black paint).
        //
        // DISCONTINUED PAINTS ARE INCLUDED, deliberately. They used to be filtered out here with no
        // stated reason, which had it exactly backwards for an archival catalog: somebody holding a
        // pot GW stopped making is the single most likely person to need "what can I replace this
        // with", and they were the only people guaranteed to get no answer. Retiring 33 Citadel
        // paints made the cost visible — 7 sources lost their entry and 35 matches vanished purely
        // because the paints became correct about their own status.
        //
        // Kept in BOTH roles rather than source-only, so the relation stays symmetric: if a retired
        // paint matches a current one, the current one matches it back. Every published record
        // carries `status`, so a consumer that only wants buyable substitutes can filter, whereas
        // information dropped here could not be recovered downstream. Measured cost of including
        // them: 133 of 8,270 colour-bearing paints, i.e. 1.03x on an O(n^2) pass.
        var allPaints = catalogs
            .SelectMany(c => c.Paints
                // `Colourless` is checked as well as the hex, and not instead of it. Clearing the
                // hex is what actually removes a medium from this graph today, but that clearing
                // happens in OverrideApplier and could be undone by a later `hex:` on the same
                // record; the flag is the ASSERTION, so it belongs in the guard that acts on it.
                // What this excludes: a clear brush-on sealer published as a deltaE 0 `close`
                // match for five white paints, 310 such rows in all, and 25 utility names
                // appearing 216 times as the target of somebody else's colour match.
                .Where(p => !string.IsNullOrEmpty(p.Hex) && p.Colourless != true)
                .Select(p => (Paint: p, Brand: c.Brand, BrandSlug: c.BrandSlug)))
            .ToList();

        // Pre-compute Lab values for all paints
        var labValues = allPaints
            .Select(p => CieLab.FromRgb(p.Paint.R, p.Paint.G, p.Paint.B))
            .ToArray();
        Kind[] kinds = [.. allPaints.Select(p => KindOf(p.BrandSlug, p.Paint))];

        var entries = new List<PaintEquivalenceEntry>();

        for (int i = 0; i < allPaints.Count; i++)
        {
            var (sourcePaint, sourceBrand, sourceBrandSlug) = allPaints[i];
            var sourceLab = labValues[i];

            var matches = new List<(int Index, double DeltaE)>();

            for (int j = 0; j < allPaints.Count; j++)
            {
                if (i == j) continue;

                // Only cross-brand matches, and only paints of the same kind
                if (allPaints[j].BrandSlug == sourceBrandSlug || kinds[j] != kinds[i]) continue;

                // Two releases of ONE colour (a Citadel pot and its Warhammer Colour relabel share
                // a lineage) are not substitutes for each other: they are the same paint, and the
                // shared lineage already says so. Listing them would fill every relabelled
                // record's top match with its own predecessor at deltaE 0.
                if (sourcePaint.Lineage is { Length: > 0 } lineage
                    && string.Equals(lineage, allPaints[j].Paint.Lineage, StringComparison.Ordinal))
                {
                    continue;
                }

                double deltaE = DeltaE.Ciede2000(sourceLab, labValues[j]);
                if (deltaE <= _substituteThreshold)
                {
                    matches.Add((j, deltaE));
                }
            }

            if (matches.Count == 0) continue;

            // Take best match per brand, sorted by Delta E
            var bestPerBrand = matches
                .GroupBy(m => allPaints[m.Index].BrandSlug)
                .Select(g => g.OrderBy(m => m.DeltaE).First())
                .OrderBy(m => m.DeltaE)
                .Take(_maxMatchesPerPaint)
                .ToList();

            if (bestPerBrand.Count == 0) continue;

            var paintMatches = bestPerBrand.Select(m =>
            {
                var (targetPaint, targetBrand, targetBrandSlug) = allPaints[m.Index];
                string tier = m.DeltaE <= _closeThreshold ? "close" : "substitute";

                return new PaintMatch
                {
                    Paint = new PaintRef
                    {
                        Brand = targetBrand,
                        BrandSlug = targetBrandSlug,
                        Name = targetPaint.Name,
                        ProductCode = targetPaint.ProductCode,
                        Set = targetPaint.Set,
                        Hex = targetPaint.Hex
                    },
                    DeltaE = Math.Round(m.DeltaE, 2),
                    Tier = tier
                };
            }).ToList();

            entries.Add(new PaintEquivalenceEntry
            {
                Source = new PaintRef
                {
                    Brand = sourceBrand,
                    BrandSlug = sourceBrandSlug,
                    Name = sourcePaint.Name,
                    ProductCode = sourcePaint.ProductCode,
                    Set = sourcePaint.Set,
                    Hex = sourcePaint.Hex
                },
                Matches = paintMatches
            });
        }

        return new EquivalencesFile
        {
            Thresholds = new EquivalenceThresholds
            {
                Close = _closeThreshold,
                Substitute = _substituteThreshold
            },
            TotalEntries = entries.Count,
            Equivalences = entries
        };
    }

    private enum Kind { Opaque, SeeThrough, Metallic }

    private static Kind KindOf(string brandSlug, Paint paint) =>
        paint.Finish == "Metallic" ? Kind.Metallic
        : PaintTypeClassifier.SeeThrough.Contains(paint.Type ?? "") || PaintTypeClassifier.IsClearTint(brandSlug, paint.Name) ? Kind.SeeThrough
        : Kind.Opaque;
}
