using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// Warcolours' own shop, made with OpenCart. It sells a whole range as one product, and the paints are the choices on its
/// page. The page also has a swatch for each paint, with its colour as a number, and names what is in a box.
/// </summary>
public static partial class Warcolours
{
    /// <param name="Lists">The lists to read, each with all its products on one page.</param>
    /// <param name="Choices">A pattern in the heading of the choices that are products. Others are extras, or the size of the bottle.</param>
    /// <param name="NoChoice">A pattern for a choice that is no product, such as all of them together.</param>
    /// <param name="Code">A pattern for the maker's number in a choice.</param>
    /// <param name="SwatchWords">By a word that a choice or a swatch has and the other lacks or spells out, what it stands for: nothing, or the long word.</param>
    /// <param name="Boxes">By product, what the text of its page says is in the box, for a box of each choice with <c>{choice}</c>, or <c>{number}</c> for the number in it.</param>
    public sealed record Options(
        string Manufacturer, Currency Currency, IReadOnlyList<string> Lists, string Choices, string NoChoice, string Code,
        IReadOnlyDictionary<string, string> SwatchWords, IReadOnlyDictionary<string, IReadOnlyList<string>> Boxes) : IJsonOnDeserialized
    {
        void IJsonOnDeserialized.OnDeserialized()
        {
            foreach (var pattern in (string[])[Choices, NoChoice, Code]) DataPattern.Check(pattern);
        }

        /// <summary>The words of a name in small letters, without order: a choice is "yellow glaze" where its swatch says "Yellow".</summary>
        public IReadOnlySet<string> Words(string name) => Word().Matches(name.ToLowerInvariant()).Select(word => SwatchWords.GetValueOrDefault(word.Value, word.Value))
            .Where(word => word.Length > 0).ToHashSet(StringComparer.Ordinal);
    }

    /// <param name="Surcharge">What it costs more than the page's price.</param>
    public sealed record Choice(string Id, string Name, decimal Surcharge);

    /// <param name="Heading">What stands over the group of swatches it is in.</param>
    /// <param name="Range">The range that is printed beside the name.</param>
    /// <param name="Hex">Null for a run of several colours.</param>
    public sealed record Swatch(string? Heading, string Name, string? Range, string? Hex)
    {
        public string InBox => Range is null ? Name : $"{Name} ({Range})";
    }

