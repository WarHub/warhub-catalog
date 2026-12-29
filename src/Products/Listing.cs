using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>A row on its way into the product catalog: what the source says, and beside it what we make of it.</summary>
public sealed partial record Listing
{
    /// <summary>As stored, short of what a copy or a damaged item states and that is not its own.</summary>
    public required Observation Stated { get; init; }
    public required Source Source { get; init; }
    /// <summary>The product's name, without the shop's remarks.</summary>
    public required string Name { get; init; }
    public string? Maker { get; init; }
    /// <summary>In the form that <see cref="Core.Barcode.Canonical"/> gives; a rejected one is none.</summary>
    public string? Barcode { get; init; }
    /// <summary>The maker's code, which brings the rows of one product together.</summary>
    public string? Code { get; init; }
    /// <summary>The code that the row itself shows. That of a person stands here only where the row shows none, or a part of it.</summary>
    public string? FiledCode { get; init; }
    /// <summary>Another code of the same product.</summary>
    public string? OtherCode { get; init; }
    /// <summary>The shop wrote into the name that the product is discontinued.</summary>
    public bool SaysDiscontinued { get; init; }
    /// <summary>For what an import or a person read elsewhere: the sources that read the same site.</summary>
    public IReadOnlyList<Source> ReadAt { get; init; } = [];
    /// <summary>The maker's own shop shows it, today or on the day of an old copy, so its price is the maker's.</summary>
    public bool IsAtMaker => Source.IsMakersOwn(Maker) || ReadAt.Any(site => site.IsMakersOwn(Maker));
    /// <summary>A promotion's copy of another listing of the shop.</summary>
    public bool GiftCopy { get; init; }

    /// <summary>The code as part of an id, <c>&lt;maker&gt;/&lt;code&gt;</c>, because two makers may use the same number.</summary>
    public string? CodeId => Code is null ? null : $"{Maker}/{Code}";
    /// <summary>The page of the shop. Where <c>sku</c> numbers the pages, rows with one number are one page whose address changed.</summary>
    public string Page => Source.SkuIsListingId && Stated.Sku is { Length: > 0 } number ? $"{Source.Id}#{number}" : Stated.Key;
    /// <summary>The day of the copy that an archive holds.</summary>
    public DateOnly? CopiedOn => (Stated.Hints["archiveTimestamp"].Text ?? (InArchive().Match(Stated.Url ?? "") is { Success: true } copy ? copy.Groups[1].Value : null)) is { } moment
        ? DateOnly.ParseExact(moment[..8], "yyyyMMdd", CultureInfo.InvariantCulture) : null;
    /// <summary>The last day on which the shop is known to have shown it.</summary>
    public DateOnly LastShown => CopiedOn ?? Stated.LastSeen;
    /// <summary>Who says it. The kinds stand in the order in which they are believed.</summary>
    public SourceKind Speaker => Source.SpeaksAs(Maker);

    [GeneratedRegex(@"\Ahttps?://web\.archive\.org/web/([0-9]{8})", RegexOptions.CultureInvariant)] private static partial Regex InArchive();
}

/// <summary>A product and the rows about it, the most believed first.</summary>
public sealed record Entity(string Id, IReadOnlyList<Listing> Members);
