using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;

namespace WarHub.Catalog.Core;

/// <summary>
/// The folder <c>data/</c>. Each kind of file is read once, when it is first asked for, its files side by side, and all
/// their faults are told together. A single file that is missing is a fault, and so are missing sources, products or a
/// taxonomy; any other file per source, maker or brand, or the folder of them, may be missing: there is nothing then.
/// </summary>
public sealed class DataFolder(string root)
{
    public const string MakersFile = "catalog/taxonomy/manufacturers.yaml";
    public const string WordsFile = "catalog/taxonomy/categories.yaml";
    public const string GamesFile = "catalog/taxonomy/game-systems.yaml";
    public const string MatchesFile = "catalog/matches.yaml";
    public const string ProductOverridesFile = "catalog/overrides.yaml";
    public const string SetContentsFile = "catalog/set-contents.yaml";
    public const string ProductsFolder = "catalog/products";
    public const string BrandsFolder = "paints/brands";
    public const string RostersFolder = "paints/rosters";
    public const string HarvestFolder = "paints/harvest";
    public const string SwatchesFolder = "paints/swatches";
    public const string StoresFolder = "paints/stores";
    public const string PagesFolder = "paints/pages";
    public const string ConfirmedBarcodesFile = "paints/confirmed-barcodes.yaml";
    public const string SwatchReviewFolder = "review/swatches";
    public const string PaintLivenessFile = "state/paint-liveness.yaml";
    public const string SourceHealthFile = "state/source-health.yaml";
    public const string HealthReportFile = "review/acquisition-health.md";
    public const string ConflictsFile = "review/conflicts.yaml";
    public const string RehomedFile = "review/rehomed.yaml";
    public const string CategorizeReportFile = "review/categorize.yaml";
    public const string ProposalsFile = "review/supersession-proposals.yaml";

    /// <summary>The snapshot of the upstream lists, which only its refresh writes.</summary>
    public const string ArcturusFolder = "paints/arcturus";

    /// <summary>One folder for each source that was ever read.</summary>
    public const string EvidenceFolder = "evidence/products";

    /// <summary>In the folder of a source, its rows.</summary>
    public const string Observations = "observations.jsonl";

    private const string BrandOrderFile = "paints/brand-order.yaml", GwTrade = "mfr-gw-trade";

    private readonly ConcurrentDictionary<string, (EvidenceHead? Head, IReadOnlyList<Observation> Rows)> evidence = new(StringComparer.Ordinal);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public string Root { get; } = root;

    /// <summary>By id, which is the name of the file.</summary>
    public IReadOnlyDictionary<string, Source> Sources => field ??= LoadSources();

    public Taxonomy Taxonomy => field ??= LoadTaxonomy();

    /// <summary>The rows of one source, by key. None when it was never read.</summary>
    public IReadOnlyList<Observation> Evidence(string source) => EvidenceOf(source).Rows;

    /// <summary>What the last reading of a source was. Null when it was never read.</summary>
    public EvidenceHead? LastReading(string source) => EvidenceOf(source).Head;

    /// <summary>By source, for every source that has rows, its rows.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<Observation>> AllEvidence =>
        field ??= SideBySide(Directory.Exists(Full(EvidenceFolder)) ? Directory.GetDirectories(Full(EvidenceFolder)).Select(folder => Path.GetFileName(folder)) : [], Evidence);

    /// <summary>What the reader of a source noted for its next reading. Empty before the first.</summary>
    public T Cursor<T>(string source) => Json.As<T>(CursorFile(source), Name(EvidencePath(source, "cursor.yaml")), Json.Notes);

    /// <summary>In the order of the makers' files, and of the ids within a maker.</summary>
    public IReadOnlyList<Product> Products => field ??= LoadProducts();

    /// <summary>In the order of <see cref="BrandOrder"/>.</summary>
    public IReadOnlyList<BrandFile> Brands => field ??= LoadBrands();

    /// <summary>The slugs of the brands in the order that decides between paints of equal distance. Without the file, their own order.</summary>
    public IReadOnlyList<string> BrandOrder => field ??= ReadOr(BrandOrderFile, Read<IReadOnlyList<string>>, NamesIn(BrandsFolder, "*.yaml"));

    /// <summary>By brand, what people know of its maker and its ranges.</summary>
    public IReadOnlyDictionary<string, PaintMaker> PaintMakers => field ??= Folder<PaintMaker>("paints/makers");

    /// <summary>The colour lists of the project miniature-paints that the paint build uses, by the name of the file without its ending.</summary>
    public IReadOnlyDictionary<string, string> Arcturus =>
        field ??= SideBySide(NamesIn(ArcturusFolder, "*.md"), name => Text($"{ArcturusFolder}/{name}.md"));

