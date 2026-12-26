using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using WarHub.Catalog.Acquire;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli.DataRules;

/// <summary>Whether the next run can read the sources. It would tell too, but only at night, and it would read nothing.</summary>
public static partial class SourceRules
{
    private const string Workflow = ".github/workflows/catalog-acquire.yml";

    public static IEnumerable<Problem> CanBeRead(DataFolder data)
    {
        foreach (var source in data.Sources.Values.Where(source => source.Strategy != "none"))
        {
            // Without a group a person has it read, and says how many pages.
            var faults = FaultsOf(() => Errands.For(data.Sources, [source.Id], weekly: false, budget: source.Schedule.Group is null ? 1 : null));
            foreach (var fault in faults) yield return fault;
            if (source.Scope["manufacturer"] is JsonValue maker && maker.TryGetValue(out string? name) && data.Taxonomy.MakerOfVendor(name) is null)
                yield return new($"data/{DataFolder.SourceFile(source.Id)}", null, $"scope.manufacturer: no maker is called '{name}'");
        }
    }

    /// <summary>Each group is a job of the workflow, and what no job reads is never read again.</summary>
    public static IEnumerable<Problem> HaveAJob(DataFolder data)
    {
        var path = Path.Combine(data.Root, "..", Workflow);
        if (!File.Exists(path)) return []; // a data/ outside of the repository
        var jobs = Yaml.Parse<JsonObject>(File.ReadAllText(path), Workflow)["jobs"]?["acquire"]?["strategy"]?["matrix"]?["group"] as JsonArray;
        if (jobs is null) return [new(Workflow, null, "jobs.acquire.strategy.matrix.group is missing, the list of the groups that are read")];
        var read = jobs.Select(job => job!.ToString()).ToHashSet(StringComparer.Ordinal);
        return
        [
            .. data.Sources.Values.Where(source => source.Schedule.Group is { } group && !read.Contains(group))
                .Select(source => new Problem($"data/{DataFolder.SourceFile(source.Id)}", null, $"its group '{source.Schedule.Group}' is no job of {Workflow}")),
            .. read.Where(group => FaultsOf(() => Errands.InGroup(data.Sources, group, weekly: true, [])).Any()).Select(group => new Problem(Workflow, null, $"no source is in the group '{group}'")),
        ];
    }

    /// <summary>
    /// Games Workshop changes its trade files as it likes. A sheet with barcodes that no kind of sheet fits costs their
    /// evidence without a sound, because the rows of the other files are still enough.
    /// </summary>
    public static IEnumerable<Problem> HaveNoUnreadBarcodes(DataFolder data)
    {
        foreach (var file in data.GwInventory)
        {
            if (file is { Status: FileFate.Error, Reason: { } reason } && !reason.StartsWith(InventoryLine.NotDownloaded, StringComparison.Ordinal)) yield return Fault(reason);
            foreach (var (title, sheet) in file.Sheets ?? ReadOnlyDictionary<string, SheetFate>.Empty)
                if (sheet.Header?.FirstOrDefault(cell => BarcodeColumn().IsMatch(cell)) is { } column)
                    yield return Fault($"nothing reads the sheet '{title}', which has the column '{column}'. It needs a kind in src/Acquire/GamesWorkshop/SheetKind.cs");

            Problem Fault(string message) => new($"data/{DataFolder.EvidenceFile("mfr-gw-trade", "inventory.yaml")}", null, $"{file.FileName}: {message}");
        }
    }

    [GeneratedRegex(@"\b(?:barcode|ean|gtin)s?\b|\u6761\u7801|\u6761\u5F62\u7801", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)] // also in Chinese
    private static partial Regex BarcodeColumn();

    private static IReadOnlyList<Problem> FaultsOf(Func<object> ask)
    {
        try
        {
            ask();
            return [];
        }
        catch (DataException fault)
        {
            return fault.Problems;
        }
    }
}
