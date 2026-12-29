using System.Text.Json.Nodes;

namespace WarHub.Catalog.Core.Tests;

public class YamlTests
{
    private sealed record Box(string Name, int? Weight = null, bool? Sealed = null, IReadOnlyList<string>? Codes = null, IReadOnlyDictionary<string, string>? Notes = null);

    [Theory]
    [InlineData("name: 07040", "07040")]
    [InlineData("name: 12.0", "12.0")]
    [InlineData("name: 2026-07-13", "2026-07-13")]
    [InlineData("name: no", "no")]
    [InlineData("name: 'null'", "null")]
    [InlineData("name: \"a\\tb\"", "a\tb")]
    [InlineData("name: >-\n  two\n  lines", "two lines")]
    public void A_plain_value_is_the_text_that_stands_there(string yaml, string name) => Assert.Equal(name, Yaml.Parse<Box>(yaml, "f").Name);

    [Fact]
    public void The_record_says_what_type_a_value_is()
    {
        var box = Yaml.Parse<Box>("name: a\nweight: 40\nsealed: true\ncodes: [1, 02]\nnotes: {x: 1}", "f");
        Assert.Equal((40, true), (box.Weight, box.Sealed));
        Assert.Equal(["1", "02"], box.Codes!);
        Assert.Equal("1", box.Notes!["x"]);
    }

