using System.CommandLine;
using WarHub.Catalog.Core;
using WarHub.Catalog.Swatches;

namespace WarHub.Catalog.Cli.Commands;

internal static class SwatchesCommand
{
    private static readonly Argument<string[]> Brands = new("brand") { Description = "the brands to read, by slug (default: every one with charts)", Arity = ArgumentArity.ZeroOrMore };
    private static readonly Option<bool> Refetch = new("--refetch") { Description = "measure the tiles of Games Workshop's shop again, also those that have not changed" };
    private static readonly Option<bool> Offline = new("--offline") { Description = "ask nobody: judge the measured tiles again and take the colours that sources state" };
    private static readonly Option<int?> TimeLimit = new("--time-limit") { Description = "minutes after which nothing more is asked for" };
    private static readonly Option<DirectoryInfo?> Record = new("--record") { Description = "keep every request and answer in this folder, by brand" };
    private static readonly Option<DirectoryInfo> Replay = new Option<DirectoryInfo>("--replay") { Description = "take the answers from such a folder and ask nobody" }.AcceptExistingOnly();

    public static Command Create(Option<DirectoryInfo> data)
    {
        var command = new Command("swatches", "reads colours from the makers' charts and pictures, for paints without one") { Brands, Refetch, Offline, TimeLimit, Record, Replay };
        command.Validators.Add(result =>
        {
            if (result.GetValue(Offline) && (result.GetValue(Refetch) || result.GetValue(Record) is not null || result.GetValue(Replay) is not null))
                result.AddError("--offline asks for nothing, so it goes with none of --refetch, --record and --replay");
        });
        command.SetAction((result, stop) =>
        {
            var (record, replay) = (result.GetValue(Record), result.GetValue(Replay));
            var settings = new SwatchSettings(result.GetValue(Offline) ? null : brand => Recording.Around(SiteClient.Web, brand, record, replay))
            {
                Brands = result.GetValue(Brands) ?? [],
                Refetch = result.GetValue(Refetch),
                TimeLimit = result.GetValue(TimeLimit) is { } minutes ? TimeSpan.FromMinutes(minutes) : null,
                Waits = replay is null,
            };
            return SwatchRun.Run(new DataFolder(result.GetRequiredValue(data).FullName), settings, TimeProvider.System, result.InvocationConfiguration.Output, stop);
        });
        return command;
    }
}
