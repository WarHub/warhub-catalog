namespace WarHub.Catalog.Core;

/// <summary>EAN barcodes. A UPC of 12 digits is the EAN with a 0 before it.</summary>
public static class Barcode
{
    /// <summary>What a reader stores: the digits the site printed, unchecked. Null when there are none.</summary>
    public static string? Digits(string? printed)
    {
        var digits = string.Concat((printed ?? "").Where(char.IsAsciiDigit));
        return digits.Length > 0 ? digits : null;
    }

    /// <summary>
    /// The number as 8 or 13 digits, or null when it is none. Spaces and hyphens may stand in it. Of 14 digits only a unit's
    /// number, which begins with 0, is a barcode; the others are cases. One of 8 digits may be filled up with zeros.
    /// </summary>
    public static string? Normalize(string? printed)
    {
        var digits = string.Concat((printed ?? "").Where(letter => letter is not (' ' or '-')));
        if (digits.Any(letter => !char.IsAsciiDigit(letter)) || digits.All(letter => letter == '0')) return null;
        var barcode = digits.Length switch
        {
            8 or 13 => digits,
            12 => "0" + digits,
            14 when digits[0] == '0' => digits[1..],
            _ => null,
        };
        return barcode?.Length == 13 && barcode.StartsWith("00000", StringComparison.Ordinal) ? barcode[5..] : barcode;
    }

    /// <summary>A barcode we would publish: normalised, with the right check digit. 977 is a magazine, whose issues share it.</summary>
    public static string? Canonical(string? printed) =>
        Normalize(printed) is { } barcode && CheckDigit(barcode[..^1]) == barcode[^1] && !barcode.StartsWith("977", StringComparison.Ordinal) ? barcode : null;

    /// <summary>
    /// The barcode that a shop uses as its own number, alone or with two letters for the language after it. None begins with
    /// 99, but the codes of Games Workshop do, and shops add two digits to them.
    /// </summary>
    public static string? InNumber(string? number) =>
        number is { Length: 13 or 15 } and not ['9', '9', ..] && number[13..].All(char.IsAsciiLetterUpper) ? Canonical(number[..13]) : null;

    /// <summary>The digit that follows <paramref name="body"/>, for a number of any length.</summary>
    public static char CheckDigit(string body)
    {
        var sum = body.Reverse().Select((digit, place) => (digit - '0') * (place % 2 == 0 ? 3 : 1)).Sum();
        return (char)('0' + (10 - (sum % 10)) % 10);
    }
}
