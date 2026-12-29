using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>
/// The sentences of a maker's page that tell how many models a box holds, what they are made of or their scale, and the lines
/// that count what is in it. They are kept as they stand, unread, for the reasons that <see cref="BoxContents"/> has.
/// </summary>
public static partial class BoxText
{
    private const int LongestSentence = 400, MostSentences = 24, LongestItem = 120;

    /// <summary>Sets <c>boxText</c> when the page is that of the product's own maker.</summary>
    public static void AddTo(Hints hints, Source source, string maker, string? html)
    {
        if (string.IsNullOrEmpty(html) || !source.IsMakersOwn(maker)) return;
        var telling = Html.Lines(html).SelectMany(line => SentenceEnd().Split(line)).Where(Tells).Distinct(StringComparer.Ordinal).ToList();
        // Half a list would be read as a smaller box.
        if (telling.Count > MostSentences || telling.Exists(sentence => sentence.Length > LongestSentence && Item().IsMatch(sentence))) telling.RemoveAll(sentence => Item().IsMatch(sentence));
        hints["boxText"] = telling.Where(sentence => sentence.Length <= LongestSentence).Take(MostSentences).ToArray();
    }

    private static bool Tells(string sentence) => !Paint().IsMatch(sentence) && (Item().IsMatch(sentence) || (sentence.Length <= LongestItem && Uncounted().IsMatch(sentence)) || (Thing().IsMatch(sentence) && Fact().IsMatch(sentence)));

    private const RegexOptions AnyCase = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture;
    private const string Number = "[0-9]{1,3}|a single|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty|thirty";

    [GeneratedRegex(@"(?<=[.!?]) ", RegexOptions.CultureInvariant)] private static partial Regex SentenceEnd();
    [GeneratedRegex($@"\A[ •·–*-]*({Number})( ?[x×])? ", AnyCase)] private static partial Regex Item();
    // With such a line the numbers do not count all: "Plastic Alice and Bob Miniatures", "Each box contains".
    [GeneratedRegex(@"\w (models?|miniatures?|figures?|minis?)[ .)]*\z|\beach (box(ed set)?|set|pack|blister) contains\b", AnyCase)] private static partial Regex Uncounted();
    [GeneratedRegex(@"\b(models?|miniatures?|figures?|minis?|kits?|components|sprues?|frames?|scale|materials?|made|cast|box(ed)? sets?)\b", AnyCase)] private static partial Regex Thing();
    [GeneratedRegex($@"\b({Number}|plastic|resin|metal|pewter|mdf|pvc|hips|[0-9]{{1,3}} ?mm|1[:/][0-9]{{2,4}})\b", AnyCase)] private static partial Regex Fact();
    // What to paint the models with, and what the shop that sells them also sells.
    [GeneratedRegex(@"\b(paints?|brush(es)?|varnish|primer|colou?rs?|glue)\b|[0-9] ?ml\b", AnyCase)] private static partial Regex Paint();
}