    public IReadOnlyDictionary<string, RosterFile> Rosters => field ??= Folder<RosterFile>(RostersFolder);

    public IReadOnlyDictionary<string, HarvestFile> Harvests => field ??= UnderSlug<HarvestFile>(HarvestFolder);

    public IReadOnlyDictionary<string, SwatchFile> Swatches => field ??= UnderSlug<SwatchFile>(SwatchesFolder);

    public IReadOnlyDictionary<string, StoreFile> Stores => field ??= UnderSlug<StoreFile>(StoresFolder);

    public IReadOnlyList<BarcodePage> ConfirmedBarcodes => field ??= ReadOr(ConfirmedBarcodesFile, Read<IReadOnlyList<BarcodePage>>, []);

    /// <summary>By brand, the shops whose pages were found one by one.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<PageShop>> PaintPages => field ??= UnderSlug<IReadOnlyList<PageShop>>(PagesFolder);

    public IReadOnlyDictionary<string, MakerList> MakerLists => field ??= UnderSlug<MakerList>("paints/lists");

    public Matches Matches => field ??= Read<Matches>(MatchesFile);

    public ProductOverrides ProductOverrides => field ??= Read<ProductOverrides>(ProductOverridesFile);

    /// <summary>By the id of a boxed set, what a person read on it. Nothing in it: what the sources list is wrong.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<BoxItem>> SetContents => field ??= Read<IReadOnlyDictionary<string, IReadOnlyList<BoxItem>>>(SetContentsFile);

    public SetRefs SetRefs => field ??= Read<SetRefs>("catalog/set-refs.yaml");

    public RetainedEans RetainedEans => field ??= Read<RetainedEans>("catalog/retained-eans.yaml");

    public WithdrawnEans WithdrawnEans => field ??= Read<WithdrawnEans>("catalog/withdrawn-eans.yaml");

    /// <summary>By product id.</summary>
    public IReadOnlyDictionary<string, Classification> Classifications => field ??= Read<IReadOnlyDictionary<string, Classification>>("catalog/classifications/products.yaml");

    public PaintOverrides PaintOverrides => field ??= Read<PaintOverrides>("paints/overrides.yaml");

    /// <summary>By brand.</summary>
    public IReadOnlyDictionary<string, ColourStandard> ColourStandards => field ??= Read<IReadOnlyDictionary<string, ColourStandard>>("paints/standards.yaml");
    public IReadOnlyDictionary<string, BrandCharts> SwatchSources => field ??= Read<IReadOnlyDictionary<string, BrandCharts>>("paints/swatch-sources.yaml");

    /// <summary>A maker's chart that we keep, because its site has it no more.</summary>
    public byte[] ChartCopy(string name)
    {
        var path = $"paints/charts/{name}";
        return Named(path, () => File.ReadAllBytes(Full(path)));
    }

    /// <summary>By brand.</summary>
    public IReadOnlyDictionary<string, BrandStores> StoreSources => field ??= Read<IReadOnlyDictionary<string, BrandStores>>("paints/store-sources.yaml");

    public IReadOnlyList<RegisterEvent> GwRegister => field ??= ReadOr(EvidencePath(GwTrade, "register.jsonl"), Lines<RegisterEvent>, []);

    /// <summary>What became of each trade file in the last reading.</summary>
    public IReadOnlyList<InventoryLine> GwInventory => field ??= ReadOr(EvidencePath(GwTrade, "inventory.yaml"), Read<IReadOnlyList<InventoryLine>>, []);

    public HealthFile SourceHealth => field ??= Read<HealthFile>(SourceHealthFile);

    public LivenessFile PaintLiveness => field ??= Read<LivenessFile>(PaintLivenessFile);

    public static string SourceFile(string source) => $"catalog/sources/{source}.yaml";

    /// <summary>A file that the reading of a source leaves: <c>observations.jsonl</c>, <c>cursor.yaml</c>, and for Games Workshop's trade files <c>register.jsonl</c> and <c>inventory.yaml</c>.</summary>
    public static string EvidencePath(string source, string name) => $"{EvidenceFolder}/{source}/{name}";

    private (EvidenceHead? Head, IReadOnlyList<Observation> Rows) EvidenceOf(string source) => evidence.GetOrAdd(source, id =>
        ReadOr(EvidencePath(id, Observations), path => Named(path, () => EvidenceFile.Parse(File.ReadAllBytes(Full(path)), id, Name(path))), (null, [])));

    private JsonObject CursorFile(string source) => ReadOr(EvidencePath(source, "cursor.yaml"), Read<JsonObject>, new());

