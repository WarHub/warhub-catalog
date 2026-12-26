using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace WarHub.Catalog.Swatches;

/// <summary>
/// Reads a tile that is an SVG drawing. Its paint is one flat fill, painted through a clip path in the shape of a pot or of a spray's
/// cloud, so the colour is read, not measured. A drawing that would show another colour than the declared one is refused.
/// </summary>
public static partial class SvgTile
{
    private static readonly string[] Shapes = ["rect", "path", "circle", "ellipse", "polygon", "polyline", "line", "text", "tspan"];
    private static readonly string[] NotPaintedInPlace =
        ["defs", "symbol", "clipPath", "mask", "pattern", "marker", "linearGradient", "radialGradient", "filter", "style", "script", "title", "desc", "metadata"];
    private static readonly string[] PaintedInOtherColours = ["image", "foreignObject", "use"];
    private static readonly string[] Effects = ["opacity", "fill-opacity", "display", "visibility", "filter", "mask", "mix-blend-mode"];

    /// <summary>Told by the content, because the names of the files are wrong about their type.</summary>
    public static bool IsSvg(byte[] file) => SvgStart().IsMatch(Encoding.UTF8.GetString(file.AsSpan(0, Math.Min(file.Length, 4096))));

    public static Rgb ReadFill(byte[] file)
    {
        var drawing = Parse(file);
        if (drawing.Descendants().Any(element => element.Name.LocalName == "style" && !string.IsNullOrWhiteSpace(element.Value)))
            throw new InvalidDataException("svg carries a <style> sheet (selector-based styles cannot be resolved)");

        var paint = drawing.Descendants()
            .Where(element => element.AncestorsAndSelf().Any(IsClippedToPot))
            .Where(element => !element.AncestorsAndSelf().Any(ancestor => NotPaintedInPlace.Contains(ancestor.Name.LocalName)));
        var fills = paint.Select(FillOf).OfType<Rgb>().Distinct().ToList();
        return fills switch
        {
            [var fill] => fill,
            [] => throw new InvalidDataException("no pot fill"),
            _ => throw new InvalidDataException($"ambiguous pot fills: {string.Join(", ", fills.Select(fill => fill.Hex).Order(StringComparer.Ordinal))}"),
        };
    }

    private static XDocument Parse(byte[] file)
    {
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(file), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            return XDocument.Load(reader);
        }
        catch (XmlException e)
        {
            throw new InvalidDataException($"unparseable svg ({e.Message})", e);
        }
    }

    private static bool IsClippedToPot(XElement element) => PropertyOf(element, "clip-path") is { } clip && PotClip().IsMatch(clip);

    /// <summary>The colour an element paints, null when it paints none. A shape without a fill of its own has its nearest ancestor's.</summary>
    private static Rgb? FillOf(XElement element)
    {
        var name = element.Name.LocalName;
        if (PaintedInOtherColours.Contains(name)) throw new InvalidDataException($"pot group paints through <{name}>");
        if (!Shapes.Contains(name)) return null;

        foreach (var ancestor in element.AncestorsAndSelf())
            foreach (var effect in Effects)
                if (PropertyOf(ancestor, effect) is { } value && ChangesColour(effect, value))
                    throw new InvalidDataException($"pot shape does not show its declared fill ({effect}: {value})");

        var fill = element.AncestorsAndSelf().Select(ancestor => PropertyOf(ancestor, "fill")).FirstOrDefault(value => value is not null)
            ?? throw new InvalidDataException("pot shape has no explicit fill (a renderer would paint default black)");
        if (fill.Equals("none", StringComparison.OrdinalIgnoreCase)) return null;
        if (fill.StartsWith("url(", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"pot fill is a paint server ({fill}), not a flat colour");
        return HexColour().IsMatch(fill) ? Rgb.Parse(fill) : throw new InvalidDataException($"unsupported pot fill '{fill}'");
    }

    private static bool ChangesColour(string effect, string value) => effect switch
    {
        "opacity" or "fill-opacity" => !(double.TryParse(value, CultureInfo.InvariantCulture, out var opacity) && opacity >= 1),
        "display" => value == "none",
        "visibility" => value is "hidden" or "collapse",
        "mix-blend-mode" => value != "normal",
        _ => value != "none",
    };

    /// <summary>The inline style wins over the attribute. An empty value is none, as for a browser: Games Workshop writes <c>fill=""</c>.</summary>
    private static string? PropertyOf(XElement element, string name)
    {
        var declarations = (element.Attribute("style")?.Value ?? "").Split(';').Select(declaration => declaration.Split(':', 2, StringSplitOptions.TrimEntries));
        var inline = declarations.LastOrDefault(pair => pair.Length == 2 && pair[0].Equals(name, StringComparison.OrdinalIgnoreCase))?[1];
        var value = string.IsNullOrEmpty(inline) ? element.Attribute(name)?.Value.Trim() : inline;
        return string.IsNullOrEmpty(value) ? null : value;
    }

    [GeneratedRegex(@"\A\uFEFF?(?>(?:\s|<\?xml[^>]*\?>|<!--.*?-->)*)<svg", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex SvgStart();

    [GeneratedRegex(@"\Aurl\(\s*['""]?#(?:pot|spray)['""]?\s*\)\z", RegexOptions.CultureInvariant)]
    private static partial Regex PotClip();

    [GeneratedRegex("\\A#[0-9a-fA-F]{6}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex HexColour();
}
