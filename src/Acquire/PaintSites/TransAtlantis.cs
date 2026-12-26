using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>Trans Atlantis Games' own site: one page, with a table of all its Two Thin Coats paints. It has no shop.</summary>
public static partial class TransAtlantis
{
    /// <param name="Page">The path of the page with the table.</param>
    public sealed record Options(string Manufacturer, string Page);

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var maker = run.Maker(options.Manufacturer);
        var html = await run.Site.GetText(options.Page, stop);
        return new([.. Paint().Matches(html).Select(paint => ToRow([.. paint.Groups.Values.Skip(1).Select(cell => cell.Value)], maker, run.Source.BaseUrl!, options.Page))], Full: true);
    }

    /// <param name="cells">Picture, number, name, range and barcode.</param>
    private static Row ToRow(string[] cells, string maker, string baseUrl, string page)
    {
        var texts = cells.Select(cell => Html.Collapsed(cell, " ")).ToArray();
        return new(texts[1], texts[2])
        {
            Url = baseUrl + page,
            Manufacturer = maker,
            Sku = texts[1],
            Ean = texts[4].Length > 0 ? texts[4] : null,
            ImageUrl = Links.Picture(cells[0], baseUrl),
            Hints = PaintHints.InLines([texts[3]]),
        };
    }

    // The cells of the heading are <th>.
    [GeneratedRegex("""<td class="column-1">(.*?)</td>\s*<td class="column-2">(.*?)</td>\s*<td class="column-3">(.*?)</td>\s*<td class="column-4">(.*?)</td>\s*<td class="column-5">(.*?)</td>""", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Paint();
}
