using System.Globalization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Swatches;

/// <summary>A colour as a picture stores it.</summary>
public readonly record struct Rgb(byte Red, byte Green, byte Blue)
{
    public string Hex => string.Create(CultureInfo.InvariantCulture, $"#{Red:X2}{Green:X2}{Blue:X2}");

    public Lab Lab => Colour.ToLab(Red, Green, Blue);

    /// <summary>Reads what <see cref="Hex"/> writes.</summary>
    public static Rgb Parse(string hex) =>
        Convert.FromHexString(hex.AsSpan(1)) is [var red, var green, var blue] ? new Rgb(red, green, blue) : throw new FormatException($"{hex} is no #RRGGBB");

    /// <summary>The plain distance of two colours, 0 to 441. It tells paint from paper, for which it is good enough.</summary>
    public double DistanceTo(Rgb other) =>
        Math.Sqrt(Square(Red - other.Red) + Square(Green - other.Green) + Square(Blue - other.Blue));

    /// <summary>How different two colours look (CIEDE2000): 1 is just visible, 5 is close.</summary>
    public double DeltaE(Rgb other) => Colour.DeltaE2000(Lab, other.Lab);

    /// <summary>The colour that a picture would show in another light: <see cref="ItemImage"/> says what the numbers do.</summary>
    public Rgb InLight(double brightness, double gamma)
    {
        return new Rgb(Lit(Red), Lit(Green), Lit(Blue));

        byte Lit(byte channel) => (byte)Math.Clamp(Math.Round(255 * Math.Pow(channel / 255.0, gamma) * brightness), 0, 255);
    }

    /// <summary>The middle value of each channel. Unlike a mean it ignores a highlight, printed text or a chip's border.</summary>
    public static Rgb Median(IReadOnlyCollection<Rgb> colours)
    {
        var (red, green, blue) = CountValues(colours);
        return new Rgb(Middle(red), Middle(green), Middle(blue));

        byte Middle(int[] counts) => (byte)Math.Round((ValueAt(counts, (colours.Count - 1) / 2) + ValueAt(counts, colours.Count / 2)) / 2.0);

        static int ValueAt(int[] counts, int rank)
        {
            var value = 0;
            for (var seen = counts[0]; seen <= rank; seen += counts[value]) value++;
            return value;
        }
    }

    /// <summary>How uneven a surface is: the standard deviation of a channel, as the mean of the three.</summary>
    public static double Spread(IReadOnlyCollection<Rgb> colours)
    {
        var (red, green, blue) = CountValues(colours);
        return (Deviation(red) + Deviation(green) + Deviation(blue)) / 3;

        double Deviation(int[] counts)
        {
            long sum = 0, squares = 0;
            for (var value = 0; value < counts.Length; value++)
            {
                sum += (long)counts[value] * value;
                squares += (long)counts[value] * value * value;
            }
            return Math.Sqrt((double)((Int128)colours.Count * squares - (Int128)sum * sum)) / colours.Count;
        }
    }

    private static (int[] Red, int[] Green, int[] Blue) CountValues(IReadOnlyCollection<Rgb> colours)
    {
        var (red, green, blue) = (new int[256], new int[256], new int[256]);
        foreach (var colour in colours)
        {
            red[colour.Red]++;
            green[colour.Green]++;
            blue[colour.Blue]++;
        }
        return (red, green, blue);
    }

    private static double Square(int difference) => difference * difference;
}
