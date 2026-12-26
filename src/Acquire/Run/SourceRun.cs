using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>Reads one source as it is today. What it returns is stored only when the source's contract holds.</summary>
public delegate Task<Sweep> ReadSource(SourceRun run, CancellationToken stop);

/// <summary>A way to read sources.</summary>
/// <param name="Strategy">What a descriptor calls it.</param>
/// <param name="Extractor">What its rows are marked with.</param>
/// <param name="Scope">The record of its settings.</param>
/// <param name="Queue">Whether, with the settings of a source, it reads pages one by one: more than a run has time for, so it needs a budget.</param>
/// <param name="Browser">The site answers only a real browser.</param>
public sealed record Reader(string Strategy, string Extractor, Type Scope, ReadSource Read, Func<object, bool>? Queue = null, bool Browser = false);

/// <summary>What a reader is given.</summary>
public sealed class SourceRun(Source source, SiteClient site, DataFolder data, DateOnly today)
{
    public Source Source { get; } = source;
    public SiteClient Site { get; } = site;
    public DataFolder Data { get; } = data;
    public DateOnly Today { get; } = today;
    /// <summary>How many pages it may read from its queue.</summary>
    public int? Budget { get; init; }
    /// <summary>The files are the committed ones, so there is nothing new to say about them.</summary>
    public bool FromSnapshot { get; init; }

    public T Scope<T>() where T : class => (T)Source.ScopeAs(typeof(T));

    /// <summary>The maker a descriptor names in its settings. A shop's vendors are looked up without a fault: it may sell what we do not list.</summary>
    public string Maker(string name) => Data.Taxonomy.MakerOfVendor(name)
        ?? throw new DataException($"data/{DataFolder.SourceFile(Source.Id)}", null, $"scope.manufacturer: no maker is called '{name}'");

    /// <summary>What the reader noted last time; empty on a first run.</summary>
    public T Cursor<T>() => Data.Cursor<T>(Source.Id);
}

/// <summary>One item as the site has it now. The runner adds the dates, and the key <c>&lt;source&gt;:&lt;Id&gt;</c>.</summary>
public sealed record Row(string Id, string Name)
{
    public string? Url { get; init; }
    public string? Manufacturer { get; init; }
    public string? Sku { get; init; }
    public string? Ean { get; init; }
    public string? ImageUrl { get; init; }
    public string? Availability { get; init; }
    /// <summary>Where it is not the reader's own.</summary>
    public string? Extractor { get; init; }
    public Prices Prices { get; init; }
    public bool Archived { get; init; }
    public Hints Hints { get; init; } = new();

    /// <summary>The words of <see cref="Availability"/>. Null when the site does not say.</summary>
    public static string? Stock(bool? isThere) => isThere switch { true => "in_stock", false => "out_of_stock", null => null };
}

/// <summary>What one reading brought.</summary>
/// <param name="Full">Every page of the listing was read, so an item that is not among them is missing.</param>
public sealed record Sweep(IReadOnlyList<Row> Rows, bool Full)
{
    /// <summary>What to know next time, in a record of the reader's own. It is saved last.</summary>
    public object? Cursor { get; init; }
    /// <summary>Ids that are on sale and have no row this time. They are not missing.</summary>
    public IReadOnlySet<string>? Listed { get; init; }
    /// <summary>By id, the archived copy that showed no product. A stored row that was read from that copy goes.</summary>
    public IReadOnlyDictionary<string, string>? Misread { get; init; }
    /// <summary>
    /// By name, the whole text of each further file beside the rows, as it shall stand from now on. A file that is not named
    /// is not touched. So a reader that learns new lines adds them to the old ones itself.
    /// </summary>
    public IReadOnlyDictionary<string, string>? SideFiles { get; init; }
    /// <summary>What to tell people about the reading.</summary>
    public IReadOnlyDictionary<string, int>? Counts { get; init; }
}
