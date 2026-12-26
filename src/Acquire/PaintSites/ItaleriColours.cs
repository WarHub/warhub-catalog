using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>The colour list on Italeri's own site: one page, a row a paint, with all that the maker says of it.</summary>
public static partial class ItaleriColours
{
    /// <param name="Page">The path of the page with the list.</param>
    public sealed record Options(string Manufacturer, string Page);

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var maker = run.Maker(options.Manufacturer);
        var html = await run.Site.GetText(options.Page, stop);
        return new([.. Paint().Matches(html).Select(paint => ToRow(paint.Groups[1].Value, paint.Groups[2].Value, maker, run.Source.BaseUrl + options.Page))], Full: true);
    }

    /// <summary>A row without one of its cells, a size or a price is a fault: then the page has changed, and none of it can be trusted.</summary>
    public static Row ToRow(string id, string html, string maker, string page)
    {
        var cells = Cell().Matches(html).ToLookup(cell => cell.Groups[1].Value, cell => Html.Collapsed(cell.Groups[2].Value, ""), StringComparer.Ordinal);
        string? Said(string kind) => cells[kind].First() is { Length: > 0 } text ? text : null;
        var dot = Dot().Match(html); // of its colour
        return new(id, cells["nome"].First())
        {
            Url = $"{page}#color{id}",
            Manufacturer = maker,
            Sku = Said("art"),
            Prices = new(Eur: decimal.Parse(cells["cc"].Last().Trim('€', ' '), CultureInfo.InvariantCulture)),
            Hints = new()
            {
                ["sheen"] = Said("proprieta"),
                ["hex"] = Colour.Hex(dot.Groups[1].Value),
                ["ml"] = int.Parse(cells["cc"].First(), CultureInfo.InvariantCulture),
                ["federalStandard"] = Said("federal"),
                ["reference"] = Said("referenza"),
            },
        };
    }

    [GeneratedRegex(@"<tr id=""color([0-9]+)""(.*?)</tr>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Paint();
    [GeneratedRegex(@"<td class=""([a-z]+)[^>]*>(.*?)</td>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Cell();
    [GeneratedRegex("background-color: *(#[0-9A-Fa-f]+)", RegexOptions.CultureInvariant)] private static partial Regex Dot();
}
