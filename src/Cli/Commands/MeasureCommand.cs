using System.CommandLine;
using WarHub.Catalog.Core;
using WarHub.Catalog.Products;

namespace WarHub.Catalog.Cli.Commands;

internal static class MeasureCommand
{
    public static Command Create(Option<DirectoryInfo> data)
    {
        var axis = new Option<Question>("--axis") { Description = "category or role", Required = true };
        axis.AcceptOnlyFromAmong("category", "role");
        var command = new Command("measure", "says how often each clause of the rule tables agrees with what others state; writes nothing") { axis };
        command.SetAction(result =>
        {
            var folder = new DataFolder(result.GetRequiredValue(data).FullName);
            var inputs = ProductInputs.Of(folder);
            var (_, joined) = ProductBuild.JoinRows(inputs, new Review());
            result.InvocationConfiguration.Output.Write(Measure.Report(result.GetValue(axis), folder.Products, joined.Entities, inputs.Decisions.Taxonomy, inputs.Paints));
            return 0;
        });
        return command;
    }
}
