using System.Diagnostics;
using System.Text;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli;

/// <summary>A folder in a git repository, through the program <c>git</c>. Paths are relative to the folder, with <c>/</c>.</summary>
public sealed class Git(string folder)
{
    /// <summary>The full id of a commit; null when there is no such revision.</summary>
    public string? Commit(string revision) => IdOrNone("rev-parse", "--verify", "--quiet", $"{revision}^{{commit}}");

    /// <summary>The last commit that both have; null when they share none.</summary>
    public string? MergeBase(string one, string two) => IdOrNone("merge-base", one, two);

    /// <summary>A file as a revision has it, or null.</summary>
    public string? Show(string revision, string path) =>
        Parts(Run("ls-tree", "-z", "--format=%(objectname)", revision, "--", path)) is [var id] ? Run("cat-file", "blob", id) : null;

    /// <summary>By name, the id of each file and folder in a folder of a revision. Two are equal when nothing in them differs.</summary>
    public IReadOnlyDictionary<string, string> TreeIds(string revision, string path) =>
        Parts(Run("ls-tree", "-z", "--format=%(objectname) %(path)", revision, "--", $"{path}/")).Select(entry => entry.Split(' ', 2))
            .ToDictionary(entry => entry[1][(path.Length + 1)..], entry => entry[0], StringComparer.Ordinal);

    /// <summary>The files below a folder that the disk has otherwise than the revision: changed, new and deleted ones.</summary>
    public IReadOnlyList<string> Changed(string revision, string path) =>
    [
        .. Parts(Run("diff", "-z", "--name-only", "--no-renames", "--relative", revision, "--", path))
            .Concat(Parts(Run("ls-files", "-z", "--others", "--exclude-standard", "--", path)))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
    ];

    /// <summary>The same files as the revision has them, so without the new ones.</summary>
    public IReadOnlyList<(string Path, string Text)> Before(string revision, string path) =>
    [
        .. Parts(Run("diff", "-z", "--name-only", "--no-renames", "--relative", "--diff-filter=a", revision, "--", path))
            .Select(file => (file, Run("cat-file", "blob", $"{revision}:./{file}"))),
    ];

    /// <summary>Makes a folder on the disk what it is in the revision, which must have it. A file that it does not have goes.</summary>
    public void Restore(string revision, string path)
    {
        var target = Path.Combine(folder, path);
        if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
        Run("restore", $"--source={revision}", "--worktree", "--", path);
    }

    public IReadOnlyList<string> Tags() => Run("tag", "--list").Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private static string[] Parts(string output) => output.Split('\0', StringSplitOptions.RemoveEmptyEntries);

    // Git answers a question about a commit with 1 when the answer is none, and with 128 when it could not look.
    private string? IdOrNone(params string[] question)
    {
        var answer = Ask(question);
        return answer.ExitStatus.ExitCode == 1 ? null : Checked(question, answer).TrimEnd();
    }

    private string Run(params string[] arguments) => Checked(arguments, Ask(arguments));

    private ProcessTextOutput Ask(string[] arguments) => Process.RunAndCaptureText(new ProcessStartInfo("git", arguments)
    {
        WorkingDirectory = folder,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        StandardOutputEncoding = Encoding.UTF8,
        StandardErrorEncoding = Encoding.UTF8,
    });

    private static string Checked(string[] arguments, ProcessTextOutput answer) => answer.ExitStatus.ExitCode == 0
        ? answer.StandardOutput
        : throw new DataException($"git {string.Join(' ', arguments)}", null, answer.StandardError.Trim());
}
