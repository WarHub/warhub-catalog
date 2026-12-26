using WarHub.Catalog.Acquire;
using WarHub.Catalog.Core;
using WarHub.Catalog.Paints;
using WarHub.Catalog.Products;

namespace WarHub.Catalog.Cli;

using Entries = IReadOnlyDictionary<string, SourceHealth>;

/// <summary>
/// Puts what the jobs of a run have read onto main, keeps what the unmerged branch knows beyond it, and makes the products.
/// The evidence is saved first and for itself: it takes hours to read, and a fault in a later stage must not cost it.
/// </summary>
public static class Integrate
{
    /// <param name="artifacts">For each job a folder, as <c>acquire --artifact</c> writes it.</param>
    /// <param name="branch">What the last run pushed; after a merge there is none.</param>
    /// <param name="onSaved">Called when the evidence is on the disk and the tree is worth pushing.</param>
    public static Night Run(string root, string artifacts, string branch, DateOnly today, Action onSaved, TextWriter log)
    {
        var night = new Night(Evidence(root, artifacts, branch, log));
        onSaved();
        log.WriteLine($"carried over from {branch}: {Listed(night.CarryOver.Carried)}; kept from main: {Listed(night.CarryOver.Kept)}");

        var data = new DataFolder(root);
        Stage("rosters", () =>
        {
            night.Rosters = GwRoster.Run(RosterInputs.From(data));
            Save(files => files.AddRosters(night.Rosters));
            foreach (var refused in night.Rosters.Refused) log.WriteLine(refused);
        });
        Stage("products", () =>
        {
            var made = ProductBuild.Run(ProductInputs.Of(data));
            var boxes = BoxedSets.Run(made.Products, data.Brands, data.PaintMakers, data.SetRefs, made.Review);
            Save(files =>
            {
                files.AddProducts(made);
                files.AddCategorizeReport(made);
                files.AddSetContents(boxes);
            });
            night.Products = made;
            night.Coverage = Coverage.Report(made.Products, data.Brands, data.AllEvidence);
        });
        // It knows only what it has read from the disk, and that is no longer the same.
        var saved = new DataFolder(root);
        Stage("barcodes", () =>
        {
            night.Guard = Check.Guard(saved, "HEAD");
            log.Write(night.Guard.ToMarkdown());
        });
        Stage("check", () =>
        {
            night.Check = Check.Run(saved, today);
            night.Check.WriteTo(log);
        });
        return night;

        void Save(Action<OutputFiles> add)
        {
            var files = new OutputFiles(root);
            add(files);
            files.Save();
        }

        void Stage(string name, Action run)
        {
            log.WriteLine($"{name} ...");
            try
            {
                run();
            }
#pragma warning disable CA1031 // Whatever went wrong here, the evidence must still reach the branch, and the pull request says what it was.
            catch (Exception error)
#pragma warning restore CA1031
            {
                var fault = DataException.In(error);
                night.Failed.Add(new(name, fault?.Message ?? $"{error.GetType().Name}: {error.Message}"));
                log.WriteLine(fault?.Message ?? error.ToString());
            }
        }
    }

    private static CarryOver Evidence(string root, string artifacts, string branch, TextWriter log)
    {
        var (data, git) = (new DataFolder(root), new Git(root));
        // What cannot be read must say so before the first file is written.
        var common = CarryOver.BaseOf(git, branch);
        var jobs = JobsIn(artifacts, log);
        var health = Health.Merge(data.SourceHealth.Sources, common is null ? NoEntries : HealthOn(branch, git), [.. jobs.Select(job => new DataFolder(job).SourceHealth.Sources)]);

        var files = new OutputFiles(root);
        foreach (var source in jobs.Select(job => new DirectoryInfo(Path.Combine(job, DataFolder.EvidenceFolder))).Where(folder => folder.Exists).SelectMany(folder => folder.GetDirectories()))
        {
            var folder = $"{DataFolder.EvidenceFolder}/{source.Name}";
            foreach (var file in source.GetFiles()) files.Bytes($"{folder}/{file.Name}", File.ReadAllBytes(file.FullName));
            files.OwnFolder(folder, "*");
        }
        files.Save();
        Health.Save(data, health);
        return common is null ? new([], []) : CarryOver.Run(data, git, branch, common);
    }

    private static Entries NoEntries { get; } = new Dictionary<string, SourceHealth>(StringComparer.Ordinal);

    private static Entries HealthOn(string branch, Git git) =>
        git.Show(branch, DataFolder.SourceHealthFile) is { } text ? Yaml.Parse<HealthFile>(text, $"{branch}:{DataFolder.SourceHealthFile}").Sources : NoEntries;

    /// <summary>
    /// GitHub gives each job's files a folder, but puts those of an only job right here. A night in which no job read anything
    /// has none. A job writes its health file last, so without it the job was cut off, and what it left may be a part.
    /// </summary>
    private static IReadOnlyList<string> JobsIn(string artifacts, TextWriter log)
    {
        static bool IsWhole(string job) => File.Exists(Path.Combine(job, DataFolder.SourceHealthFile));
        if (!Directory.Exists(artifacts)) return [];
        if (IsWhole(artifacts)) return [artifacts];
        var jobs = Directory.GetDirectories(artifacts).Order(StringComparer.Ordinal).ToLookup(IsWhole);
        foreach (var job in jobs[false]) log.WriteLine($"{Path.GetFileName(job)} was cut off: nothing of it is taken");
        return [.. jobs[true]];
    }

    private static string Listed(IReadOnlyList<string> sources) => sources.Count == 0 ? "nothing" : string.Join(", ", sources);
}
