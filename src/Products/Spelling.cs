using System.Text;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>
/// How a name is written that its source prints in capitals. The words are the maker's, the capitals are the sheet's, so
/// each word is written as most names of the maker's products write it, and where none has it, as most names of all
/// products do. Where a phrase begins a word is counted apart, because there it has a capital anyway.
/// </summary>
internal sealed partial class Spelling
{
    /// <summary>A word that some names print in capitals and others do not is an abbreviation if the first are at least so many, and more than the others.</summary>
    private const int EnoughForAnAbbreviation = 3;

    // Bindings and languages of an edition, which every maker prints in capitals.
    private static readonly HashSet<string> Editions = Words("HB PB SB ENG FRA FRE FR DEU GER ITA IT ESP SPA CHN JPN POL POR RUS CZE CZ HUN ROM LAT DUT SLV ROW ROE JUC");
    // The small words of the languages Games Workshop prints in. Of the English ones only "our" is needed: how the others are
    // written is seen in everybody's names.
    private static readonly HashSet<string> Small = Words(
        "de du des la le les et au aux pour sur di da del dei della delle degli dello il lo gli con per y el los las en para por der die das den dem und von vom zu zum zur im our");
    private static readonly Dictionary<string, string> Languages = new(StringComparer.Ordinal)
    {
        ["english"] = "English", ["deutsch"] = "Deutsch", ["français"] = "Français", ["francais"] = "Français", ["italiano"] = "Italiano", ["español"] = "Español",
    };

    private readonly Dictionary<string, Vocabulary> ofMakers = new(StringComparer.Ordinal);
    private readonly Vocabulary ofAll = new();

    /// <summary>Learns from the names of all rows, those of paints too. One without a single capital, as in an address, tells as little as one in capitals.</summary>
    private Spelling(IEnumerable<Observation> rows)
    {
        foreach (var (maker, words) in rows.AsParallel().AsOrdered().Where(row => !IsInCapitals(row.Name) && row.Name.Any(char.IsUpper)).Select(row => (row.Manufacturer ?? "", WordsOf(row.Name))))
        {
            if (!ofMakers.TryGetValue(maker, out var ofMaker)) ofMakers.Add(maker, ofMaker = new());
            // A sentence does not say how a title writes its small words: "Union Infantry in sack coats".
            var isTitle = IsTitle(words);
            foreach (var word in words.Where(word => !word.IsLoud && (isTitle || !char.IsLower(word.Text[0]))))
            {
                ofMaker.Add(word);
                ofAll.Add(word);
            }
        }
    }

    /// <summary>The same rows. Those of a source that prints its names in capitals have them written the usual way.</summary>
    public static IReadOnlyList<Listing> WithoutCapitals(IReadOnlyList<Listing> listings, IEnumerable<IReadOnlyList<Observation>> evidence)
    {
        if (!listings.Any(listing => listing.Source.NamesInCapitals)) return listings;
        var spelling = new Spelling(evidence.SelectMany(rows => rows));
        return [.. listings.AsParallel().AsOrdered().Select(listing => listing.Source.NamesInCapitals ? listing with { Name = Closed(spelling.Respelled(listing.Name, listing.Maker)) } : listing)];
    }

    /// <summary>All words of a name in capitals, or else its phrases in capitals: "Crunch Times - RAT ATTACK!".</summary>
    private string Respelled(string name, string? maker)
    {
        var (all, vocabulary) = (IsInCapitals(name), ofMakers.GetValueOrDefault(maker ?? "") ?? ofAll);
        var (result, end) = (new StringBuilder(name.Length), 0);
        foreach (var word in WordsOf(name))
        {
            result.Append(name, end, word.Start - end).Append(all || word.IsLoud ? Written(word, vocabulary) : word.Text);
            end = word.Start + word.Text.Length;
        }
        return result.Append(name, end, name.Length - end).ToString();
    }

    private string Written(Word word, Vocabulary vocabulary)
    {
        var (text, plain) = (word.Text, Plain(word.Text));
        if (Editions.Contains(text)) return text;
        if (Languages.TryGetValue(plain, out var language)) return language;
        if (Measure().IsMatch(text)) return text[..^2] + text[^2..].ToLowerInvariant();
        if (Small.Contains(plain)) return word.IsFirst ? Capitalised(plain) : plain;
        if (Usual(plain, word.IsFirst) is { } usual) return usual;
        if (Elision().Match(text) is { Success: true } elision)
        {
            var (article, rest) = (elision.Groups[1].Value.ToLowerInvariant(), elision.Groups[3].Value.ToLowerInvariant());
            return (word.IsFirst ? Capitalised(article) : article) + elision.Groups[2].Value + (Usual(rest, true) ?? Capitalised(rest));
        }
        return text.Length < 4 || text.Any(char.IsDigit) ? text : Capitalised(plain);

        string? Usual(string word, bool isFirst) => vocabulary.Usual(word, isFirst) ?? ofAll.Usual(word, isFirst);
    }

    /// <summary>
    /// The name with its last bracket closed, when an edition stands in it. The sheets cut long names, "THE CODEX (DEU", and
    /// a few hands wrote something else in its place, or closed it twice.
    /// </summary>
    private static string Closed(string name)
    {
        if (name.Count(letter => letter == '(') == name.Count(letter => letter == ')') || LastBracket().Match(name) is not { Success: true } bracket) return name;
        var edition = bracket.Groups[1];
        return Editions.Contains(edition.Value) || Languages.ContainsKey(edition.Value.ToLowerInvariant()) ? name[..(edition.Index + edition.Length)] + ")" : name;
    }

