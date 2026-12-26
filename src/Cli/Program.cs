using System.CommandLine;
using System.Globalization;
using System.Text;
using WarHub.Catalog.Cli.Commands;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli;

public static class Program
{
    public static int Main(string[] args) => Start(args, browser: null);

    /// <summary>Also the entry of src/Cmon, which hands in a browser.</summary>
    public static int Start(string[] args, HttpMessageHandler? browser)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if ("é".Normalize(NormalizationForm.FormKD).Length != 2)
            throw new InvalidOperationException("Unicode normalisation is switched off");
        return Run(args, browser);
    }

    /// <summary>The same without what counts for the whole process. The tests run commands with it.</summary>
    public static int Run(string[] args, HttpMessageHandler? browser)
    {
        var data = new Option<DirectoryInfo>("--data") { Description = "the folder data/ (default: the nearest one upwards)", DefaultValueFactory = _ => NearestData(), Recursive = true };
        data.Validators.Add(result =>
        {
            if (result.GetRequiredValue(data) is { Exists: false } folder) result.AddError($"There is no folder '{folder}'. Name the folder data/ with --data, or start below the one that has it");
        });
        var today = new Option<DateOnly>("--today") { Description = "the date to write (default: today, UTC)", DefaultValueFactory = _ => DateOnly.FromDateTime(TimeProvider.System.GetUtcNow().UtcDateTime), Recursive = true };
        var root = new RootCommand("The WarHub catalog") { data, today };
        root.Add(CheckCommand.Create(data, today));
        root.Add(ProductsCommand.Create(data));
        root.Add(MeasureCommand.Create(data));
        root.Add(AcquireCommand.Create(data, today, browser));
        root.Add(PaintsCommand.Create(data, today));
        root.Add(SwatchesCommand.Create(data));
        root.Add(PublishCommand.Create(data, today));
        root.Add(IntegrateCommand.Create(data, today));
        root.Add(StoresCommand.Create(data, today));
        try
        {
            return root.Parse(args).Invoke(new() { EnableDefaultExceptionHandler = false });
        }
        catch (Exception error) when (DataException.In(error) is { } fault)
        {
            Console.Error.WriteLine(fault.Message);
            return 1;
        }
    }

    /// <summary>A value for the later steps of a workflow, as <c>name=value</c>. Elsewhere nobody hears it.</summary>
    internal static void TellWorkflow(string line)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_OUTPUT") is { Length: > 0 } outputs) File.AppendAllText(outputs, $"{line}\n");
    }

    private static DirectoryInfo NearestData()
    {
        for (var folder = new DirectoryInfo(Directory.GetCurrentDirectory()); folder is not null; folder = folder.Parent)
            if (folder.GetDirectories("data") is [var data]) return data;
        return new("data"); // not there, which is no fault of somebody who asks for --help
    }
}
