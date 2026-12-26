using System.CommandLine;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli.Commands;

internal static class CheckCommand
{
    public static Command Create(Option<DirectoryInfo> data, Option<DateOnly> today)
    {
        var since = new Option<string>("--base") { Description = "the revision whose barcodes must all still be there", DefaultValueFactory = _ => "HEAD" };
        var command = new Command("check", "says whether the committed data obeys the rules, is what the commands write, and has kept every published barcode; writes nothing") { since };
        command.SetAction(result => Run(new(result.GetRequiredValue(data).FullName), result.GetRequiredValue(since), result.GetValue(today), result.InvocationConfiguration.Output));
        return command;
    }

    private static int Run(DataFolder data, string since, DateOnly today, TextWriter console)
    {
        var report = Check.Run(data, today);
        report.WriteTo(console);
        var guard = Check.Guard(data, since);
        console.Write(guard.ToMarkdown());
        console.WriteLine($"{report.Problems.Count} errors, {report.Notices.Count} notices, {(guard.IsLoss ? $"barcodes of {since} are gone" : $"every barcode of {since} is there")}");
        return report.Problems.Count > 0 || guard.IsLoss ? 1 : 0;
    }
}
