using System.CommandLine;
using System.Globalization;
using WarHub.Catalog.Core;
using WarHub.Catalog.Publish;

namespace WarHub.Catalog.Cli.Commands;

internal static class PublishCommand
{
    private const string Next = "next";

    public static Command Create(Option<DirectoryInfo> data, Option<DateOnly> today)
    {
        var folder = new Option<DirectoryInfo>("--out") { Description = "the folder to write", DefaultValueFactory = _ => new("dist") };
        var version = new Option<string?>("--catalog-version") { Description = "the version of the release (default: the day), or 'next': the first of the day that no git tag has, together with its tag" };
        var commit = new Option<string?>("--git-commit") { Description = "the commit it is made from" };
        var repo = new Option<string>("--repo") { Description = "owner/name on GitHub", DefaultValueFactory = _ => "WarHub/warhub-catalog" };
        var page = new Option<string?>("--page-base-url") { Description = "the address under which the folder will be read" };
        var command = new Command("publish", "writes the release that other projects read: JSON, schemas, a database and a manifest") { folder, version, commit, repo, page };
        command.SetAction(result =>
        {
            var source = result.GetRequiredValue(data).FullName;
            var day = result.GetValue(today);
            var next = result.GetValue(version) == Next ? Provenance.NextVersion(day, new Git(source).Tags()) : null;
            var provenance = new Provenance
            {
                Version = next ?? result.GetValue(version) ?? Provenance.VersionOf(day),
                GeneratedAt = TimeProvider.System.GetUtcNow().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
                GitCommit = result.GetValue(commit),
                Repo = result.GetRequiredValue(repo),
                ReleaseTag = next is null ? null : Provenance.TagOf(next),
                PageBaseUrl = result.GetValue(page)?.TrimEnd('/'),
            };

            var dist = Publisher.Run(PublishInputs.From(new DataFolder(source)), provenance);
            var output = new OutputFiles(result.GetRequiredValue(folder).FullName);
            foreach (var file in dist.Files) output.Bytes(file.Path, file.Content);
            // A game or brand that is gone leaves no file behind.
            output.OwnFolder("products/by-system", "*.json");
            output.OwnFolder("paints/by-brand", "*.json");
            output.Save();

            Program.TellWorkflow($"version={provenance.Version}");
            result.InvocationConfiguration.Output.WriteLine(
                $"{provenance.Version}: {string.Join(", ", dist.Manifest.Counts.Select(count => $"{count.Value} {count.Key}"))}, {dist.Files.Count} files");
            return 0;
        });
        return command;
    }
}
