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
        foreach (List<(int Archive, int Record)> group in groups.Values)
        {
            if (group.Count != 2 || all[group[0].Archive].BrandSlug == all[group[1].Archive].BrandSlug)
                continue;
            for (int side = 0; side < 2; side++)
            {
                (int a, int i) = group[side];
                if (a >= written.Count)
                    continue;
                PaintRecord target = records[a][i];
                (int pa, int pi) = group[1 - side];
                PaintRecord partner = pa < written.Count ? records[pa][pi] : all[pa].Paints[pi];
                PaintRecord shared = Fill(target, partner);
                if (!ReferenceEquals(shared, target))
                {
                    records[a][i] = shared;
                    filled++;
                }
            }
        }

        return ([.. written.Select((archive, a) => archive with { Paints = records[a] })], filled);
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
