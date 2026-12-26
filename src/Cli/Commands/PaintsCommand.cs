using System.CommandLine;
using System.Text;
using WarHub.Catalog.Core;
using WarHub.Catalog.Paints;

namespace WarHub.Catalog.Cli.Commands;

internal static class PaintsCommand
{
    public static Command Create(Option<DirectoryInfo> data, Option<DateOnly> today)
    {
        var upstream = new Option<DirectoryInfo?>("--arcturus")
        {
            Description = "a clone of Arcturus5404/miniature-paints, from which the lists in data/paints/arcturus are taken again first",
        };
        var body = new Option<FileInfo?>("--body") { Description = "where to write what a reviewer should see, as Markdown" };
        var command = new Command("paints", "makes the paint catalog: brands, equivalences and the paints of boxed sets") { upstream, body };
        command.SetAction(result => Run(
            new DataFolder(result.GetRequiredValue(data).FullName),
            result.GetValue(today),
            result.GetValue(upstream), result.GetValue(body), result.InvocationConfiguration.Output));
        return command;
    }

    private static int Run(DataFolder data, DateOnly today, DirectoryInfo? clone, FileInfo? body, TextWriter console)
    {
        var output = new OutputFiles(data.Root);
        var harvest = PaintHarvest.Run(HarvestInputs.Of(data));
        var inputs = PaintInputs.Of(data) with { Harvests = harvest, Liveness = data.PaintLiveness };
        if (clone is not null) inputs = inputs with { Arcturus = Refresh(inputs.Makers.Values, clone, output) };

        var review = new Review();
        var catalog = PaintBuild.Run(inputs, today, review);
        DataException.ThrowIfAny(catalog.Problems);
        var equivalences = Equivalences.Run(catalog.Brands, inputs.Makers);
        var sets = BoxedSets.Run(data.Products, catalog.Brands, inputs.Makers, data.SetRefs, review);

        output.AddHarvest(harvest);
        output.AddBrands(catalog.Brands);
        output.AddEquivalences(equivalences, catalog.Brands);
        output.Yaml(DataFolder.PaintLivenessFile, catalog.Liveness);
        output.AddSetContents(sets);
        var changed = output.Save();
        Program.TellWorkflow("push=true");

        var guard = BarcodeGuard.Compare(new([], inputs.Archive), new(data.Products, catalog.Brands), data.WithdrawnEans);
        var summary = $"{catalog.Brands.Sum(brand => brand.Paints.Count)} paints of {catalog.Brands.Count} brands, {equivalences.TotalEntries} with an equivalent, "
            + $"{sets.Values.Sum(file => file.Counts.Members)} members of {sets.Values.Sum(file => file.Counts.Sets)} boxed sets; {changed} files changed";
        foreach (var notice in review.Notices) console.WriteLine(notice);
        console.WriteLine(summary);
        console.Write(guard.ToMarkdown());
        if (body is not null)
        {
            var report = new OutputFiles(body.DirectoryName!);
            report.Text(body.Name, BodyOf(summary, review, guard));
            report.Save();
        }
        return guard.IsLoss ? 2 : 0;
    }

    /// <summary>Takes the lists that the makers' files name from the clone, with the licence they are under and the commit they are of.</summary>
    private static IReadOnlyDictionary<string, string> Refresh(IEnumerable<PaintMaker> makers, DirectoryInfo clone, OutputFiles output)
    {
        string Text(string path) => File.ReadAllText(Path.Combine(clone.FullName, path)).ReplaceLineEndings("\n");
        var lists = makers.Select(maker => maker.Arcturus).OfType<string>().Order(StringComparer.Ordinal)
            .ToDictionary(name => name, name => Text($"paints/{name}.md"), StringComparer.Ordinal);
        foreach (var (name, list) in lists) output.Text($"{DataFolder.ArcturusFolder}/{name}.md", list);
        output.Text($"{DataFolder.ArcturusFolder}/LICENSE", Text("LICENSE"));
        output.Text($"{DataFolder.ArcturusFolder}/README.txt",
            "The files here are copied unchanged from paints/ of https://github.com/Arcturus5404/miniature-paints\n"
            + $"at commit {new Git(clone.FullName).Commit("HEAD")}, under its LICENSE (MIT).\n`warhub paints --arcturus <clone>` takes them again.\n");
        output.OwnFolder(DataFolder.ArcturusFolder, "*.md");
        return lists;
    }

    private static string BodyOf(string summary, Review review, GuardReport guard)
    {
        var text = new StringBuilder("The paint catalog, made again by `warhub paints` from the committed evidence and decisions.\n\n").Append(summary).Append(".\n");
        if (Environment.GetEnvironmentVariable("RUN_URL") is { } run) text.Append("\n**Run:** ").Append(run).Append('\n');
        if (review.Notices.Count > 0) text.Append("\n## Notices\n\n").AppendJoin('\n', review.Notices.Select(notice => $"- {notice}")).Append('\n');
        return text.Append(guard.ToMarkdown()).ToString();
    }
}