    private static List<Word> WordsOf(string name)
    {
        var (words, end) = (new List<Word>(), 0);
        foreach (Match match in WordPattern().Matches(name))
        {
            var before = name[end..match.Index];
            end = match.Index + match.Length;
            // A letter with a word tied to it is no small word: "Snowman's A-Bomb".
            var isTiedLetter = match.Length == 1 && before != "-" && end < name.Length && name[end] == '-';
            words.Add(new(match.Value, match.Index, before, match.Index == 0 || isTiedLetter || PhraseStart().IsMatch(before)));
        }
        // A phrase in capitals has two long words in a row of them. "US LCVP Machine Gun Crew" has none.
        if (words.Count(word => IsShouted(word.Text)) < 2) return words;
        for (var first = 0; first < words.Count;)
        {
            var run = words.Skip(first).TakeWhile(word => word.Text == word.Text.ToUpperInvariant() || Measure().IsMatch(word.Text)).ToList();
            if (run.Count(word => IsShouted(word.Text)) > 1)
                foreach (var word in run) words[first++] = word with { IsLoud = true };
            else
                first += Math.Max(run.Count, 1);
        }
        return words;
    }

    /// <summary>Whether two thirds of the words within its phrases have a capital. Short ones do not count, nor does the second half of "Gore-gruntas".</summary>
    private static bool IsTitle(List<Word> words)
    {
        var within = words.Where(word => !word.IsFirst && word.Before != "-" && word.Text.Length > 3).ToList();
        return 3 * within.Count(word => char.IsUpper(word.Text[0])) >= 2 * within.Count;
    }

    private static bool IsInCapitals(string name) => name == name.ToUpperInvariant() && ThreeLetters().IsMatch(name);

    private static bool IsShouted(string word) => word == word.ToUpperInvariant() && word.Count(char.IsLetter) > 3;

    private static string Plain(string word) => word.ToLowerInvariant().Replace('’', '\'');

    private static string Capitalised(string word) => char.ToUpperInvariant(word[0]) + word[1..];

    private static HashSet<string> Words(string words) => new(words.Split(' '), StringComparer.Ordinal);

    /// <param name="Text">The word.</param>
    /// <param name="Start">Where in the name it begins.</param>
    /// <param name="Before">What stands between it and the word before.</param>
    /// <param name="IsFirst">It begins a phrase.</param>
    /// <param name="IsLoud">It is part of a phrase in capitals.</param>
    private sealed record Word(string Text, int Start, string Before, bool IsFirst, bool IsLoud = false);

    /// <summary>How often each word is written in each way.</summary>
    private sealed class Vocabulary
    {
        private readonly Dictionary<(string Word, bool IsFirst), Dictionary<string, int>> seen = [];

        public void Add(Word word)
        {
            var (key, written) = ((Plain(word.Text), word.IsFirst), word.Text.Replace('’', '\''));
            if (!seen.TryGetValue(key, out var ways)) seen.Add(key, ways = new(StringComparer.Ordinal));
            ways[written] = ways.GetValueOrDefault(written) + 1;
        }

        /// <summary>The word as most write it in this place, or else in the other. Null when nobody has it.</summary>
        public string? Usual(string word, bool isFirst)
        {
            foreach (var place in (bool[])[isFirst, !isFirst])
            {
                if (!seen.TryGetValue((word, place), out var ways)) continue;
                var quiet = ways.Where(way => !IsShouted(way.Key)).ToList();
                var loud = ways.Where(way => IsShouted(way.Key)).Select(way => way.Value).DefaultIfEmpty().Max();
                if (loud > 0 && (quiet.Count == 0 || (loud >= EnoughForAnAbbreviation && loud > quiet.Sum(way => way.Value)))) return word.ToUpperInvariant();
                // Among equals the first by the alphabet, so that every run gives the same name.
                var most = quiet.OrderByDescending(way => way.Value).ThenBy(way => way.Key, StringComparer.Ordinal).First().Key;
                return isFirst ? Capitalised(most) : most;
            }
            return null;
        }
    }

    [GeneratedRegex(@"[\p{L}\p{N}]+(?:['’][\p{L}\p{N}]+)*", RegexOptions.CultureInvariant)] private static partial Regex WordPattern();
    [GeneratedRegex(@"[:(/!?.""“–—]|- ", RegexOptions.CultureInvariant)] private static partial Regex PhraseStart();
    [GeneratedRegex(@"\A(?:[0-9]+x)?[0-9]+(?:ML|CM|MM)\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] private static partial Regex Measure();
    [GeneratedRegex(@"\A(D|L|DELL|ALL|NELL|SULL|QU)(['’])([\p{L}\p{N}]+)\z", RegexOptions.CultureInvariant)] private static partial Regex Elision();
    [GeneratedRegex(@"\(([\p{L}\p{N}]+?)(?:_|\)+)?\z", RegexOptions.CultureInvariant)] private static partial Regex LastBracket();
    [GeneratedRegex(@"\p{L}{3}", RegexOptions.CultureInvariant)] private static partial Regex ThreeLetters();
}
