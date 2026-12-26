using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Publish.Tests;

public sealed partial class DistTests
{
    private static readonly Dist Dist = Publisher.Run(Sample.Inputs, Sample.Provenance);

    /// <summary>The folder dist/ beside this test is what readers get for the sample. After a wanted change, copy the new one over it.</summary>
    [Fact]
    public void The_sample_is_published_as_it_always_was()
    {
        var expected = Path.Combine(AppContext.BaseDirectory, "dist");
        var actual = Path.Combine(AppContext.BaseDirectory, "dist-made");
        if (Directory.Exists(actual)) Directory.Delete(actual, recursive: true);
        foreach (var (path, text) in Dist.Files.Where(file => file.Kind != "schema").Select(AsText))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(actual, path))!);
            File.WriteAllText(Path.Combine(actual, path), text);
        }
        Assert.Equal(Files(expected), Files(actual));
        foreach (var path in Files(expected))
            Assert.True(File.ReadAllText(Path.Combine(expected, path)) == File.ReadAllText(Path.Combine(actual, path)), $"{path} differs: compare {expected} with {actual}");
    }

    [Fact]
    public void The_order_of_the_records_in_their_files_changes_nothing()
    {
        var inputs = Sample.Inputs;
        var reversed = inputs with
        {
            Products = [.. inputs.Products.Reverse()],
            Brands = [.. inputs.Brands.Reverse().Select(brand => brand with { Paints = [.. brand.Paints.Reverse()] })],
            Equivalences = inputs.Equivalences with { Equivalences = [.. inputs.Equivalences.Equivalences.Reverse()] },
            SetContents = inputs.SetContents.ToDictionary(file => file.Key, file => file.Value with { Sets = file.Value.Sets.Reverse().ToDictionary(StringComparer.Ordinal) }, StringComparer.Ordinal),
        };
        Assert.Equal(Dist.Files.Select(file => (file.Path, Convert.ToHexString(file.Content))), Publisher.Run(reversed, Sample.Provenance).Files.Select(file => (file.Path, Convert.ToHexString(file.Content))));
    }

    /// <summary>They do so even where what they hang on, a game or a brand, stands in another order.</summary>
    [Fact]
    public void Settings_brands_before_and_paints_stand_by_their_own_keys()
    {
        var games = Sample.Inputs.Taxonomy.Games.ToDictionary(StringComparer.Ordinal);
        games["far-future"] = games["far-future"] with { Setting = "old-war" };
        var second = Sample.Inputs.Brands.Single(brand => brand.BrandSlug == "oldtone") with { BrandSlug = "oldtone-2", Paints = [Sample.Inputs.Brands.Single(brand => brand.BrandSlug == "vale").Paints[1] with { Id = "oldtone-2/moss" }] };
        var catalog = PublishedCatalog.Of(Sample.Inputs with
        {
            Brands = [second, .. Sample.Inputs.Brands],
            Taxonomy = new(Sample.Inputs.Taxonomy.Makers) { Games = games, Settings = Sample.Inputs.Taxonomy.Settings, Factions = Sample.Inputs.Taxonomy.Factions },
        });
        Assert.Equal("far-future old-war", string.Join(' ', catalog.Settings.Select(setting => setting.Key)));
        Assert.Equal("oldtone oldtone-2", string.Join(' ', catalog.Brands.Single(part => part.Brand.Key == "brightone").Brand.Predecessors));
        Assert.Equal("oldtone-2/moss oldtone/ash", string.Join(' ', catalog.Paints.Select(paint => paint.Id).Where(id => id.StartsWith("oldtone", StringComparison.Ordinal))));
    }

    [Fact]
    public void A_paint_knows_a_product_by_any_of_its_barcodes() =>
        Assert.Equal("brightone/B-10", string.Join(' ', PublishedCatalog.Of(Sample.WithPaint("vale/moss", paint => paint with { Ean = "2000000000107", AdditionalEans = ["2000000000060"] }))
            .Paints.Single(paint => paint.Id == "vale/moss").ProductIds));

    [Fact]
    public void A_paint_without_a_colour_does_not_say_where_it_is_from()
    {
        var paint = PublishedCatalog.Of(Sample.WithPaint("brightone/matt-varnish", paint => paint with { Details = paint.Details with { HexBasis = HexBasis.Override } })).Paints.Single(paint => paint.Id == "brightone/matt-varnish");
        Assert.Null(paint.Hex);
        Assert.Null(paint.HexBasis);
    }

    [Fact]
    public void A_catalog_that_was_not_released_names_no_commit_release_or_page()
    {
        var files = Publisher.Run(Sample.Inputs, Sample.Provenance with { GitCommit = null, ReleaseTag = null, PageBaseUrl = null }).Files;
        foreach (var path in (string[])["products.json", "manifest.json"])
        {
            var document = JsonDocument.Parse(files.Single(file => file.Path == path).Content).RootElement;
            Assert.False(document.TryGetProperty("gitCommit", out _));
            Assert.Equal("""{"repo":"WarHub/warhub-catalog"}""", document.GetProperty("source").GetRawText());
        }
        Assert.DoesNotContain("gitCommit", Tables(files.Single(file => file.Kind == "sqlite").Content), StringComparison.Ordinal);
    }

    [Fact]
    public void Of_a_document_with_many_faults_ten_are_told() =>
        Assert.Equal(10, Schemas.Faults("paints.json", "paint-catalog", Encoding.UTF8.GetBytes($$"""{"paints":[{{string.Join(',', Enumerable.Repeat("{}", 11))}}]}""")).Count);

    [Fact]
    public void The_manifest_has_the_size_and_the_hash_of_every_other_file()
    {
        Assert.Equal(Dist.Files.SkipLast(1).Select(file => (file.Path, file.Content.Length, Convert.ToHexStringLower(SHA256.HashData(file.Content)))),
            Dist.Manifest.Files.Select(entry => (entry.Path, entry.Bytes, entry.Sha256)));
        Assert.Equal("manifest.json", Dist.Files[^1].Path);
        Assert.Empty(Schemas.Faults("manifest.json", "manifest", Dist.Files[^1].Content));
    }

    /// <summary>Schemas allow fields they do not name, so that readers may be older than the catalog. A field without a word in them is a mistake here.</summary>
    [Fact]
    public void The_schemas_name_the_fields_that_are_published_and_no_others()
    {
        var schemas = Schemas.Files.ToDictionary(file => file.Key, file => JsonDocument.Parse(file.Value).RootElement, StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Dist.Files.Where(file => file.Path.EndsWith(".json", StringComparison.Ordinal) && file.Kind != "schema"))
        {
            var schema = Schemas.PathOf(file.Kind);
            Walk(JsonDocument.Parse(file.Content).RootElement, schemas[schema], schemas[schema], schema, seen);
        }
        Assert.Equal(schemas.SelectMany(schema => Named(schema.Value, schema.Key)).Order(StringComparer.Ordinal), seen.Order(StringComparer.Ordinal));
    }

    private static void Walk(JsonElement value, JsonElement schema, JsonElement root, string place, HashSet<string> seen)
    {
        if (schema.TryGetProperty("$ref", out var target))
        {
            var name = target.GetString()!.Split('/')[^1];
            Walk(value, root.GetProperty("$defs").GetProperty(name), root, $"{place[..(place.IndexOf(".json", StringComparison.Ordinal) + 5)]}#{name}", seen);
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray()) Walk(item, schema.GetProperty("items"), root, place, seen);
        }
        else if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var field in value.EnumerateObject())
                if (schema.TryGetProperty("properties", out var fields) && fields.TryGetProperty(field.Name, out var named))
                {
                    seen.Add($"{place}.{field.Name}");
                    Walk(field.Value, named, root, $"{place}.{field.Name}", seen);
                }
                else Walk(field.Value, schema.TryGetProperty("additionalProperties", out var any) ? any : throw new InvalidOperationException($"{place} does not name {field.Name}"), root, place, seen);
        }
    }

    private static IEnumerable<string> Named(JsonElement schema, string place)
    {
        if (schema.TryGetProperty("$defs", out var parts))
            foreach (var part in parts.EnumerateObject())
                foreach (var name in Named(part.Value, $"{place}#{part.Name}")) yield return name;
        if (schema.TryGetProperty("properties", out var fields))
            foreach (var field in fields.EnumerateObject())
            {
                yield return $"{place}.{field.Name}";
                foreach (var name in Named(field.Value, $"{place}.{field.Name}")) yield return name;
            }
        foreach (var inner in (string[])["items", "additionalProperties"])
            if (schema.TryGetProperty(inner, out var each) && each.ValueKind == JsonValueKind.Object)
                foreach (var name in Named(each, place)) yield return name;
    }

    private static List<string> Files(string folder) =>
        [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(folder, path)).Order(StringComparer.Ordinal)];

    /// <summary>The database as text. The manifest without sizes and hashes, which another build of SQLite would change.</summary>
    private static (string Path, string Text) AsText(DistFile file) => file.Kind switch
    {
        "sqlite" => ("catalog.sqlite.txt", Tables(file.Content)),
        "manifest" => (file.Path, SizeAndHash().Replace(Encoding.UTF8.GetString(file.Content), "\"bytes\":\"*\"")),
        _ => (file.Path, Encoding.UTF8.GetString(file.Content)),
    };

    private static string Tables(byte[] database)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "sample.sqlite");
        File.WriteAllBytes(path, database);
        using var connection = new SqliteConnection($"Data Source={path};Pooling=False;Mode=ReadOnly");
        connection.Open();
        var text = new StringBuilder();
        foreach (var table in Rows(connection, "SELECT name, sql FROM sqlite_master WHERE type = 'table' ORDER BY rowid").ToList())
        {
            text.Append(table[1]).Append('\n');
            foreach (var row in Rows(connection, $"SELECT * FROM {table[0]} ORDER BY rowid")) text.AppendJoin('|', row).Append('\n');
        }
        return text.ToString();
    }

    private static IEnumerable<string[]> Rows(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        while (reader.Read())
            yield return [.. Enumerable.Range(0, reader.FieldCount).Select(column => reader.GetValue(column) switch
            {
                DBNull => "NULL",
                double number => JsonSerializer.Serialize(number) is var written && written.Contains('.', StringComparison.Ordinal) ? written : $"{written}.0",
                var value => Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!,
            })];
    }

    [GeneratedRegex("\"bytes\":[0-9]+,\"sha256\":\"[0-9a-f]{64}\"")]
    private static partial Regex SizeAndHash();
}
