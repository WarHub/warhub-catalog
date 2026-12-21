using WarHub.Catalog.Publish;

namespace WarHub.Catalog.Publish.Tests;

/// <summary>
/// Paint ids are stored in the archive and published verbatim (the rule that mints them lives in
/// WarHub.CatalogStore.PaintIds; see its tests). The publisher computes no id, so a record it
/// cannot publish under a valid stored id fails the build rather than being given one.
/// </summary>
public sealed class StoredPaintIdTests
{
    private static PaintYaml Paint(string name, string set, string hex, string? id, string? code = null) => new()
    {
        Name = name,
        Id = id,
        ProductCode = code,
        Category = "paint",
        Status = "current",
        Availability = "unknown",
        Details = new PaintDetailsYaml { Set = set, Hex = hex },
    };

    private static BrandFile Brand(string slug, params PaintYaml[] paints) =>
        new() { BrandSlug = slug, Brand = slug, Paints = [.. paints] };

    private static List<string> PublishedIds(params BrandFile[] brands)
    {
        string dist = Path.Combine(Path.GetTempPath(), "warhub-paint-ids", Guid.NewGuid().ToString("N"));
        try
        {
            var writer = new CatalogWriter(dist, SchemaValidator.LoadFrom(Path.Combine(AppContext.BaseDirectory, "schema")));
            var prov = new Provenance { Version = "id-test", GeneratedAt = "2026-12-20T00:00:00Z", Repo = "WarHub/warhub-catalog" };
            PaintBuilder.Build(brands, null, prov, writer);
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dist, "paints.json")));
            return [.. doc.RootElement.GetProperty("paints").EnumerateArray().Select(p => p.GetProperty("id").GetString()!)];
        }
        finally
        {
            if (Directory.Exists(dist))
                Directory.Delete(dist, recursive: true);
        }
    }

    [Fact]
    public void A_stored_id_is_published_verbatim_even_where_the_old_rule_would_have_qualified_it()
    {
        // The Technical pot was alone when its id was stored, so it kept the bare id; the Contrast
        // reformulation arrived later and was minted qualified. Recomputing would have taken the
        // bare id away from the record consumers already hold it for.
        Assert.Equal(
            ["citadel-colour/hexwraith-flame", "citadel-colour/hexwraith-flame-contrast"],
            PublishedIds(Brand("citadel-colour",
                Paint("Hexwraith Flame", "Technical", "#29A236", "citadel-colour/hexwraith-flame"),
                Paint("Hexwraith Flame", "Contrast", "#2AA337", "citadel-colour/hexwraith-flame-contrast"))));
    }

    [Theory]
    [InlineData(null, "no stored id")]
    [InlineData("citadel-colour/Abaddon_Black", "does not match")]
    // `$` in .NET also matches before a final "\n", and JsonSchema.Net matches the schema pattern
    // the same way, so this id used to pass both checks and publish verbatim.
    [InlineData("citadel-colour/abaddon-black\n", "does not match")]
    [InlineData("vallejo/abaddon-black", "is not prefixed by its brand slug 'citadel-colour/'")]
    public void A_record_without_a_valid_stored_id_fails_the_build(string? id, string expected)
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => PaintBuilder.Assemble(
            [Brand("citadel-colour", Paint("Abaddon Black", "Base", "#000000", id, code: "C1"))], null));

        Assert.Contains("paints/brands/citadel-colour.yaml: 'Abaddon Black' [Base] C1", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void An_id_held_by_two_records_fails_the_build()
    {
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => PaintBuilder.Assemble(
            [Brand("citadel-colour",
                Paint("Abaddon Black", "Base", "#000000", "citadel-colour/abaddon-black"),
                Paint("Abaddon Black", "Air", "#000000", "citadel-colour/abaddon-black"))], null));

        Assert.Contains("duplicate paint id 'citadel-colour/abaddon-black'", ex.Message);
    }

    [Fact]
    public void A_natural_key_repeat_fails_the_build_instead_of_dropping_a_record()
    {
        // Dropping the repeat cost nothing while ids were recomputed; with stored ids the dropped
        // record's id would silently leave the catalog.
        InvalidOperationException ex = Assert.Throws<InvalidOperationException>(() => PaintBuilder.Assemble(
            [Brand("vallejo",
                Paint("Black", "Model Color", "#000000", "vallejo/black", code: "70.950"),
                Paint("Black", "Model Color", "#000000", "vallejo/black-again", code: "70.950"))], null));

        Assert.Contains("'Black' [Model Color] 70.950 appears twice", ex.Message);
    }
}