    private IReadOnlyDictionary<string, Source> LoadSources()
    {
        const string Folder = "catalog/sources";
        NeedFolder(Folder);
        var sources = Folder<Source>(Folder);
        DataException.ThrowIfAny([.. sources.Where(file => file.Key != file.Value.Id).Select(file => Fault(SourceFile(file.Key), $"the id is '{file.Value.Id}', not the file's name"))]);
        return sources;
    }

    private Taxonomy LoadTaxonomy()
    {
        const string Folder = "catalog/taxonomy";
        NeedFolder(Folder);
        NeedFolder($"{Folder}/category-rules");
        var settings = BySlug($"{Folder}/settings.yaml", Read<SettingsFile>($"{Folder}/settings.yaml").Settings, setting => setting.Slug);
        var games = BySlug(GamesFile, Read<GamesFile>(GamesFile).GameSystems, game => game.Slug);
        DataException.ThrowIfAny([.. games.Values.Where(game => game.Setting is not null && !settings.ContainsKey(game.Setting))
            .Select(game => Fault(GamesFile, $"{game.Slug}: settings.yaml has no '{game.Setting}'"))]);
        var tables = Folder<RuleTable>($"{Folder}/category-rules");
        var factions = BySlug($"{Folder}/factions.yaml", Read<FactionsFile>($"{Folder}/factions.yaml").Factions, army => army.Slug);
        var armies = Folder<ArmiesFile>($"{Folder}/armies");
        DataException.ThrowIfAny(
        [
            .. tables.Where(file => file.Key != file.Value.About).Select(file => Fault($"{Folder}/category-rules/{file.Key}.yaml", $"the table is about '{file.Value.About}', not what the file's name says")),
            .. from file in tables from clause in file.Value.Clauses from game in clause.GameSystems where !games.ContainsKey(game)
               select Fault($"{Folder}/category-rules/{file.Key}.yaml", $"{clause}: game-systems.yaml has no '{game}'"),
            .. armies.Where(file => file.Key != file.Value.Manufacturer).Select(file => Fault($"{Folder}/armies/{file.Key}.yaml", $"the armies are those of '{file.Value.Manufacturer}', not what the file's name says")),
            .. from file in armies from army in file.Value.Tree.Slugs.Distinct(StringComparer.Ordinal) where !factions.ContainsKey(army)
               select Fault($"{Folder}/armies/{file.Key}.yaml", $"factions.yaml has no '{army}'"),
        ]);
        var makers = BySlug(MakersFile, Read<MakersFile>(MakersFile).Manufacturers, maker => maker.Slug);
        var languages = BySlug($"{Folder}/languages.yaml", Read<LanguagesFile>($"{Folder}/languages.yaml").Languages, language => language.Slug);
        DataException.ThrowIfAny([.. from maker in makers.Values from edition in maker.Editions
            where edition.Value is { Language: { } language } && !languages.ContainsKey(language) || edition.Value is { Of: { } of } && !maker.Editions.ContainsKey(of)
            select Fault(MakersFile, $"{maker.Slug}: edition {edition.Key} names a language that languages.yaml has not, or an edition that is none")]);
        return new(makers)
        {
            Languages = languages,
            Games = games,
            Settings = settings.ToDictionary(setting => setting.Key, setting => setting.Value.Label, StringComparer.Ordinal),
            Factions = factions.ToDictionary(army => army.Key, army => army.Value.Label, StringComparer.Ordinal),
            Words = Read<CategoriesFile>(WordsFile),
            Lexicon = Read<Lexicon>($"{Folder}/category-lexicon.yaml"),
            Tables = tables,
            Mappings = Folder<Mapping>("catalog/mappings"),
            Armies = armies,
        };
    }

    private IReadOnlyList<BrandFile> LoadBrands()
    {
        var files = Folder<BrandFile>(BrandsFolder);
        DataException.ThrowIfAny(
        [
            .. files.Keys.Except(BrandOrder, StringComparer.Ordinal).Select(brand => Fault(BrandOrderFile, $"the brand {brand} has no place in it")),
            .. BrandOrder.CountBy(brand => brand, StringComparer.Ordinal).Where(brand => brand.Value > 1).Select(brand => Fault(BrandOrderFile, $"'{brand.Key}' stands twice")),
        ]);
        return [.. BrandOrder.Where(files.ContainsKey).Select(brand => files[brand])];
    }

