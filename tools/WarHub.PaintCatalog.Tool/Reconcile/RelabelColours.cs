using WarHub.CatalogStore;
using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Reconcile;

/// <summary>
/// A RELABELLED POT IS THE SAME PAINT: GW sold Baal Red as Citadel Colour and sells it as
/// Warhammer Colour, the same 18 ml Contrast pot under a new label. So the two records of a relabel
/// pair -- the same non-null lineage, set and pot size, different brands, and each the other's
/// only such partner -- share their colour: an empty hex (with its R/G/B and its basis), gradient
/// or colour family on either record is filled from the other. Nothing is overwritten, and a
/// colourless record neither gives nor takes. Only records of the archives this run writes
/// change; an archive it only reads may give.
///
/// A RESIZED POT KEEPS ITS CHART COLOUR: GW sold Nuln Oil in 24 ml and from June 2022 in 18 ml. The
/// colour the archive has for it comes from a chart that names a paint and not a pot size, and that
/// was made while the 24 ml pot was the one on sale, so a record without a hex takes the hex of the
/// same brand's other pot size of the same lineage, set and name. Only a chart's hex (one without a
/// <see cref="PaintDetails.HexBasis"/>) crosses: a colour measured on GW's current tile, and the
/// tile's gradient, show today's formula, and GW reformulated the Shades with the new pot.
/// </summary>
public static class RelabelColours
{
    public static (List<BrandArchive> Archives, int Filled) Share(
        IReadOnlyList<BrandArchive> written, IReadOnlyList<BrandArchive> readOnly)
    {
        // Pair key -> every (archive, record) carrying it; `written` archives come first.
        BrandArchive[] all = [.. written, .. readOnly];
        var groups = new Dictionary<string, List<(int Archive, int Record)>>(StringComparer.Ordinal);
        for (int a = 0; a < all.Length; a++)
        {
            for (int i = 0; i < all[a].Paints.Count; i++)
            {
                PaintRecord r = all[a].Paints[i];
                if (string.IsNullOrWhiteSpace(r.Lineage) || r.Colourless == true)
                    continue;
                string key = string.Join('|', r.Lineage.Trim(), NameNormalizer.Normalize(r.Details.Set), r.Details.VolumeMl?.ToString() ?? "");
                if (!groups.TryGetValue(key, out var list))
                    groups[key] = list = [];
                list.Add((a, i));
            }
        }

        var records = written.Select(a => a.Paints.ToList()).ToList();
        int filled = 0;
        // What one rule fills the other may pass on (an old size's colour, through the new size, to
        // its relabel), so they repeat until neither has anything to give: a second run of the tool
        // must find nothing left to fill.
        for (int step = 1; step > 0; filled += step)
            step = ShareAcrossLabels(groups.Values, all, records) + ShareAcrossSizes(records);

        return ([.. written.Select((archive, a) => archive with { Paints = records[a] })], filled);
    }

    /// <summary>The empty colour fields of a relabel pair, each side filled from the other.</summary>
    private static int ShareAcrossLabels(
        IEnumerable<List<(int Archive, int Record)>> groups, BrandArchive[] all, List<List<PaintRecord>> records)
    {
        int filled = 0;
        foreach (List<(int Archive, int Record)> group in groups)
        {
            if (group.Count != 2 || all[group[0].Archive].BrandSlug == all[group[1].Archive].BrandSlug)
                continue;
            for (int side = 0; side < 2; side++)
            {
                (int a, int i) = group[side];
                if (a >= records.Count)
                    continue;
                PaintRecord target = records[a][i];
                (int pa, int pi) = group[1 - side];
                PaintRecord partner = pa < records.Count ? records[pa][pi] : all[pa].Paints[pi];
                PaintRecord shared = Fill(target, partner);
                if (!ReferenceEquals(shared, target))
                {
                    records[a][i] = shared;
                    filled++;
                }
            }
        }

        return filled;
    }

    /// <summary>The empty hexes of a colour's other pot sizes, filled from the one chart colour the brand has for it.</summary>
    private static int ShareAcrossSizes(List<List<PaintRecord>> records)
    {
        int filled = 0;
        foreach (List<PaintRecord> paints in records)
        {
            var sizes = paints
                .Select((record, index) => (Record: record, Index: index))
                .Where(x => !string.IsNullOrWhiteSpace(x.Record.Lineage) && x.Record.Colourless != true)
                .GroupBy(x => (x.Record.Lineage, NameNormalizer.Normalize(x.Record.Details.Set), NameNormalizer.Normalize(x.Record.Name)));
            foreach (var colour in sizes)
            {
                List<PaintDetails> charted = [.. colour.Select(x => x.Record.Details)
                    .Where(d => !string.IsNullOrWhiteSpace(d.Hex) && string.IsNullOrWhiteSpace(d.HexBasis))
                    .DistinctBy(d => d.Hex, StringComparer.OrdinalIgnoreCase)];
                if (charted.Count != 1)
                    continue; // no chart colour to give, or two that disagree
                foreach ((PaintRecord record, int index) in colour)
                {
                    if (!string.IsNullOrWhiteSpace(record.Details.Hex))
                        continue;
                    PaintDetails chart = charted[0];
                    paints[index] = record with { Details = record.Details with { Hex = chart.Hex, R = chart.R, G = chart.G, B = chart.B } };
                    filled++;
                }
            }
        }
        return filled;
    }

    /// <summary><paramref name="target"/> with every empty colour field filled from <paramref name="partner"/>; the same instance when nothing was empty.</summary>
    private static PaintRecord Fill(PaintRecord target, PaintRecord partner)
    {
        PaintDetails d = target.Details;
        PaintDetails p = partner.Details;
        bool hex = string.IsNullOrWhiteSpace(d.Hex) && !string.IsNullOrWhiteSpace(p.Hex);
        bool gradient = d.Gradient is null && p.Gradient is not null;
        bool family = string.IsNullOrWhiteSpace(d.ColourFamily) && !string.IsNullOrWhiteSpace(p.ColourFamily);
        if (!hex && !gradient && !family)
            return target;
        return target with
        {
            Details = d with
            {
                Hex = hex ? p.Hex : d.Hex,
                R = hex ? p.R : d.R,
                G = hex ? p.G : d.G,
                B = hex ? p.B : d.B,
                HexBasis = hex ? p.HexBasis : d.HexBasis,
                Gradient = gradient ? p.Gradient : d.Gradient,
                ColourFamily = family ? p.ColourFamily : d.ColourFamily,
            },
        };
    }
}
