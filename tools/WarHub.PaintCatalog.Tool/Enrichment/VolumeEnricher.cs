using WarHub.PaintCatalog.Tool.Configuration;
using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Enrichment;

/// <summary>
/// Gives a paint the net contents its range has (<see cref="VolumeTable"/>), where the paint does not
/// state its own. A range's size is a floor, not the truth: a range may hold a 100 ml varnish beside
/// its 18 ml colours, so a size stated for the paint itself always wins, here (an addition of the
/// harvest or of overrides.yaml) and after (<see cref="HarvestApplier.ApplyEnrichment"/>,
/// <see cref="OverrideApplier"/>). A brand built from a roster never comes here: the roster states the
/// maker's own pot size.
/// </summary>
public static class VolumeEnricher
{
    public static Paint Enrich(Paint paint, string brandSlug)
    {
        var lookup = VolumeTable.Lookup(brandSlug, paint.Set);
        if (lookup is null)
            return paint;

        NetContents.Claim merged = NetContents.Merge(
            new NetContents.Claim(paint.VolumeMl, paint.WeightG, paint.Packaging),
            new NetContents.Claim(lookup.Value.VolumeMl, lookup.Value.WeightG, lookup.Value.Packaging));

        return paint with
        {
            VolumeMl = merged.VolumeMl,
            WeightG = merged.WeightG,
            Packaging = merged.Container,
        };
    }
}
