using System.Diagnostics;

namespace WarHub.Catalog.Cli.Tests;

/// <summary>A folder <c>data/</c> on the disk, in a repository from its first commit on. Paths are relative to <c>data/</c>.</summary>
internal sealed class Repository : IDisposable
{
    public const string RunUrl = "https://example.org/run/1";

    private readonly string root = Directory.CreateTempSubdirectory("repository").FullName;

    public string Data => Path.Combine(root, "data");

    /// <summary>Every file, by its path.</summary>
    public IReadOnlyDictionary<string, string> Files => Directory.EnumerateFiles(Data, "*", SearchOption.AllDirectories)
        .ToDictionary(file => Path.GetRelativePath(Data, file).Replace('\\', '/'), File.ReadAllText, StringComparer.Ordinal);

    /// <summary>What the last command said to the later steps of its workflow.</summary>
    public string SaidToWorkflow => Read("../outputs") ?? "";

    /// <summary>A file or folder beside <c>data/</c>.</summary>
    public string Beside(string name) => Path.Combine(root, name);

    public void Write(string path, string text)
    {
        var file = Path.Combine(Data, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, text);
    }

    public void Write(IReadOnlyDictionary<string, string> files)
    {
        foreach (var (path, text) in files) Write(path, text);
    }

    public string? Read(string path) => File.Exists(Path.Combine(Data, path)) ? File.ReadAllText(Path.Combine(Data, path)) : null;

    public void Change(string path, string old, string text)
    {
        Assert.Contains(old, Read(path), StringComparison.Ordinal);
        Write(path, Read(path)!.Replace(old, text, StringComparison.Ordinal));
    }

    public void Delete(string path) => File.Delete(Path.Combine(Data, path));

    public void Commit(string message)
    {
        if (!Directory.Exists(Beside(".git"))) Git("init", "--quiet", "--initial-branch=main"); // slow, and few tests need it
        Git("add", "--all");
        Git("-c", "user.name=t", "-c", "user.email=t@example.org", "-c", "commit.gpgsign=false", "commit", "--quiet", "--allow-empty", "--message", message);
    }

    public void Git(params string[] arguments) =>
        Assert.Equal(0, Process.Run(new ProcessStartInfo("git", ["-c", "core.autocrlf=false", "-c", "advice.detachedHead=false", "-c", "maintenance.auto=false", .. arguments]) { WorkingDirectory = root }).ExitCode);

    /// <summary>Runs a command on <c>data/</c>, and gives its exit code and what it said. <c>@name</c> is a path beside <c>data/</c>.</summary>
    public (int Code, string Said) Warhub(string line)
    {
        File.Delete(Beside("outputs"));
        Environment.SetEnvironmentVariable("GITHUB_OUTPUT", Beside("outputs"));
        Environment.SetEnvironmentVariable("RUN_URL", RunUrl);
        return Run([.. line.Split(' ').Select(word => word is ['@', .. var name] ? Beside(name) : word), "--data", Data, "--today", SmallCatalog.Day]);
    }

    /// <summary>Runs a command as it stands.</summary>
    public static (int Code, string Said) Run(params string[] arguments)
    {
        var (output, error) = (Console.Out, Console.Error);
        using var said = new StringWriter();
        Console.SetOut(said);
        Console.SetError(said);
        try
        {
            return (Program.Run(arguments, browser: null), said.ToString());
        }
        finally
        {
            Console.SetOut(output);
            Console.SetError(error);
        }
    }

    public void Dispose()
    {
        // Git marks its objects read-only, and Windows does not delete such files.
        foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories)) file.Attributes = FileAttributes.Normal;
        Directory.Delete(root, recursive: true);
    }
}