    [Theory]
    [InlineData("name: a\ncolour: red\n", 2, "colour")]
    [InlineData("weight: 4\n", 1, "name")]
    [InlineData("name: a\nweight: 1\nweight: 2\n", 3, "weight")]
    [InlineData("name: a\nweight: heavy\n", 2, "weight")]
    [InlineData("name: ~\n", 1, "name")]
    [InlineData("name: a\ncodes:\n  - b\n  -\n", 4, "empty")]
    [InlineData("name: a\nnotes:\n  x: b\n  z: ~\n", 4, "notes.z")]
    [InlineData("name: a\nnotes:\n  x: b\n  x: c\n", 4, "'x'")]
    [InlineData("name: a\nnotes: *none\n", 2, "none")]
    [InlineData("name: a: b\n", 1, "mapping")]
    [InlineData("", null, "empty")]
    [InlineData("name: a\ncodes: [b, c\nweight: 1\n", 2, "'['")]
    [InlineData("name: a\n---\nname: b\n", 2, "second document")]
    public void A_fault_names_the_file_the_line_and_the_key(string yaml, int? line, string named)
    {
        var problem = Assert.Single(Assert.Throws<DataException>(() => Yaml.Parse<Box>(yaml, "data/box.yaml")).Problems);
        Assert.Equal(("data/box.yaml", line), (problem.File, problem.Line));
        Assert.Contains(named, problem.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("size: some", "size: is no whole number")]
    [InlineData("size: 1.5", "size: is no whole number")]
    [InlineData("day: 2026-1-2", "day: is no date (2026-12-25)")]
    [InlineData("is: yes", "is: is neither true nor false")]
    [InlineData("price: ' 15 '", "price: ' 15 ' is no number")]
    [InlineData("price: 1e2", "price: '1e2' is no number")]
    [InlineData("price: [1]", "price: is no number")]
    [InlineData("name: [a]", "name: is no text")]
    [InlineData("name: ~", "name: has no value")]
    [InlineData("codes: a", "codes: is no list")]
    [InlineData("inner: a", "inner: is no map")]
    [InlineData("inner: {inner: {sizes: {a: {b: x}}}}", "inner.inner.sizes.a.b: is no whole number")]
    [InlineData("sizes: {a: {b: 1, b: 2}}", "sizes.a: 'b' stands twice")]
    [InlineData("sizes: {a: ~}", "sizes.a: has no value")]
    [InlineData("sort: a", "sort: there is no such key")]
    [InlineData("needs: {}", "needs: lacks 'name', 'weight'")]
    [InlineData("day: 2026-01-02\nday: 2026-01-02", "day: stands twice")]
    public void A_fault_is_told_in_words_of_ours(string yaml, string fault) =>
        Assert.EndsWith($": {fault}", Assert.Throws<DataException>(() => Yaml.Parse<Many>(yaml, "f")).Message, StringComparison.Ordinal);

    private sealed record Needs(string Name, int Weight);

    private sealed record Many
    {
        public string Name { get; init; } = "";
        public int? Size { get; init; }
        public DateOnly? Day { get; init; }
        public bool? Is { get; init; }
        public decimal? Price { get; init; }
        public IReadOnlyList<string> Codes { get; init; } = [];
        public Many? Inner { get; init; }
        public IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>>? Sizes { get; init; }
        public Needs? Needs { get; init; }
    }

    [Fact]
    public void An_anchor_brings_its_map_and_the_own_keys_win()
    {
        var boxes = Yaml.Parse<IReadOnlyList<Box>>("- &first {name: a, weight: 1, codes: [x]}\n- <<: *first\n  name: b\n- *first\n", "f");
        Assert.Equal([("a", 1), ("b", 1), ("a", 1)], boxes.Select(box => (box.Name, box.Weight!.Value)));
        Assert.Equal(["x"], boxes[1].Codes!);
    }

    [Fact]
    public void A_dense_file_has_short_lists_and_maps_on_one_line()
    {
        const string Dense = """
            codes: ['a, b', '1', 'x: y', http://a.b/c, '{', '-', '', it's, ':e', 'a?b']
            notes: {it's: a, 'a,b': '[', c: d}
            boxes:
              - {name: one}
              - name: two
                codes: [q]
            long:
              - aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
              - bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb
            lines: ["1\n2"]

            """;
        var value = Yaml.Parse<JsonNode>(Dense, "f");
        Assert.Equal(Dense, Yaml.Write(value, dense: true));
        Assert.True(JsonNode.DeepEquals(value, Yaml.Parse<JsonNode>(Yaml.Write(value), "f")));
        Assert.Equal("a: 1\nb: {c: 1.5, d: true}\n", Yaml.Write(new { A = 1, B = new { C = 1.50m, D = true } }, dense: true)); // the file itself is never one line
        Assert.Equal("a: 1\n", Yaml.Write(new { A = 1 }, dense: true));
    }

    // The right side is what PyYAML writes, with number-like texts quoted for readers of YAML 1.2 as well.
    [Theory]
    [InlineData("plain text", "plain text")]
    [InlineData("", "''")]
    [InlineData("07040", "'07040'")]
    [InlineData("1e5", "'1e5'")]
    [InlineData("1_000", "'1_000'")]
    [InlineData("12:30", "'12:30'")]
    [InlineData("0:7", "0:7")]
    [InlineData(".", ".")]
    [InlineData("2026-07-13", "'2026-07-13'")]
    [InlineData("Yes", "'Yes'")]
    [InlineData("=", "'='")]
    [InlineData("<<", "'<<'")]
    [InlineData("NULL", "'NULL'")]
    [InlineData("True", "'True'")]
    [InlineData("off", "'off'")]
    [InlineData("0x1F", "'0x1F'")]
    [InlineData("0b11", "'0b11'")]
    [InlineData("0o14", "'0o14'")]
    [InlineData("-.inf", "'-.inf'")]
    [InlineData("2026-7-3 9:30:00", "'2026-7-3 9:30:00'")]
    [InlineData("it's", "it's")]
    [InlineData("'quoted'", "'''quoted'''")]
    [InlineData("- item", "'- item'")]
    [InlineData("-item", "-item")]
    [InlineData("a: b", "'a: b'")]
    [InlineData("a:b", "a:b")]
    [InlineData("a #b", "'a #b'")]
    [InlineData("a#b", "a#b")]
    [InlineData("#a", "'#a'")]
    [InlineData("ends with a space ", "'ends with a space '")]
    [InlineData("tab\there", "\"tab\\there\"")]
    [InlineData("Été 日本 …", "Été 日本 …")]
    [InlineData("\U0001f3a8", "\U0001f3a8")]
    [InlineData("\U0001f3a8\t", "\"\\U0001F3A8\\t\"")]
    [InlineData("two\nlines", "|-\n  two\n  lines")]
    [InlineData("two\nlines\n", "|\n  two\n  lines")]
    [InlineData(" two\nlines", "|2-\n   two\n  lines")]
    [InlineData("a \nb", "\"a \\nb\"")]
    [InlineData("a\n b", "|-\n  a\n   b")]
    public void A_text_is_quoted_only_where_it_must_be(string text, string yaml)
    {
        Assert.Equal($"k: {yaml}\n", Yaml.Write(new JsonObject { ["k"] = text }));
        Assert.Equal(text, Yaml.Parse<IReadOnlyDictionary<string, string>>($"k: {yaml}\n", "f")["k"]);
    }

    [Fact]
    public void A_key_that_our_reader_would_misread_is_quoted()
    {
        var notes = new Dictionary<string, string>(StringComparer.Ordinal) { ["2 * 3"] = "2 * 3", ["b"] = "c" };
        var yaml = Yaml.Write(notes);
        Assert.Equal("'2 * 3': 2 * 3\nb: c\n", yaml);
        Assert.Equal(notes, Yaml.Parse<IReadOnlyDictionary<string, string>>(yaml, "f"));
    }

    [Fact]
    public void Lists_stand_indented_under_their_key_and_long_keys_behind_a_question_mark()
    {
        var longest = new string('k', 123);
        var value = JsonNode.Parse($$$"""{"a":[{"b":1,"c":[2.50,[]]},{}],"d":{"e":null,"f":true},"{{{longest}}}":["x"]}""");
        Assert.Equal($"""
            a:
              - b: 1
                c:
                  - 2.50
                  - []
              - {"{}"}
            d:
              e: null
              f: true
            ? {longest}
            : - x

            """.ReplaceLineEndings("\n"), Yaml.Write(value));
    }

    [Fact]
    public void A_header_stands_above_as_comments() =>
        Assert.Equal("# Made by a program.\n#\n# Do not edit.\nname: a\n", Yaml.Write(new Box("a"), "Made by a program.\n\nDo not edit."));

    [Fact]
    public void What_says_nothing_is_left_out_and_a_price_has_its_point() =>
        Assert.Equal("name: a\npriceGbp: 12.0\n", Yaml.Write(new Priced("a") { PriceGbp = 12m }));

    [Fact]
    public void An_empty_list_is_written_where_the_key_is_required() =>
        Assert.Equal("boxes: []\n", Yaml.Write(new Shelf { Boxes = [] }));

    [Theory]
    [InlineData("a\n\n", "k: |+\n  a\n\n...\n")]
    [InlineData("a\n", "k: |\n  a\n")]
    public void Empty_lines_at_the_very_end_belong_to_the_text_only_before_three_dots(string text, string yaml)
    {
        var value = new Dictionary<string, string>(StringComparer.Ordinal) { ["k"] = text };
        Assert.Equal(yaml, Yaml.Write(value));
        Assert.Equal(value, Yaml.Parse<IReadOnlyDictionary<string, string>>(yaml, "f"));
    }

    private sealed record Shelf
    {
        public required IReadOnlyList<string> Boxes { get; init; }
    }

    private sealed record Priced(string Name)
    {
        public decimal? PriceGbp { get; init; }
        public decimal? PriceEur { get; init; }
        public IReadOnlyList<string> Codes { get; init; } = [];
        public IReadOnlyDictionary<string, string> Notes { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
    }
}
