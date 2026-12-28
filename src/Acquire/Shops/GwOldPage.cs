using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// A product's page in Games Workshop's webstore of 2014 to 2019, which was built in three ways in those years. It is full of
/// other products' codes and prices, so only what the page ties to its own product counts.
/// </summary>
public static partial class GwOldPage
{
    private const string SoldElsewhere = "external digital product", SeveralProducts = "multi product bundle", AllLanguages = " (All Languages)";
    private static readonly string[] BeforeShopName = [" | ", " – ", " — ", " - "];

    /// <summary>Null when the page shows no product, or offers several under one name.</summary>
    public static ArchivedProduct? Read(string html, Source source)
    {
        var page = OwnId().Match(html);
        var product = DataOf(html) switch
        {
            { } data => Get(data, "record") is { ValueKind: JsonValueKind.Object } record ? FromRecord(Get(record, "attributes")) : FromDetail(data),
            null when page.Success => FromMarkup(html, page.Groups["own"].Value),
            _ => null,
        };
        if (product is null || Html.Spaced(Html.Decode(product.Name)) is not { Length: > 0 } name) return null;

        var code = Code().IsMatch(product.Sku ?? "") ? product.Sku : null;
        if (code is null)
        {
            // Pictures are named after the product's code.
            var picture = OwnPicture().Match(html);
            if (picture.Success) (code, product.Hints["codeFrom"]) = (picture.Groups["code"].Value, "picture");
            else if (product.Hints["soldAs"].Text == SeveralProducts || page.Groups["choice"].Success) return null;
        }
        var size = Size().Match(html);
        if (size.Success) product.Hints["volumeMl"] = int.Parse(size.Groups["ml"].Value, CultureInfo.InvariantCulture);
        BoxContents.AddTo(product.Hints, source, name, code, Description(html));
        return product with { Name = name.EndsWith(AllLanguages, StringComparison.Ordinal) ? name[..^AllLanguages.Length] : name, Sku = code };
    }

    /// <summary>
    /// What it says of the product. A box has its paints on lines of their own, or all in one sentence, "It includes: 1 Red,
    /// 2 Blue and 1 Green." That sentence is broken up here into such lines.
    /// </summary>
    private static string Description(string html)
    {
        var text = InScript().Match(html) is { Success: true } script ? JsonElement.Parse(script.Groups["text"].Value).GetString()! : InMarkup().Match(html).Groups["text"].Value;
        var lines = Enumeration().Replace(text, list => $":<br>{BetweenItems().Replace(list.Groups["items"].Value, "<br>")}<br>");
        return CountOfItem().Replace(lines, "${count}x ");
    }

    /// <summary>Until 2017 all is in the markup.</summary>
    private static ArchivedProduct FromMarkup(string html, string own)
    {
        var block = OwnBlock(html, own);
        return new(NameIn(html))
        {
            Sku = CodeOfProduct().Matches(html).FirstOrDefault(link => link.Groups["product"].Value == own)?.Groups["code"].Value,
            Prices = new(Gbp: Pounds(Price().Match(block).Groups[1].Value.Replace("<sup>", "", StringComparison.Ordinal))),
            Hints = new() { ["soldAs"] = TextOrNull(SoldAs().Match(block).Groups[1].Value) },
        };
    }

    /// <summary>£1,250.00 has its comma between thousands.</summary>
    private static decimal? Pounds(string amount) => Prices.Printed(amount.Replace(",", "", StringComparison.Ordinal));

    /// <summary>From its title to its description or to the next product. A page that sells its product no more has other products' prices only.</summary>
    private static string OwnBlock(string html, string own)
    {
        var start = html.IndexOf("test-product-title", StringComparison.Ordinal);
        if (start < 0) return "";
        var end = EndOfBlock().Matches(html, start).FirstOrDefault(end => end.Groups["product"].Value != own);
        return html[start..(end?.Index ?? html.Length)];
    }

    /// <summary>The title without the name of the shop.</summary>
    private static string NameIn(string html)
    {
        var title = new[] { SharedTitle().Match(html).Groups[1].Value, Html.Title(html) }.Select(title => Html.Collapsed(title, "")).FirstOrDefault(title => title.Length > 0) ?? "";
        return BeforeShopName.FirstOrDefault(mark => title.Contains(mark, StringComparison.Ordinal)) is { } mark ? title.Split(mark)[0] : title;
    }

