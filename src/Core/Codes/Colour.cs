using System.Globalization;

namespace WarHub.Catalog.Core;

/// <summary>A colour in the CIELAB space, where distances are near to what an eye sees.</summary>
public readonly record struct Lab(double L, double A, double B);

/// <summary>Colours as <c>#RRGGBB</c>, and how far apart they look.</summary>
public static class Colour
{
    /// <summary>Three or six hex digits, with or without the #, as <c>#RRGGBB</c>. Null when the text is no colour.</summary>
    public static string? Hex(string? text)
    {
        var digits = (text ?? "").Trim().TrimStart('#');
        if (digits.Length == 3) digits = string.Concat(digits.Select(digit => new string(digit, 2)));
        return digits.Length == 6 && digits.All(char.IsAsciiHexDigit) ? "#" + digits.ToUpperInvariant() : null;
    }

    public static (int R, int G, int B) Rgb(string hex)
    {
        var value = int.Parse(hex.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return (value >> 16, (value >> 8) & 0xFF, value & 0xFF);
    }

    /// <summary>From sRGB, under daylight (D65).</summary>
    public static Lab ToLab(string hex)
    {
        var (r, g, b) = Rgb(hex);
        return ToLab(r, g, b);
    }

    /// <summary>The same for channels from 0 to 255 that lie between two whole numbers.</summary>
    public static Lab ToLab(double r, double g, double b)
    {
        var (red, green, blue) = (Linear(r / 255.0), Linear(g / 255.0), Linear(b / 255.0));
        var x = Curve((0.4124564 * red + 0.3575761 * green + 0.1804375 * blue) / 0.95047);
        var y = Curve((0.2126729 * red + 0.7151522 * green + 0.0721750 * blue) / 1.00000);
        var z = Curve((0.0193339 * red + 0.1191920 * green + 0.9503041 * blue) / 1.08883);
        return new(116.0 * y - 16.0, 500.0 * (x - y), 200.0 * (y - z));
    }

    /// <summary>
    /// The CIEDE2000 distance, in the notation of Sharma, Wu and Dalal (2005). The order of the sums decides the last
    /// digit, and the last digit decides which of two paints comes first.
    /// </summary>
    public static double DeltaE2000(Lab one, Lab two)
    {
        var chroma = (Math.Sqrt(one.A * one.A + one.B * one.B) + Math.Sqrt(two.A * two.A + two.B * two.B)) / 2.0;
        var g = 0.5 * (1.0 - Strength(chroma));
        var (a1, a2) = (one.A * (1.0 + g), two.A * (1.0 + g));
        var (c1, c2) = (Math.Sqrt(a1 * a1 + one.B * one.B), Math.Sqrt(a2 * a2 + two.B * two.B));
        var (h1, h2) = (Hue(a1, one.B), Hue(a2, two.B));

        // A grey has no hue, and needs no case of its own: without its chroma dH is 0, and so is all that the hue goes into.
        var turn = Math.Abs(h2 - h1) <= 180 ? h2 - h1 : h2 - h1 > 180 ? h2 - h1 - 360 : h2 - h1 + 360;
        var hue = Math.Abs(h1 - h2) <= 180 ? (h1 + h2) / 2.0 : h1 + h2 < 360 ? (h1 + h2 + 360) / 2.0 : (h1 + h2 - 360) / 2.0;
        var lightness = (one.L + two.L) / 2.0;
        var c = (c1 + c2) / 2.0;

        var t = 1.0 - 0.17 * Cos(hue - 30) + 0.24 * Cos(2 * hue) + 0.32 * Cos(3 * hue + 6) - 0.20 * Cos(4 * hue - 63);
        var fromMiddle = (lightness - 50) * (lightness - 50);
        var dL = (two.L - one.L) / (1.0 + 0.015 * fromMiddle / Math.Sqrt(20.0 + fromMiddle));
        var dC = (c2 - c1) / (1.0 + 0.045 * c);
        var dH = 2.0 * Math.Sqrt(c1 * c2) * Math.Sin(Radians(turn / 2.0)) / (1.0 + 0.015 * c * t);
        var blue = 30.0 * Math.Exp(-((hue - 275) / 25.0) * ((hue - 275) / 25.0));
        var rotation = -Math.Sin(Radians(2 * blue)) * (2.0 * Strength(c));
        return Math.Sqrt(dL * dL + dC * dC + dH * dH + rotation * dC * dH);
    }

    /// <summary>From 0 for a grey to 1 for a strong colour.</summary>
    private static double Strength(double chroma)
    {
        var power = Math.Pow(chroma, 7);
        return Math.Sqrt(power / (power + 6103515625)); // 25 to the seventh
    }

    private static double Linear(double value) => value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);

    private static double Curve(double value)
    {
        const double Bend = 6.0 / 29.0;
        return value > Bend * Bend * Bend ? Math.Cbrt(value) : value / (3.0 * Bend * Bend) + 4.0 / 29.0;
    }

    private static double Hue(double a, double b)
    {
        if (a == 0 && b == 0) return 0;
        var degrees = Math.Atan2(b, a) * (180.0 / Math.PI);
        return degrees >= 0 ? degrees : degrees + 360.0;
    }

    private static double Cos(double degrees) => Math.Cos(Radians(degrees));

    private static double Radians(double degrees) => degrees * (Math.PI / 180.0);
}
