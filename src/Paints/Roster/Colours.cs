using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

internal sealed record ToneOfGroup(string Group, int Tone);

internal sealed record PotColour(string? Family, bool IsColourless, ToneOfGroup? Tone);

internal static class Colours
{
    /// <summary>The shop gives every paint a family of colours, and none to a medium or a varnish.</summary>
    /// <param name="paint">All releases of the paint, which have one colour.</param>
    public static PotColour Of(Pot pot, IEnumerable<Pot> paint)
    {
        var pages = paint.SelectMany(other => other.Offers).ToList();
        return new(Stated(pot, pages, Family), pages.Count > 0 && pages.All(page => Family(page) is null), Stated(pot, pages, Tone));
    }

    /// <summary>What the release's own page says; else what the pages of the paint say, when they agree.</summary>
    private static T? Stated<T>(Pot pot, IEnumerable<Offer> pages, Func<Offer, T?> value) where T : class =>
        pot.Offers.Select(value).FirstOrDefault(own => own is not null)
        ?? (pages.Select(value).OfType<T>().Distinct().ToList() is [var only] ? only : null);

    private static string? Family(Offer offer) => offer.Row.Hints["colourFamily"].Text;

    private static ToneOfGroup? Tone(Offer offer) =>
        offer.Row.Hints["toneGroup"].Text is { } group && offer.Row.Hints["tone"].Number is { } tone ? new(group, (int)tone) : null;
}
