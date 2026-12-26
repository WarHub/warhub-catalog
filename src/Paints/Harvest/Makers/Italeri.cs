using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>The sheen stands beside the title, and only it tells apart some paints of one name. The boxes print it better than the shop.</summary>
internal static class Italeri
{
    public static void Read(BrandReading brand)
    {
        var rows = brand.Rows("mfr-italeri-paints");
        var shared = rows.Select(NameOf).GroupBy(name => name, StringComparer.Ordinal).Where(same => same.Skip(1).Any()).Select(same => same.Key).ToHashSet(StringComparer.Ordinal);
        var printed = brand.List?.Finishes.SelectMany(finish => finish.Value.Select(code => (Code: code, Finish: finish.Key))).ToDictionary(paint => paint.Code, paint => paint.Finish, StringComparer.Ordinal);
        brand.Read(rows, (row, page) =>
        {
            var name = NameOf(row);
            var paint = brand.Placed(row, page) with { VolumeMl = (int?)row.Hints["ml"].Number };
            var sheen = row.Hints["sheen"].Text switch { "F" => "Flat ", "SG" => "Semi Gloss ", "G" => "Gloss ", "MF" => "Metal Flat ", "MG" => "Metal Gloss ", _ => "" };
            if (printed?.GetValueOrDefault(page.ProductCode ?? "") is { } finish) paint = paint with { Finish = finish, Metallic = null };
            return paint with { Name = shared.Contains(name) ? sheen + name : name };
        });
    }

    private static string NameOf(Observation row) => row.Name.StartsWith("Flat ", StringComparison.Ordinal) ? row.Name["Flat ".Length..] : row.Name;
}
