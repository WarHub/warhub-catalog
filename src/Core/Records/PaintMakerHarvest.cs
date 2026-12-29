using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace WarHub.Catalog.Core;

/// <summary>
/// How the shops and lists of a brand are read into its harvest: the key <c>harvest</c> of a <see cref="PaintMaker"/>. What
/// needs a program, such as how a title becomes a name, is in <c>src/Paints/Harvest/Makers</c>.
/// </summary>
public sealed record PaintMakerHarvest
{
    /// <summary>Nobody but the maker names these paints: the archive has them from this harvest alone, so each stays an addition.</summary>
    public bool IsOnlySource { get; init; }
    /// <summary>The ranges of which that is true, where it is not true of the whole brand.</summary>
    public IReadOnlyList<string> OnlySourceOf { get; init; } = [];
    /// <summary>The maker's own shop, when a pattern is all it takes to read its titles.</summary>
    public MakerShop? Shop { get; init; }
    /// <summary>The ranges a row of a shop can belong to. The first that fits counts.</summary>
    public IReadOnlyList<ShopRange> Ranges { get; init; } = [];
    /// <summary>By code, what we know better than the page of a paint.</summary>
    public IReadOnlyDictionary<string, KnownPaint> Paints { get; init; } = ReadOnlyDictionary<string, KnownPaint>.Empty;
    /// <summary>Codes of metallic paints whose page does not say so.</summary>
    public IReadOnlyList<string> Metallics { get; init; } = [];
    /// <summary>By the code that a shop misprints, the right one.</summary>
    public IReadOnlyDictionary<string, string> Codes { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    /// <summary>Words that a title in capitals does not hide: they are written so.</summary>
    public IReadOnlyList<string> Words { get; init; } = [];
    /// <summary>By the word that a title misprints, the right one.</summary>
    public IReadOnlyDictionary<string, string> Misspelt { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    public BarcodeRule? Barcodes { get; init; }
}

/// <summary>
/// How the titles of a maker's shop are read. The number of the shop is the maker's code, unless the title says it or the
/// source has <see cref="Source.SkuIsListingId"/>.
/// </summary>
public sealed record MakerShop : IJsonOnDeserialized
{
    public required string Source { get; init; }
    /// <summary>
    /// A pattern for the whole title of a paint, in capitals or not. Its group <c>name</c> is the name, <c>code</c> the code,
    /// <c>range</c> counts as a shelf, and where <c>ended</c> fits, the maker says that it makes the paint no more. A title that
    /// does not fit is no paint. Left out: the title is the name.
    /// </summary>
    public string? Titles { get; init; }
    /// <summary>The titles are written in capitals, and the names are not.</summary>
    public bool Capitals { get; init; }
    /// <summary>A pattern for something in the file name of the picture, where only that tells the code: its group <c>code</c>.</summary>
    public string? Pictures { get; init; }
    /// <summary>What the maker prints before the code that the picture tells.</summary>
    public string CodeBegins { get; init; } = "";
    /// <summary>By what the shop says of the finish, in the hint <c>finish</c>, our word for it.</summary>
    public IReadOnlyDictionary<string, string> Finishes { get; init; } = ReadOnlyDictionary<string, string>.Empty;

    void IJsonOnDeserialized.OnDeserialized()
    {
        DataPattern.Check(Titles);
        DataPattern.Check(Pictures);
    }
}

/// <summary>A range, by the signs that a row of it carries: all that are given must fit. Without any it takes every row.</summary>
public sealed record ShopRange : IJsonOnDeserialized
{
    public required string Set { get; init; }
    /// <summary>One of these is among the shelves that the row stands on.</summary>
    public IReadOnlyList<string> Shelves { get; init; } = [];
    /// <summary>All of these are among the tags of the row.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];
    /// <summary>A pattern for the whole code.</summary>
    public string? Codes { get; init; }
    /// <summary>A pattern that the title has somewhere, in capitals or not.</summary>
    public string? Titles { get; init; }
    /// <summary>What a pot of this range holds, unless its page says otherwise.</summary>
    public int? VolumeMl { get; init; }
    public Container? Container { get; init; }
    public string? Type { get; init; }
    public string? Finish { get; init; }
    public bool? Metallic { get; init; }
    /// <summary>False: the pictures of these pages are lost.</summary>
    public bool Picture { get; init; } = true;
    /// <summary>By the name in small letters that a shop prints, the name of the paint.</summary>
    public IReadOnlyDictionary<string, string> Names { get; init; } = ReadOnlyDictionary<string, string>.Empty;
    /// <summary>How a name that is not among <see cref="Names"/> is written where the shop leaves the range out of it: <c>Metallic {name}</c>.</summary>
    public string NamedAs { get; init; } = "{name}";

    void IJsonOnDeserialized.OnDeserialized()
    {
        DataPattern.Check(Codes);
        DataPattern.Check(Titles);
    }
}

/// <summary>One paint whose page is wrong, silent or not to be read by a rule. With a name and a set it is not read at all.</summary>
public sealed record KnownPaint
{
    public string? Name { get; init; }
    public string? Set { get; init; }
    /// <summary>The maker's code, where the shop has another number.</summary>
    public string? Code { get; init; }
    public int? VolumeMl { get; init; }
    public Container? Container { get; init; }
    public string? Finish { get; init; }
    /// <summary>False: the page shows another paint, or its picture is lost.</summary>
    public bool Picture { get; init; } = true;
    /// <summary>False: the page prints the barcode of another paint.</summary>
    public bool Barcode { get; init; } = true;
    /// <summary>Where the paint is found when no list of the shop has it.</summary>
    public string? Url { get; init; }
    /// <summary>Whose page that is.</summary>
    public string? Source { get; init; }
}

/// <summary>Where the barcodes of a brand come from when its own shop states none.</summary>
public sealed record BarcodeRule : IJsonOnDeserialized
{
    /// <summary>The products of the brand's maker: the join has judged their barcodes.</summary>
    public bool OfProducts { get; init; }
    /// <summary>A pattern for a shop's article, whole; its group is the maker's code. Another article is another brand's.</summary>
    public string? Article { get; init; }
    /// <summary>
    /// A pattern for a paint's name, whole; its group is what shops call it. A row without a code of the maker is of the paint
    /// with its name, if that is sold and no other was ever called so.
    /// </summary>
    public string? Named { get; init; }
    /// <summary>A pattern for the first digits that the maker's barcodes have. Not needed beside <see cref="PaintMaker.BarcodeBlock"/>.</summary>
    public string? Begin { get; init; }
    /// <summary>The brand whose shops' file is read, where it is not the brand's own.</summary>
    public string? StoresOf { get; init; }

    void IJsonOnDeserialized.OnDeserialized()
    {
        DataPattern.Check(Article);
        DataPattern.Check(Named);
        DataPattern.Check(Begin);
    }
}