    private IReadOnlyList<Product> LoadProducts()
    {
        NeedFolder(ProductsFolder);
        var files = Folder<ProductFile>(ProductsFolder);
        var faults = files.Where(file => file.Key.Split('.')[0] != file.Value.Manufacturer)
            .Select(file => Fault($"{ProductsFolder}/{file.Key}.yaml", $"the products are those of '{file.Value.Manufacturer}', not what the file's name says")).ToList();
        faults.AddRange(from file in files from product in file.Value.Products where !product.Id.StartsWith($"{file.Value.Manufacturer}/", StringComparison.Ordinal)
            select Fault($"{ProductsFolder}/{file.Key}.yaml", $"{product.Id} is no product of '{file.Value.Manufacturer}'"));
        var ids = new HashSet<string>(StringComparer.Ordinal);
        faults.AddRange(from file in files from product in file.Value.Products where !ids.Add(product.Id) select Fault($"{ProductsFolder}/{file.Key}.yaml", $"{product.Id} stands twice"));
        DataException.ThrowIfAny(faults);
        // The ending counts: "m-x.yaml" stands before "m.yaml". Products that a published list ranks equal keep this order.
        return [.. files.OrderBy(file => $"{file.Key}.yaml", StringComparer.Ordinal).Select(file => file.Value).GroupBy(file => file.Manufacturer, StringComparer.Ordinal)
            .SelectMany(maker => maker.SelectMany(file => file.Products).OrderBy(product => product.Id, StringComparer.Ordinal))];
    }

    /// <summary>Every <c>*.yaml</c> of a folder by its name without the ending, in the order of the names.</summary>
    private IReadOnlyDictionary<string, T> Folder<T>(string folder) =>
        SideBySide(NamesIn(folder, "*.yaml"), name => Read<T>($"{folder}/{name}.yaml"));

    /// <summary>The files of a folder without their ending, in order. None when there is no such folder.</summary>
    private string[] NamesIn(string folder, string pattern) => !Directory.Exists(Full(folder)) ? []
        : [.. Directory.GetFiles(Full(folder), pattern).Select(path => Path.GetFileNameWithoutExtension(path)).Order(StringComparer.Ordinal)];

    private void NeedFolder(string folder)
    {
        if (!Directory.Exists(Full(folder))) throw new DataException(Name(folder), null, "the folder is missing");
    }

    /// <summary>Every <c>*.yaml</c> of a folder whose files hold everything under one key, their own name.</summary>
    private IReadOnlyDictionary<string, T> UnderSlug<T>(string folder)
    {
        var files = Folder<IReadOnlyDictionary<string, T>>(folder);
        DataException.ThrowIfAny([.. files.Where(file => file.Value.Count != 1 || !file.Value.ContainsKey(file.Key)).Select(file => Fault($"{folder}/{file.Key}.yaml", $"everything must stand under '{file.Key}'"))]);
        return files.ToDictionary(file => file.Key, file => file.Value[file.Key], StringComparer.Ordinal);
    }

    private static Dictionary<string, T> SideBySide<T>(IEnumerable<string> names, Func<string, T> read)
    {
        var ordered = names.Order(StringComparer.Ordinal).ToArray();
        var results = new T[ordered.Length];
        var faults = new ConcurrentBag<Problem>();
        Parallel.For(0, ordered.Length, index =>
        {
            try
            {
                results[index] = read(ordered[index]);
            }
            catch (DataException error)
            {
                foreach (var problem in error.Problems) faults.Add(problem);
            }
        });
        DataException.ThrowIfAny([.. faults.OrderBy(problem => problem.File, StringComparer.Ordinal)]);
        return ordered.Zip(results).ToDictionary(pair => pair.First, pair => pair.Second, StringComparer.Ordinal);
    }

    private static Dictionary<string, T> BySlug<T>(string path, IReadOnlyList<T> entries, Func<T, string> slug)
    {
        DataException.ThrowIfAny([.. entries.GroupBy(slug, StringComparer.Ordinal).Where(same => same.Count() > 1).Select(same => Fault(path, $"'{same.Key}' stands twice"))]);
        return entries.ToDictionary(slug, StringComparer.Ordinal);
    }

    private T Read<T>(string path) => Named(path, () => Yaml.Parse<T>(Text(path), Name(path)));

    /// <summary>A byte that is not UTF-8 is a fault: read as "\uFFFD" it would be written back so.</summary>
    private string Text(string path)
    {
        var bytes = File.ReadAllBytes(Full(path));
        try
        {
            return Utf8.GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException error)
        {
            throw new DataException(Name(path), bytes.AsSpan(0, error.Index).Count((byte)'\n') + 1, "holds a byte that is not UTF-8");
        }
    }

    private IReadOnlyList<T> Lines<T>(string path) => Named(path, () => JsonLines.Parse<T>(File.ReadAllBytes(Full(path)), Name(path)));

    private static T Named<T>(string path, Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new DataException(Name(path), null, "the file is missing");
        }
    }

    private T ReadOr<T>(string path, Func<string, T> read, T otherwise) => File.Exists(Full(path)) ? read(path) : otherwise;

    private string Full(string path) => Path.Combine(Root, path);

    private static string Name(string path) => $"data/{path}";

    private static Problem Fault(string path, string message) => new(Name(path), null, message);
}
