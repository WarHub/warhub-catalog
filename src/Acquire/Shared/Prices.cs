using System.Globalization;

namespace WarHub.Catalog.Acquire;

/// <summary>The currencies that a product or paint has a price in.</summary>
public enum Currency { Gbp, Usd, Eur, Cad }

/// <summary>What something costs, in each currency that is known.</summary>
public readonly record struct Prices(decimal? Gbp = null, decimal? Usd = null, decimal? Eur = null, decimal? Cad = null)
{
    /// <summary>Some shops calculate in binary numbers and state 6.95 as 6.9500000000000002, so it is rounded to cents.</summary>
    public static Prices Of(Currency currency, decimal? amount)
    {
        var price = amount is { } exact ? Math.Round(exact, 2, MidpointRounding.AwayFromZero) : amount;
        return currency switch
        {
            Currency.Gbp => new(Gbp: price),
            Currency.Usd => new(Usd: price),
            Currency.Eur => new(Eur: price),
            Currency.Cad => new(Cad: price),
            _ => throw new ArgumentOutOfRangeException(nameof(currency)),
        };
    }

    /// <summary>
    /// An amount as a page prints it. A shop that has no price for an item prints 0, or nothing. A comma is refused, because it
    /// may stand between thousands or before the cents.
    /// </summary>
    public static decimal? Printed(string? text) =>
        !string.IsNullOrEmpty(text) && decimal.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture) is > 0 and var amount ? amount : null;

    /// <summary>The currency of a code a site prints, whatever its case. Null for one we have no field for; the price then is none.</summary>
    public static Currency? Parse(string? code) => code?.ToUpperInvariant() switch
    {
        "GBP" => Currency.Gbp,
        "USD" => Currency.Usd,
        "EUR" => Currency.Eur,
        "CAD" => Currency.Cad,
        _ => null,
    };
}
