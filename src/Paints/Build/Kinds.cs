using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

/// <summary>
/// What a paint is for, what kind of paint it is and how it dries. Each question goes first to what people and makers say,
/// then to the name, and last to the range.
/// </summary>
internal static partial class Kinds
{
    public const string Metallic = "Metallic";
    private const string Standard = "Standard";

    private static readonly HashSet<string> SeeThrough = new(["Shade", "Wash", "Contrast", "Glaze", "Ink", "Transparent"], StringComparer.Ordinal);
    private static readonly HashSet<string> MetalFamilies = new(["Gold", "Silver", "Brass", "Bronze", "Copper"], StringComparer.Ordinal);
    private static readonly PaintRange Unknown = new() { Type = Standard };

    /// <summary>Null for a range that the maker's file does not have.</summary>
    public static PaintRange? RangeOf(PaintMaker maker, Paint paint) => maker.Ranges.GetValueOrDefault(RangeName(paint.Details.Set));

    /// <summary>The set without a closing "(discontinued)", which says something of the paints and not of the range.</summary>
    public static string RangeName(string set)
    {
        const string Gone = "(discontinued)";
        return set.EndsWith(Gone, StringComparison.OrdinalIgnoreCase) ? set[..^Gone.Length].TrimEnd() : set;
    }

    public static Paint Decide(PaintMaker maker, Paint paint, StatedKind stated, Role? decided)
    {
        var range = RangeOf(maker, paint) ?? Unknown;
        var hints = maker.Names.Where(hint => Fits(hint, paint)).ToList();
        var role = decided ?? hints.FirstOrDefault(hint => hint.Role is not null)?.Role ?? RoleOfName(paint.Name) ?? range.Role;
        var isMetallic = stated.IsMetallic ?? IsMetallic(paint, range, role);
        // A medium, a varnish or a clear primer leaves no colour. What a source shows for one is the paper, the bottle or a stand-in.
        var colourless = paint.Colourless ?? (IsColourless(role) || hints.Any(hint => hint.IsColourless) ? true : null);
        var details = colourless == true ? paint.Details.WithoutColour() : paint.Details;
        var finish = stated.Finish ?? (isMetallic ? Metallic : null) ?? range.Finish ?? hints.FirstOrDefault(hint => hint.Finish is not null)?.Finish
            ?? FinishOfName(paint) ?? maker.Finish;
        var type = stated.Type ?? hints.FirstOrDefault(hint => hint.Type is not null)?.Type ?? TypeOf(paint, range, role, isMetallic, hints);
        var effects = Looks.EffectsOf(paint, range, hints, role, type, isMetallic || finish == Metallic);
        var result = paint with
        {
            Role = role,
            MadeFor = range.MadeFor ?? maker.MadeFor,
            Colourless = colourless,
            Details = details with
            {
                Effects = effects,
                ShiftColours = effects.Contains(Effect.ColourShift) ? Looks.HuesIn(paint.Name) : [],
                Type = type,
                Finish = finish,
            },
        };
        return result with { Details = result.Details with { Opacity = Looks.OpacityOf(result, range, hints, stated.Opacity, IsSeeThrough(maker, result)) } };
    }

    /// <summary>What is wrong with the role, or null.</summary>
    public static string? Fault(Paint paint) => (IsColourless(paint.Role), paint.Colourless == true) switch
    {
        (true, false) => $"{paint.Id} is `colourless: false` and its role is {Lower(paint.Role)}: give it the role colour in overrides.yaml, or take the flag back",
        (false, true) when paint.Role == Role.Colour => $"{paint.Id} is `colourless: true` and its role is colour: give it another in overrides.yaml, or take the flag back",
        _ => null,
    };

    /// <summary>For a comparison of colours: the one below shows through this paint.</summary>
    public static bool IsSeeThrough(PaintMaker maker, Paint paint) =>
        SeeThrough.Contains(paint.Details.Type) || IsClear(paint, maker.Names.Where(hint => Fits(hint, paint)));

    /// <summary>
    /// A colour that soaks in, is worn or is fired looks as what it is put on, one number does not say how flakes, a shift or a
    /// glow look, and an estimate is too rough to compare. None of these stands in for another paint.
    /// </summary>
    public static bool HasEquivalents(Paint paint) => paint.Details.Type is not ("Dye" or "Wax" or "Face Paint" or "Ceramic Glaze")
        && !paint.Details.Effects.Any(effect => effect is Effect.ColourShift or Effect.Glitter or Effect.Glow) && paint.Details.HexBasis != HexBasis.Estimate;

    /// <summary>The words name a metal, and do not only sound like one.</summary>
    public static bool NamesMetal(string words) => (Metal().IsMatch(words) && !NotTheMetal().IsMatch(words)) || MetallicWord().IsMatch(words);

    private static string TypeOf(Paint paint, PaintRange range, Role role, bool isMetallic, IReadOnlyList<PaintHint> hints)
    {
        if (range.TypeIsFixed || range.Type is "Spray" or "Marker" or "Fabric" or "Screen Ink" or "Dye" or "Wax" or "Face Paint" or "Rubber Coating" or "Ceramic Glaze") return range.Type;
        if (role == Role.Primer) return "Primer";
        if (role == Role.Varnish) return "Varnish";
        if (role != Role.Colour || isMetallic) return range.Type;
        if (range.Type == Metallic) return Standard;
        if (range.Type is not (Standard or "Technical" or "Base")) return range.Type;
        return Wash().IsMatch(paint.Name) ? "Wash"
            : Glaze().IsMatch(paint.Name) ? "Glaze"
            : Ink().IsMatch(paint.Name) ? "Ink"
            : IsClear(paint, hints) ? "Transparent"
            : range.Type;
    }

    private static bool IsMetallic(Paint paint, PaintRange range, Role role)
    {
        if (paint.Details.ColourFamily is { } family) return MetalFamilies.Contains(family);
        // The gloss black that goes under a chrome stands among the chromes.
        if (range.Type is Metallic or "Colorshift") return role == Role.Colour && !BlackBase().IsMatch(paint.Name);
        if (SeeThrough.Contains(range.Type) && !range.HasMetallics) return false;
        return SaysMetallic().IsMatch(paint.Name) || Metal().IsMatch(paint.Name) && !NotTheMetal().IsMatch(paint.Name);
    }

    private static string? FinishOfName(Paint paint)
    {
        var text = $"{paint.Details.Set} {paint.Name}";
        return Satin().IsMatch(text) ? "Satin"
            : Gloss().IsMatch(text) || BlackBase().IsMatch(paint.Name) || Water().IsMatch(paint.Name) ? "Gloss"
            : Matte().IsMatch(text) ? "Matte"
            : null;
    }

    private static bool IsClear(Paint paint, IEnumerable<PaintHint> hints) => ClearTint().IsMatch(paint.Name) || hints.Any(hint => hint.IsClear);

    private static bool Fits(PaintHint hint, Paint paint) =>
        (hint.Range is null || hint.Range == RangeName(paint.Details.Set))
        && (hint.Name is null || DataPattern.Find(hint.Name, ignoreCase: true).IsMatch(paint.Name))
        && (hint.Code is null || DataPattern.Find(hint.Code, ignoreCase: true).IsMatch(paint.ProductCode ?? ""));

    private static bool IsColourless(Role role) => role is Role.Varnish or Role.Medium or Role.Cleaner;

    private static string Lower(Role role) => role.ToString().ToLowerInvariant();
}
