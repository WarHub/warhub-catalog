namespace WarHub.Catalog.Cli.Tests;

public sealed class ProgramTests : IDisposable
{
    private readonly string before = Environment.CurrentDirectory;
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nearest");

    public ProgramTests() => Environment.CurrentDirectory = root.CreateSubdirectory("tools/x").FullName;

    public void Dispose()
    {
        Environment.CurrentDirectory = before;
        root.Delete(recursive: true);
    }

    [Theory]
    [InlineData(0, "--base", "check", "--help")]
    [InlineData(1, "'--nonsense'", "check", "--nonsense")]
    [InlineData(1, "There is no folder 'data'", "check")]
    public void A_command_needs_the_folder_data_and_its_help_does_not(int code, string answer, params string[] arguments)
    {
        var (exit, said) = Repository.Run(arguments);
        Assert.Contains(answer, said, StringComparison.Ordinal);
        Assert.Equal(code, exit);
    }

    [Theory]
    [InlineData("acquire", "--group", "x")]
    [InlineData("stores")]
    [InlineData("swatches")]
    public void A_recording_that_is_not_there_is_told_before_anything_is_read(params string[] command)
    {
        root.CreateSubdirectory("data");
        var (code, said) = Repository.Run([.. command, "--replay", "nowhere"]);
        Assert.Contains("'nowhere'", said, StringComparison.Ordinal);
        Assert.Equal(1, code);
    }

    [Fact]
    public void A_command_works_on_the_nearest_folder_of_data_above()
    {
        root.CreateSubdirectory("data");
        var (code, said) = Repository.Run("products");
        Assert.Contains("data/catalog", said, StringComparison.Ordinal); // it looked there, and there is nothing
        Assert.Equal(1, code);
    }
}
