using System.CommandLine;
using System.CommandLine.Parsing;
using WarHub.Catalog.Acquire;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli.Commands;

internal static class AcquireCommand
{
    /// <summary>Its workbooks also hold prices that may not be shown, and rows of days to come.</summary>
    private const string Confidential = "mfr-gw-trade";

    private static readonly Option<string[]> Source = new("--source") { Description = "a source to read, by its id; may stand several times", AllowMultipleArgumentsPerToken = true };
    private static readonly Option<string?> Group = new("--group") { Description = "read the sources that are scheduled together under this name; 'manual' are those without a group" };
    private static readonly Option<string> Mode = new Option<string>("--mode") { Description = "with --group: weekly also reads what is read once a week", DefaultValueFactory = _ => "nightly" }.AcceptOnlyFromAmong("nightly", "weekly");
    private static readonly Option<string?> Only = new("--only") { Description = "with --group: these of its sources, parted by commas; the group 'manual' reads nothing without it" };
    private static readonly Option<int?> Budget = new("--budget") { Description = "how many products' pages to read per source, in place of the scheduled number" };
    private static readonly Option<int?> TimeLimit = new("--time-limit") { Description = "minutes after which nothing more is asked for; what was read until then is kept" };
    private static readonly Option<DirectoryInfo?> Artifact = new("--artifact") { Description = "copy the evidence and the health file of the sources there, as `integrate` wants them, also when one failed" };
    private static readonly Option<bool> FromSnapshot = new("--from-snapshot") { Description = "read Games Workshop's trade files from the committed extract" };
    private static readonly Option<DirectoryInfo?> Record = new("--record") { Description = "keep every request and answer in this folder, by source" };
    private static readonly Option<DirectoryInfo> Replay = new Option<DirectoryInfo>("--replay") { Description = "take the answers from such a folder and ask nobody" }.AcceptExistingOnly();

    public static Command Create(Option<DirectoryInfo> data, Option<DateOnly> today, HttpMessageHandler? browser)
    {
        var command = new Command("acquire", "reads what shops and makers list, and stores what they say as evidence") { Source, Group, Mode, Only, Budget, TimeLimit, Artifact, FromSnapshot, Record, Replay };
        command.Validators.Add(CheckCombination);
        command.SetAction((result, stop) => Run(result, new DataFolder(result.GetRequiredValue(data).FullName), result.GetValue(today), browser, stop));
        return command;
    }

    private static void CheckCombination(CommandResult command)
    {
        if ((command.GetValue(Source) is { Length: > 0 }) == (command.GetValue(Group) is not null)) command.AddError("name the sources with --source, or a group with --group");
        if (command.GetValue(Only) is { Length: > 0 } && command.GetValue(Group) is null) command.AddError("--only chooses from a --group");
    }

    private static async Task<int> Run(ParseResult options, DataFolder data, DateOnly today, HttpMessageHandler? browser, CancellationToken stop)
    {
        var log = options.InvocationConfiguration.Output;
        var weekly = options.GetValue(Mode) == "weekly";
        var ids = options.GetValue(Group) is { } group
            ? Errands.InGroup(data.Sources, group, weekly, (options.GetValue(Only) ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            : options.GetRequiredValue(Source);
        var errands = Errands.For(data.Sources, ids, weekly, options.GetValue(Budget));
        if (errands.Count == 0)
        {
            log.WriteLine("nothing to read in this group");
            return 0;
        }

        var (record, replay) = (options.GetValue(Record), options.GetValue(Replay));
        CheckMeans(errands, browser is not null || replay is not null, record);
        var settings = new RunSettings(today, errand => Recording.Around(() => errand.Reader.Browser ? browser! : SiteClient.Web(), errand.Source.Id, record, replay))
        {
            TimeLimit = options.GetValue(TimeLimit) is { } minutes ? TimeSpan.FromMinutes(minutes) : null,
            FromSnapshot = options.GetValue(FromSnapshot),
            Waits = replay is null,
        };
        try
        {
            return await Runner.Run(data, errands, settings, TimeProvider.System, log, stop);
        }
        finally
        {
            if (options.GetValue(Artifact) is { } artifact) Copy(data.Root, artifact.FullName, errands);
        }
    }

    private static void CheckMeans(IReadOnlyList<Errand> errands, bool canAnswerAsBrowser, DirectoryInfo? record)
    {
        if (!canAnswerAsBrowser && errands.FirstOrDefault(errand => errand.Reader.Browser) is { } errand)
            throw new DataException($"data/{DataFolder.SourceFile(errand.Source.Id)}", null, "this site answers only a real browser: use `dotnet run --project src/Cmon -- acquire` with the same options, on a computer with a screen");
        if (record is not null && errands.Any(errand => errand.Source.Id == Confidential) && (IsInRepository(record) || Environment.GetEnvironmentVariable("GITHUB_ACTIONS") is not null))
            throw new DataException($"data/{DataFolder.SourceFile(Confidential)}", null, "a recording of this source may not lie in a repository or on GitHub: give --record a folder elsewhere");
    }

    private static bool IsInRepository(DirectoryInfo? folder)
    {
        for (; folder is not null; folder = folder.Parent)
            if (Path.Exists(Path.Combine(folder.FullName, ".git"))) return true;
        return false;
    }

    /// <summary>The part of the folder data/ that this run may have changed, in the same places.</summary>
    private static void Copy(string data, string target, IReadOnlyList<Errand> errands)
    {
        var files = new OutputFiles(target);
        var evidence = errands.Select(errand => $"{DataFolder.EvidenceFolder}/{errand.Source.Id}").Where(folder => Directory.Exists(Path.Combine(data, folder)))
            .SelectMany(folder => Directory.GetFiles(Path.Combine(data, folder)).Select(file => $"{folder}/{Path.GetFileName(file)}"));
        foreach (var path in evidence.Append(DataFolder.SourceHealthFile)) files.Bytes(path, File.ReadAllBytes(Path.Combine(data, path)));
        files.Save();
    }
}
