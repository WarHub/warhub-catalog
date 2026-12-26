using System.Diagnostics;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli.Tests;

public sealed class GitTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("git").FullName;
    private readonly Git git;

    public GitTests()
    {
        Do("init", "--quiet", "--initial-branch=main");
        Write("data/a/é.txt", "old\n");
        Write("data/a/gone.txt", "old\n");
        Write("data/b/same.txt", "same\n");
        Commit("first");
        Do("tag", "v1");
        Write("data/a/é.txt", "new\n");
        Write("data/c/more.txt", "new\n");
        Commit("second");
        git = new(Path.Combine(folder, "data"));
    }

    public void Dispose()
    {
        // Git marks its objects read-only, and Windows does not delete such files.
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories)) file.Attributes = FileAttributes.Normal;
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void A_revision_is_read_without_touching_the_disk()
    {
        Assert.Equal("old\n", git.Show("v1", "a/é.txt"));
        Assert.Null(git.Show("v1", "c/more.txt"));
        Assert.Equal(["v1"], git.Tags());
    }

    [Fact]
    public void A_revision_that_is_not_there_is_none_and_not_a_fault()
    {
        Assert.Equal(git.Commit("main~1"), git.MergeBase("v1", "main"));
        Assert.Null(git.Commit("origin/main"));
        Do("checkout", "--quiet", "--orphan", "other");
        Commit("no parent");
        Assert.Null(git.MergeBase("main", "other"));
        Assert.Throws<DataException>(() => git.MergeBase("main", "nobody"));
    }

    [Fact]
    public void Changed_new_and_deleted_files_are_changes_until_the_folder_is_restored()
    {
        Write("data/a/é.txt", "mine\n");
        Write("data/a/new.txt", "mine\n");
        File.Delete(Path.Combine(folder, "data/a/gone.txt"));
        Assert.Equal(["a/gone.txt", "a/new.txt", "a/é.txt"], git.Changed("main", "a"));
        Assert.Empty(git.Changed("main", "b"));
        Assert.Equal([("a/gone.txt", "old\n"), ("a/é.txt", "new\n")], git.Before("main", "a"));

        git.Restore("main", "a");
        Assert.Empty(git.Changed("main", "a"));
    }

    private void Write(string path, string text)
    {
        var file = Path.Combine(folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var stream = File.Create(file);
        stream.Write(System.Text.Encoding.UTF8.GetBytes(text));
    }

    private void Commit(string message)
    {
        Do("add", "--all");
        Do("-c", "user.name=t", "-c", "user.email=t@example.org", "-c", "commit.gpgsign=false", "commit", "--quiet", "--message", message);
    }

    private void Do(params string[] arguments) =>
        Assert.Equal(0, Process.Run(new ProcessStartInfo("git", ["-c", "core.autocrlf=false", .. arguments]) { WorkingDirectory = folder }).ExitCode);
}
