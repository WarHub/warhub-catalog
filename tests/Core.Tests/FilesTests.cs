namespace WarHub.Catalog.Core.Tests;

public sealed class FilesTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("files").FullName;

    private string Root => Path.Combine(folder, "data");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private const string Head = """{"source":"s","lastRead":"2026-01-03","extractor":"x@1","lastFullCount":2}""" + "\n";

    [Fact]
    public void A_line_of_evidence_keeps_its_letters_and_leaves_out_what_the_head_says()
    {
        const string Lines = Head + """
            {"id":"1","name":"Été 'quoted' <b>","priceGbp":3.0,"hints":{"tags":["a","ß"]},"firstSeen":"2026-01-02"}
            {"id":"a:2","name":"b","archived":true,"extractor":"x@0","firstSeen":"2026-01-02","lastSeen":"2026-01-02","missStreak":1}

            """;
        var (head, rows) = EvidenceFile.Parse(System.Text.Encoding.UTF8.GetBytes(Lines), "s", "f");
        Assert.Equal([("s:1", "1", "s", "x@1", new(2026, 1, 3), 0, false), ("s:a:2", "a:2", "s", "x@0", new DateOnly(2026, 1, 2), 1, true)],
            rows.Select(row => (row.Key, row.ItemId, row.SourceId, row.Extractor!, row.LastSeen, row.MissStreak, row.Archived)));
        Assert.Equal(Lines, EvidenceFile.Write(head!, rows));
        Assert.Null(EvidenceFile.Parse([], "s", "f").Head);
    }

    [Theory]
    [InlineData(Head, "t", "f:1: these are rows of 's', not of 't'")]
    [InlineData(Head + "{\"id\":\"1\"}\n", "s", "f:2: lacks 'name', 'firstSeen'")]
    [InlineData("{\"id\":\"1\"}\n", "s", "f:1: id: there is no such key")]
    public void A_fault_in_the_evidence_names_the_line(string text, string source, string fault) =>
        Assert.Equal(fault, Assert.Throws<DataException>(() => EvidenceFile.Parse(System.Text.Encoding.UTF8.GetBytes(text), source, "f")).Message);

    [Fact]
    public void A_fault_in_a_line_names_the_line()
    {
        var fault = Assert.Throws<DataException>(() => JsonLines.Parse<GradientStop>("{\"pos\":0.5,\"hex\":\"a\"}\n{\"pos\":0.5,\"hax\":\"a\"}\n"u8, "f"));
        Assert.Equal("f:2: hax: there is no such key", fault.Message);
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
