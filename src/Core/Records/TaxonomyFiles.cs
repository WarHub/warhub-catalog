using System.Collections.ObjectModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary><c>catalog/taxonomy/manufacturers.yaml</c>.</summary>
public sealed record MakersFile(IReadOnlyList<Maker> Manufacturers);

public sealed record Maker : IJsonOnDeserialized
{
    public required string Slug { get; init; }
    public required string Name { get; init; }
    /// <summary>What a whole code looks like. A named group in it is the code, and the rest is not.</summary>
    public string? CodePattern { get; init; }
    /// <summary>What shops write before a code.</summary>
    public IReadOnlyList<string> CodeStrip { get; init; } = [];
    public IReadOnlyList<CodeRewrite> CodeRewrite { get; init; } = [];
    /// <summary>The code of a pack of several; group 1 is the code of one.</summary>
    public string? PackCode { get; init; }
    /// <summary>A second, shorter number that the maker prints.</summary>
    public string? ShortCode { get; init; }
    public IReadOnlyList<string> Gs1Prefixes { get; init; } = [];
    /// <summary>The barcodes that the maker gives out in rising order.</summary>
    public string? BarcodesRise { get; init; }
    /// <summary>By the first digits of a code, which edition it is. The digits after them are the same for all editions of a product.</summary>
    public IReadOnlyDictionary<string, Edition> Editions { get; init; } = ReadOnlyDictionary<string, Edition>.Empty;
    /// <summary>A pattern for the codes of which that is not true: each edition was numbered by itself.</summary>
    public string? NumberedApart { get; init; }
    /// <summary>Other names under which shops list it.</summary>
    public required IReadOnlyList<string> VendorNames { get; init; }

    void IJsonOnDeserialized.OnDeserialized()
    {
        foreach (var pattern in (string?[])[CodePattern, PackCode, ShortCode, BarcodesRise, NumberedApart]) DataPattern.Check(pattern);
        foreach (var rewrite in CodeRewrite) DataPattern.Check(rewrite.Match, rewrite.Replace);
    }
}

/// <summary>One edition of a maker's products.</summary>
/// <param name="Language">Null: it is for more than one, or needs none.</param>
/// <param name="Of">The first digits of the edition that it is a variant of.</param>
public sealed record Edition(string? Language = null, string? Of = null);

/// <summary>One way to write a code that means another.</summary>
public sealed record CodeRewrite(string Match, string Replace, string Reason);

/// <summary><c>catalog/taxonomy/game-systems.yaml</c>.</summary>
public sealed record GamesFile(IReadOnlyList<Game> GameSystems);

/// <summary>A game has a setting, or belongs to none, or stands for all games without a word of their own.</summary>
public sealed record Game(string Slug, string Label, string? Setting = null, bool Settingless = false, bool CatchAll = false) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized()
    {
        if ((Setting is null ? 0 : 1) + (Settingless ? 1 : 0) + (CatchAll ? 1 : 0) != 1)
            throw new JsonException($"{Slug} needs exactly one of setting, settingless and catchAll");
    }
}

/// <summary>A word of a register, and how it is published.</summary>
public sealed record Term(string Slug, string Label);

/// <summary><c>catalog/taxonomy/settings.yaml</c>.</summary>
public sealed record SettingsFile(IReadOnlyList<Term> Settings);

/// <summary><c>catalog/taxonomy/languages.yaml</c>.</summary>
public sealed record LanguagesFile(IReadOnlyList<Language> Languages);

/// <param name="Slug">The two letters of ISO 639-1.</param>
/// <param name="Words">What makers and shops call it in a product's name.</param>
public sealed record Language(string Slug, string Label, IReadOnlyList<string> Words);

/// <summary><c>catalog/taxonomy/factions.yaml</c>.</summary>
public sealed record FactionsFile(IReadOnlyList<Term> Factions);

/// <summary><c>catalog/taxonomy/categories.yaml</c>: the words for what a product is, how it is packed and what a supply is for.</summary>
public sealed record CategoriesFile
{
    public required int SchemaVersion { get; init; }
    public required IReadOnlyList<Word> Categories { get; init; }
    public required IReadOnlyList<Word> Packaging { get; init; }
    public required IReadOnlyList<Word> Roles { get; init; }
}

public sealed record Word
{
    public required string Slug { get; init; }
    public required string Label { get; init; }
    public required string Status { get; init; }
    [JsonPropertyName("frozen-reason")]
    public string? FrozenReason { get; init; }
    /// <summary>For an old word, the one that means the same.</summary>
    public string? MapsTo { get; init; }
    public required string Definition { get; init; }
    public string? Boundary { get; init; }
    public string? Measured { get; init; }
}

/// <summary><c>catalog/taxonomy/category-lexicon.yaml</c>: what a name alone says, by the first entry that fits.</summary>
public sealed record Lexicon(string Reason, IReadOnlyList<LexiconEntry> Entries);

public sealed record LexiconEntry : IJsonOnDeserialized
{
    public required string NameMatches { get; init; }
    public string? Category { get; init; }
    public Role? Role { get; init; }
    public required string Measured { get; init; }

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (Category is null && Role is null) throw new JsonException("an entry decides a category or a role");
        DataPattern.Check(NameMatches);
    }
}