    /// <summary>From 2017 on a script holds an object about the product.</summary>
    private static ArchivedProduct FromDetail(JsonElement detail)
    {
        var fields = Get(detail, "productFieldObject");
        return new(Text(detail, "productName") ?? Text(detail, "displayName") ?? "")
        {
            Sku = Text(detail, "skuId"),
            Prices = new(Gbp: Text(detail, "currencyCode") == "GBP" ? Prices.Printed(Text(detail, "price")) : null),
            Hints = new()
            {
                ["launchDate"] = DayOf(Text(detail, "launchDate")),
                ["shelves"] = Text(fields, "dimension10")?.Split('|'),
                ["departments"] = Text(fields, "category")?.Split('|'),
                ["soldAs"] = IsTrue(detail, "isExternalDigital") ? SoldElsewhere : Text(Get(detail, "gtmAttributes"), "type"),
                ["madeToOrder"] = IsTrue(detail, "isMadeToOrder") ? true : default(Hint),
            },
        };
    }

    /// <summary>In autumn 2019 the script draws the whole page, from an entry of the shop's search, where every fact is a list of one.</summary>
    private static ArchivedProduct FromRecord(JsonElement attributes)
    {
        // Only paints have it. They are titled by the colour alone, which another range may have too.
        var range = First(attributes, "product.specifiedDimensionValue");
        var display = Year().Replace(First(attributes, "product.displayName") ?? "", "");
        return new(range is null ? First(attributes, "product.title") ?? display : display)
        {
            Sku = First(attributes, "sku.repositoryId"),
            Prices = new(Gbp: First(attributes, "sku.price") is ['£', .. var amount] ? Pounds(amount) : null),
            Hints = new()
            {
                ["launchDate"] = DayOf(First(attributes, "product.launchDate")),
                ["shelves"] = range is null ? null : new[] { range },
                ["departments"] = Text(Entry(attributes, "analytics.productFieldObject"), "category")?.Split('|'),
                ["soldAs"] = First(attributes, "product.isExternalDigital") == "1" ? SoldElsewhere : First(attributes, "sku.productType") is { } type ? Capital().Replace(type, " $0").ToLowerInvariant() : null,
                ["madeToOrder"] = First(attributes, "product.isMadeToOrder") == "1" ? true : default(Hint),
            },
        };
    }

    /// <summary>The smallest object around the mark that says it is about the product.</summary>
    private static JsonElement? DataOf(string html)
    {
        if (DetailMark().Match(html) is not { Success: true } mark) return null;
        var bytes = Encoding.UTF8.GetBytes(html);
        var place = Encoding.UTF8.GetByteCount(html.AsSpan(0, mark.Index));
        for (var start = place; (start = bytes.AsSpan(0, start).LastIndexOf((byte)'{')) >= 0;)
            try
            {
                var reader = new Utf8JsonReader(bytes.AsSpan(start)); // it stops after the one value
                var data = JsonElement.ParseValue(ref reader);
                if (start + reader.BytesConsumed > place) return data;
            }
            catch (JsonException)
            {
                // A brace of the script's own.
            }
        return null;
    }

    private static JsonElement Get(JsonElement node, string name) => node.ValueKind == JsonValueKind.Object && node.TryGetProperty(name, out var value) ? value : default;

    private static string? Text(JsonElement node, string name) => TextOf(Get(node, name));

    private static bool IsTrue(JsonElement node, string name) => Get(node, name).ValueKind == JsonValueKind.True;

    private static JsonElement Entry(JsonElement attributes, string name) => Get(attributes, name) is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray().FirstOrDefault() : default;

    private static string? First(JsonElement attributes, string name) => TextOf(Entry(attributes, name));

    private static string? TextOf(JsonElement value) => value.ValueKind == JsonValueKind.String ? TextOrNull(value.GetString()!) : null;

    private static string? TextOrNull(string text) => text.Length > 0 ? text : null;

