namespace WarHub.Catalog.Core.Tests;

public sealed class FilesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("files").FullName;

    private string Root => Path.Combine(folder, "data");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public void A_line_of_evidence_keeps_its_letters()
    {
        const string Line = """{"archived":false,"extractor":"x@1","firstSeen":"2026-01-02","hints":{"tags":["a","ß"]},"key":"s:1","lastSeen":"2026-01-03","missStreak":0,"name":"Été 'quoted' <b>","priceGbp":3.0}""";
        var rows = JsonLines.Parse<Observation>(System.Text.Encoding.UTF8.GetBytes(Line + "\n"), "f");
        Assert.Equal("s", Assert.Single(rows).SourceId);
        Assert.Equal(Line + "\n", JsonLines.Write(rows));
    }

    [Fact]
    public void A_fault_in_a_line_names_the_line()
    {
        var fault = Assert.Throws<DataException>(() => JsonLines.Parse<GradientStop>("{\"pos\":0.5,\"hex\":\"a\"}\n{\"pos\":0.5,\"hax\":\"a\"}\n"u8, "f"));
        Assert.Equal("f:2: hax: there is no such key", fault.Message);
        const string NoSource = """{"archived":false,"extractor":"x@1","firstSeen":"2026-01-02","key":":1","lastSeen":"2026-01-03","missStreak":0,"name":"a"}""";
        Assert.Equal("f:1: the key ':1' does not begin with a source and a colon", Assert.Throws<DataException>(() => JsonLines.Parse<Observation>(System.Text.Encoding.UTF8.GetBytes(NoSource), "f")).Message);
    }

    [Fact]
    public void Only_what_changed_is_written_and_what_nothing_makes_goes()
    {
        Write("a/same.yaml", "x: 1\n");
        Write("a/old.yaml", "x: 1\n");
        Write("a/kept.txt", "by hand");
        var before = File.GetLastWriteTimeUtc(Path.Combine(Root, "a/same.yaml"));
        var output = Output();

        Assert.Equal(["data/a/new.yaml: the file is missing", "data/a/old.yaml: nothing makes this file any more"], output.Compare().Select(problem => problem.ToString()).ToList());
        Assert.Equal(2, output.Save());
        Assert.Equal(["kept.txt", "new.yaml", "same.yaml"], Directory.GetFiles(Path.Combine(Root, "a")).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(before, File.GetLastWriteTimeUtc(Path.Combine(Root, "a/same.yaml")));
        Assert.Empty(Output().Compare());
    }

    [Fact]
    public void A_comparison_shows_the_first_line_that_differs()
    {
        Write("a/new.yaml", "y: 1\nz: 2\n");
        Write("a/same.yaml", "x: 1\n");
        var problem = Assert.Single(Output().Compare());
        Assert.Equal((2, "the file has 'z: 2', this run makes 'z: 3'"), (problem.Line, problem.Message));
    }

    private OutputFiles Output()
    {
        var output = new OutputFiles(Root);
        output.OwnFolder("a", "*.yaml");
        output.Text("a/same.yaml", "x: 1\n");
        output.Yaml("a/new.yaml", new { Y = 1, Z = 3 });
        return output;
    }

    private void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(Root, path))!);
        using var file = File.CreateText(Path.Combine(Root, path));
        file.Write(text);
    }
}
