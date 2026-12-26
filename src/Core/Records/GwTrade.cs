using System.Text.Json;

namespace WarHub.Catalog.Core;

/// <summary>
/// One dated line of Games Workshop's registers of new, deleted and changed codes:
/// <c>evidence/products/mfr-gw-trade/register.jsonl</c>. Lines are only ever added.
/// </summary>
public sealed record RegisterEvent
{
    public string? CaseGtin { get; init; }
    public required DateOnly Date { get; init; }
    public string? Description { get; init; }
    public string? Ean { get; init; }
    public required RegisterEventKind Event { get; init; }
    public string? Module { get; init; }
    public string? OldCaseGtin { get; init; }
    public string? OldEan { get; init; }
    public string? OldPackCode { get; init; }
    public string? OldSsc { get; init; }
    public string? OldUnitCode { get; init; }
    public string? PackCode { get; init; }
    public string? PackSuffix { get; init; }
    public string? Ssc { get; init; }
    public required string UnitCode { get; init; }
    public required string Workbook { get; init; }
}

/// <summary>A change of code of which only one side is in the file is a <c>RecodeFrom</c> or a <c>RecodeTo</c>.</summary>
public enum RegisterEventKind { Insert, Delete, Recode, RecodeFrom, RecodeTo }

/// <summary>An entry of the hint <c>supersedes</c> of a trade row: a code that the row's own took the place of.</summary>
public sealed record OldCode(string ProductCode, string? Ean = null, string? Ssc = null, DateOnly? ChangedOn = null);

/// <summary>What became of one listed trade file: an entry of <c>evidence/products/mfr-gw-trade/inventory.yaml</c>.</summary>
public sealed record InventoryLine
{
    /// <summary>How the reason of an <see cref="FileFate.Error"/> begins that the next run may not have.</summary>
    public const string NotDownloaded = "download failed: ";

    public required string FileName { get; init; }
    /// <summary>Only when it is not the file's name.</summary>
    public string? Title { get; init; }
    public required string FileUrl { get; init; }
    public required DateOnly Date { get; init; }
    public required FileFate Status { get; init; }
    public string? Reason { get; init; }
    /// <summary>By title.</summary>
    public IReadOnlyDictionary<string, SheetFate>? Sheets { get; init; }
}

public enum FileFate { Parsed, Unrecognised, Duplicate, Error }

public sealed record SheetFate(string Kind, string State, IReadOnlyList<string>? Header = null);

/// <summary>One row of the permitted columns of a trade file: a line of <c>snapshots/mfr-gw-trade/sheets.jsonl</c>.</summary>
public sealed record ExtractLine
{
    /// <summary>By column: text or number.</summary>
    public required IReadOnlyDictionary<string, JsonElement> Row { get; init; }
    public required string Sheet { get; init; }
    public required string Workbook { get; init; }
}