    /// <summary>Written as 17/10/2015, and in the end as milliseconds since 1970.</summary>
    private static string? DayOf(string? stated)
    {
        if (stated is null) return null;
        var day = long.TryParse(stated, NumberStyles.None, CultureInfo.InvariantCulture, out var milliseconds)
            ? DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime) : DateOnly.ParseExact(stated, "d/M/yyyy", CultureInfo.InvariantCulture);
        return day == NobodysDay ? null : $"{day:yyyy-MM-dd}";
    }

    /// <summary>What the shop had where nobody had entered a day.</summary>
    private static readonly DateOnly NobodysDay = new(1975, 1, 1);

    // With "multi_sku" the page lets one choose, among the Dry paints or the languages of a book.
    [GeneratedRegex(@"\btest-page-prod-tmpl_(?<choice>multi_sku_)?product-(?<own>prod\w+)", RegexOptions.CultureInvariant)] private static partial Regex OwnId();
    [GeneratedRegex("""data-productid="(?<product>[^"]*)"\s+data-skuid="(?<code>[0-9]+)"|skuId=(?<code>[0-9]+)&(?:amp;)?(?:type=[^&"]*&(?:amp;)?)?productId=(?<product>\w+)""", RegexOptions.CultureInvariant)]
    private static partial Regex CodeOfProduct();
    [GeneratedRegex("""data-productid="(?<product>[^"]*)"|id="main-details"|<h4\b""", RegexOptions.CultureInvariant)] private static partial Regex EndOfBlock();
    [GeneratedRegex("""class="price[^"]*">\s*£([0-9,]+(?:(?:<sup>)?\.[0-9]{2})?)""", RegexOptions.CultureInvariant)] private static partial Regex Price();
    [GeneratedRegex("data-gtm-type=\"([^\"]+)\"", RegexOptions.CultureInvariant)] private static partial Regex SoldAs();
    [GeneratedRegex("property=\"og:title\"\\s+content=\"([^\"]*)\"", RegexOptions.CultureInvariant)] private static partial Regex SharedTitle();
    [GeneratedRegex("""
        property="og:image"\s+content="[^"]*/(?<code>[0-9]{11})_[^"/]*"|<img\s+src="[^"]*/(?<code>[0-9]{11})_[^"/]*"\s+class="main-image|productMedia\s*=\s*\[\{"imgPath":"(?<code>[0-9]{11})_
        """, RegexOptions.CultureInvariant)]
    private static partial Regex OwnPicture();
    [GeneratedRegex(@"""@type""\s*:\s*""(?:Product|Record)Detail""", RegexOptions.CultureInvariant)] private static partial Regex DetailMark();
    [GeneratedRegex(@"\A[0-9]{11}\z", RegexOptions.CultureInvariant)] private static partial Regex Code();
    [GeneratedRegex(@"\s*\((?:19|20)[0-9]{2}\)", RegexOptions.CultureInvariant)] private static partial Regex Year();
    [GeneratedRegex("[A-Z]", RegexOptions.CultureInvariant)] private static partial Regex Capital();
    [GeneratedRegex(@"""productInfoDescription""\s*:\s*(?<text>""(?:[^""\\]|\\.)*"")", RegexOptions.CultureInvariant)] private static partial Regex InScript();
    [GeneratedRegex("""test-description">.*?<div class="content">(?<text>.*?)</div>""", RegexOptions.CultureInvariant | RegexOptions.Singleline)] private static partial Regex InMarkup();
    [GeneratedRegex(@"(?:(?<=\b(?:includ(?:es|ing)|are|paints?))\s?[:-]|(?<=\bwhich includes))\s+(?<items>[^<.:]+,[^<.:]+)\.", RegexOptions.CultureInvariant)] private static partial Regex Enumeration();
    [GeneratedRegex(@"\s*,\s*(?:and\s+)?|\s+and\s+", RegexOptions.CultureInvariant)] private static partial Regex BetweenItems();
    // "1 Red", "1 pot of Red".
    [GeneratedRegex(@"(?<=(?:>|\n)\s*)(?<count>[0-9]{1,2})(?:\s|&nbsp;)+(?:pots? of )?(?=[‘’']?\p{Lu})", RegexOptions.CultureInvariant)] private static partial Regex CountOfItem();
    [GeneratedRegex(@"\b(?:pot|can|tub) contains (?<ml>[0-9]+)\s?ml\b|\bin a handy (?<ml>[0-9]+)\s?ml\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Size();
}