    public static async Task<Sweep> Read(SourceRun run, CancellationToken stop)
    {
        var options = run.Scope<Options>();
        var maker = run.Maker(options.Manufacturer);
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var list in options.Lists)
            foreach (Match tile in Tile().Matches(await run.Site.GetText(list, stop)))
                titles.TryAdd(tile.Groups[1].Value, Html.Collapsed(tile.Groups[2].Value, ""));
        var rows = new List<Row>();
        foreach (var (id, title) in titles.Where(product => !run.Source.ExcludeKeys.Contains(product.Key, StringComparer.Ordinal)))
        {
            var path = $"/index.php?route=product/product&product_id={id}";
            rows.AddRange(ToRows(id, title, await run.Site.GetText(path, stop), maker, options, run.Source.BaseUrl + path));
        }
        return new(rows, Full: true);
    }

    public static IReadOnlyList<Row> ToRows(string id, string title, string html, string maker, Options options, string url)
    {
        var (choices, swatches) = (ChoicesOf(html, options), Swatches(html));
        var picture = Picture().Match(html);
        var page = new Row(id, title)
        {
            Url = url,
            Manufacturer = maker,
            Sku = ProductCode().Match(html) is { Success: true } code ? Html.Collapsed(code.Groups[1].Value, "") : null,
            ImageUrl = picture.Success ? Links.EscapePath(SmallCopy().Replace(Html.Decode(picture.Groups[1].Value), "/image/$1$2"), ":/%") : null,
            Availability = Row.Stock(InStock().IsMatch(html) ? true : null),
        };
        // A price struck through is the one before a sale, and so the paint's own.
        var price = Prices.Printed(Price().Match(html).Groups[1].Value);
        if (choices.Count == 0)
            return [page with { Prices = Prices.Of(options.Currency, price), Hints = new() { ["category"] = "paint", ["contentNames"] = (options.Boxes.GetValueOrDefault(id) ?? swatches.Select(paint => paint.InBox)).ToArray() } }];
        return
        [
            .. choices.Select(choice =>
            {
                var number = DataPattern.Find(options.Code).Match(choice.Name);
                var name = Html.Spaced(number.Success ? choice.Name.Remove(number.Index, number.Length) : choice.Name);
                var box = number.Success ? [] : InBoxOf(name, options.Boxes.GetValueOrDefault(id), swatches); // Only a paint has a number.
                return page with
                {
                    Id = $"{id}-{choice.Id}",
                    ImageUrl = null, // It shows all of them.
                    Name = $"{title}: {name}",
                    Url = $"{url}#{choice.Id}",
                    Sku = number.Success ? number.Value : null,
                    Prices = Prices.Of(options.Currency, price + choice.Surcharge),
                    Hints = new()
                    {
                        ["category"] = "paint",
                        ["line"] = title,
                        ["hex"] = box.Length > 0 ? null : swatches.FirstOrDefault(paint => options.Words(paint.Name).SetEquals(options.Words(name)))?.Hex,
                        ["contentNames"] = box,
                    },
                };
            }),
        ];
    }

    /// <summary>What is in the box of one choice: as the text of the page says, or by the swatches under the heading that begins with the same word.</summary>
    private static string[] InBoxOf(string choice, IReadOnlyList<string>? text, IReadOnlyList<Swatch> swatches) => text is not null
        ? [.. text.Select(item => item.Replace("{choice}", choice, StringComparison.Ordinal).Replace("{number}", Number().Match(choice).Value, StringComparison.Ordinal))]
        : [.. swatches.Where(paint => paint.Heading is { } heading && string.Equals(FirstWord(heading), FirstWord(choice), StringComparison.OrdinalIgnoreCase)).Select(paint => paint.InBox)];

    private static string FirstWord(string text) => Word().Match(text).Value;

    public static IReadOnlyList<Choice> ChoicesOf(string html, Options options) =>
    [
        .. Group().Split(html).Skip(1).Where(group => DataPattern.Find(options.Choices, ignoreCase: true).IsMatch(Html.Collapsed(Heading().Match(group).Groups[1].Value, "")))
            .SelectMany(group => Radio().Matches(group)).Select(radio => (Id: radio.Groups[1].Value, Text: Html.Collapsed(radio.Groups[2].Value, "")))
            .Where(radio => !DataPattern.Find(options.NoChoice, ignoreCase: true).IsMatch(radio.Text))
            .Select(radio => new Choice(radio.Id, Surcharge().Replace(radio.Text, ""), Prices.Printed(Surcharge().Match(radio.Text).Groups[1].Value) ?? 0)),
    ];

    public static IReadOnlyList<Swatch> Swatches(string html)
    {
        var found = new List<Swatch>();
        string? heading = null;
        foreach (Match part in HeadingOrSwatch().Matches(html))
        {
            string? Said(string name) => part.Groups[name] is { Success: true } said ? Html.Collapsed(said.Value, "") : null;
            if (Said("heading") is { } text) heading = text;
            else found.Add(new(heading, Said("name")!, Said("range")?.Trim('(', ')'), Colour.Hex(PlainColour().Match(part.Groups["style"].Value).Groups[1].Value)));
        }
        return found;
    }

    [GeneratedRegex(@"<h4><a href=""[^""]*product_id=([0-9]+)[^""]*"">(.*?)</a></h4>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Tile();
    [GeneratedRegex(@"<li>Product Code:(.*?)</li>", RegexOptions.CultureInvariant)] private static partial Regex ProductCode();
    [GeneratedRegex(@"<li>Availability: In Stock</li>", RegexOptions.CultureInvariant)] private static partial Regex InStock();
    [GeneratedRegex(@"<li>\s*(?:<h2>|<span style=""text-decoration: line-through;"">)([0-9]+(?:\.[0-9]+)?)€", RegexOptions.CultureInvariant)] private static partial Regex Price();
    [GeneratedRegex(@"<a class=""thumbnail"" href=""([^""]+)""", RegexOptions.CultureInvariant)] private static partial Regex Picture();
    // The picture as it was uploaded is /image/paint.jpg, the one that the page opens /image/cache/paint-1200x800.jpg.
    [GeneratedRegex(@"/image/cache/(.+)-[0-9]+x[0-9]+(\.\w+)\z", RegexOptions.CultureInvariant)] private static partial Regex SmallCopy();
    [GeneratedRegex(@"<div class=""form-group[^""]*"">", RegexOptions.CultureInvariant)] private static partial Regex Group();
    [GeneratedRegex(@"<label class=""control-label""[^>]*>(.*?)</label>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Heading();
    [GeneratedRegex(@"<input type=""radio"" name=""option\[[0-9]+\]"" value=""([0-9]+)"" />(.*?)</label>", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex Radio();
    [GeneratedRegex(@"\s*\(\+([0-9]+(?:\.[0-9]+)?)€\)\z", RegexOptions.CultureInvariant)] private static partial Regex Surcharge();
    [GeneratedRegex(@"
        class=""wc-setlabel"">(?<heading>.*?)</div>
        |style=""background:(?<style>[^""]*)""></(?:span|div)>(?:</td>\s*<td>)?\s*
         (?:<span\ class=""wc-(?:swatch|p|gem)name"">(?:<span\ class=""wc-swatchcode"">[^<]*</span><br>)?(?<name>[^<]+)</span>|<strong>(?<name>[^<]+)</strong>)
         (?:(?:<br>|\s)*<span\ class=""wc-(?:swatchrange|range|tag)"">(?<range>[^<]*)</span>)?
        |<span\ class=""wc-pearlname"">(?<name>[^<]+)</span>", RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace)] private static partial Regex HeadingOrSwatch();
    [GeneratedRegex(@"\A(#[0-9A-Fa-f]{3,6})(?:;|\z)", RegexOptions.CultureInvariant)] private static partial Regex PlainColour();
    [GeneratedRegex(@"[\p{L}\p{N}]+", RegexOptions.CultureInvariant)] private static partial Regex Word();
    [GeneratedRegex("[0-9]+", RegexOptions.CultureInvariant)] private static partial Regex Number();
}
