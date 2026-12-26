using System.CommandLine;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli.Commands;

internal static class IntegrateCommand
{
    public static Command Create(Option<DirectoryInfo> data, Option<DateOnly> today)
    {
        var artifacts = new Option<DirectoryInfo>("--artifacts") { Description = "the folder with what the jobs of `acquire --artifact` wrote, a folder for each", Required = true };
        var branch = new Option<string>("--branch") { Description = "the branch that the last run pushed; what it holds and main lacks is kept", Required = true };
        var body = new Option<FileInfo>("--body") { Description = "the file to write the text of the pull request to", Required = true };
        var command = new Command("integrate", "puts what the jobs of a run have read onto main, and makes the products of it") { artifacts, branch, body };
        command.SetAction(result =>
        {
            // The later steps push as soon as they are told, whatever becomes of the stages after it.
            var night = Integrate.Run(result.GetRequiredValue(data).FullName, result.GetRequiredValue(artifacts).FullName, result.GetRequiredValue(branch),
                result.GetValue(today), () => Program.TellWorkflow("push=true"), result.InvocationConfiguration.Output);
            var target = result.GetRequiredValue(body);
            var files = new OutputFiles(target.DirectoryName!);
            files.Text(target.Name, Body.Of(night, Environment.GetEnvironmentVariable("RUN_URL"), Environment.GetEnvironmentVariable("GITHUB_EVENT_NAME"), Environment.GetEnvironmentVariable("READING")));
            files.Save();
            return night.IsBad ? 2 : 0;
        });
        return command;
    }
}
