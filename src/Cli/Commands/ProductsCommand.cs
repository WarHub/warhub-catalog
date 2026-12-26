using System.CommandLine;
using WarHub.Catalog.Core;
using WarHub.Catalog.Paints;
using WarHub.Catalog.Products;

namespace WarHub.Catalog.Cli.Commands;

internal static class ProductsCommand
{
    public static Command Create(Option<DirectoryInfo> data)
    {
        var command = new Command("products", "makes the product catalog, and the rosters of Games Workshop's paints, from the evidence and the decisions");
        command.SetAction(result => Run(new DataFolder(result.GetRequiredValue(data).FullName), result.InvocationConfiguration.Output));
        return command;
    }

    private static int Run(DataFolder data, TextWriter console)
    {
        var inputs = ProductInputs.Of(data);
        // Neither needs the other.
        var rosters = Task.Run(() => GwRoster.Run(RosterInputs.From(data)));
        var made = ProductBuild.Run(inputs);
        var output = new OutputFiles(data.Root);
        output.AddRosters(rosters.GetAwaiter().GetResult());
        output.AddProducts(made);
        output.AddCategorizeReport(made);
        output.AddSetContents(BoxedSets.Run(made.Products, data.Brands, data.PaintMakers, data.SetRefs, made.Review));
        var changed = output.Save();

        foreach (var notice in made.Review.Notices) console.WriteLine(notice);
        console.WriteLine($"{StageFiles.Summary(made)}; {changed} files changed");
        return 0;
    }
}