/// <summary><c>catalog/mappings/&lt;source&gt;.yaml</c>: a site's own words for games, armies, kinds, materials and scales, and ours.</summary>
public sealed record Mapping
{
    public IReadOnlyDictionary<string, string> GameSystem { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    public IReadOnlyDictionary<string, string> Faction { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    public IReadOnlyDictionary<string, string> Category { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    /// <summary>By a tag, a shelf or any other hint of the site, what the models on it are made of.</summary>
    public IReadOnlyDictionary<string, Material> Material { get; init; } = ReadOnlyDictionary<string, Material>.Empty;
    /// <summary>By the same, their scale: <c>28mm</c> or <c>1:72</c>.</summary>
    public IReadOnlyDictionary<string, string> Scale { get; init; } = ReadOnlyDictionary<string, string>.Empty;
}

/// <summary><c>catalog/taxonomy/armies/&lt;maker&gt;.yaml</c>: which army is part of which, and where sources file them.</summary>
public sealed record ArmiesFile : IJsonOnDeserialized
{
    public required string Manufacturer { get; init; }
    public required ArmyTree Tree { get; init; }
    /// <summary>By source, how its shelves name an army.</summary>
    public required IReadOnlyDictionary<string, ArmyShelves> Sources { get; init; }
    public required ArmyCodes Codes { get; init; }

    void IJsonOnDeserialized.OnDeserialized()
    {
        var onShelves = Sources.Values.SelectMany(shelves => shelves.As.Values.Concat(shelves.Under.Values.SelectMany(shelf => shelf.Armies)));
        if (onShelves.Concat(Codes.Games.SelectMany(game => game.Armies.Values)).Except(Tree.Slugs, StringComparer.Ordinal).FirstOrDefault() is { } unknown) throw new JsonException($"the tree has no '{unknown}'");
    }
}

/// <summary>An army may stand in several places of the tree. Its parts are a map, a plain list, or nothing.</summary>
[JsonConverter(typeof(Converter))]
public sealed record ArmyTree(IReadOnlyList<(string Slug, ArmyTree Parts)> Armies)
{
    /// <summary>All armies in it, at every depth.</summary>
    public IEnumerable<string> Slugs => Armies.SelectMany(army => army.Parts.Slugs.Prepend(army.Slug));

    private sealed class Converter : JsonConverter<ArmyTree>
    {
        public override bool HandleNull => true;

        public override ArmyTree Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var armies = new List<(string, ArmyTree)>();
            if (reader.TokenType == JsonTokenType.StartArray)
                armies.AddRange(Json.Part<IReadOnlySet<string>>(ref reader).Select(slug => (slug, new ArmyTree([]))));
            else if (reader.TokenType == JsonTokenType.StartObject)
            {
                var keys = new Json.Keys(ref reader);
                while (keys.Next(ref reader) is { } slug) armies.Add((slug, Json.Part<ArmyTree>(ref reader, slug)));
            }
            else if (reader.TokenType != JsonTokenType.Null)
                throw new JsonException("is no map, no list and not empty");
            return new(armies);
        }

        public override void Write(Utf8JsonWriter writer, ArmyTree value, JsonSerializerOptions options) => throw new NotSupportedException("people write this file");
    }
}

/// <summary>A shelf is read from the longest beginning that the file names.</summary>
public sealed record ArmyShelves
{
    public required string Hint { get; init; }
    public required string Separator { get; init; }
    /// <summary>By shelf, the armies whose parts the next word names.</summary>
    public IReadOnlyDictionary<string, ShelfArmies> Under { get; init; } = ReadOnlyDictionary<string, ShelfArmies>.Empty;
    /// <summary>By shelf, the army it is.</summary>
    public IReadOnlyDictionary<string, string> As { get; init; } = ReadOnlyDictionary<string, string>.Empty;
}

/// <summary>
/// The armies on a shelf. Written as one text, the shelf is that army's, and what stands on it belongs to it; written as a
/// list, even of one, it only says where to look.
/// </summary>
[JsonConverter(typeof(Converter))]
public sealed record ShelfArmies(IReadOnlyList<string> Armies, bool IsTheArmys)
{
    private sealed class Converter : JsonConverter<ShelfArmies>
    {
        public override ShelfArmies Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.String ? new([reader.GetString()!], true) : new(Json.Part<List<string>>(ref reader), false);

        public override void Write(Utf8JsonWriter writer, ShelfArmies value, JsonSerializerOptions options) => throw new NotSupportedException("people write this file");
    }
}

/// <summary>What the digits of a code say. <paramref name="Range"/> finds them.</summary>
/// <param name="Games">The first that has the digits and one of the product's games decides.</param>
public sealed record ArmyCodes(string Range, IReadOnlyList<GameCodes> Games) : IJsonOnDeserialized
{
    void IJsonOnDeserialized.OnDeserialized() => DataPattern.Check(Range);
}

/// <summary>The armies of some games by their digits. The same number was the Wood Elves in one game and is another army in the next.</summary>
public sealed record GameCodes(IReadOnlyList<string> Of, IReadOnlyDictionary<string, string> Armies);
