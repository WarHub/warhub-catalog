using System.Linq;
using WarHub.PaintCatalog.Tool.Models;
using Xunit;

namespace WarHub.PaintCatalog.Tool.Tests.Models;

public class PaintRecordSchemaTests
{
    [Fact]
    public void PaintRecord_TopLevel_FieldOrder()
    {
        // `SoldSeparately` sits with `Status`/`Availability` because it is the same KIND of fact
        // -- how you can obtain this pot -- and property order here IS the on-disk key order, so a
        // reader meets the three together. It is deliberately not folded INTO either of them: both
        // are free strings every consumer filters on, and a new value there would silently exclude
        // the set-exclusive records the field exists to keep reachable.
        //
        // `Colourless` sits beside it for the same reason and reads as the same kind of fact --
        // what this product IS -- and, like SoldSeparately, is a sibling rather than a new value
        // inside an existing string field, so an unaware consumer is unaffected.
        //
        // `Role` sits right after `Colourless` because the two are one fact stated twice (a
        // varnish, medium or cleaner has no colour) and RoleInvariant holds them together; a
        // reader of the YAML meets the flag and its reason on adjacent lines.
        //
        // `Id` sits right after `Name` so `- name:` stays each record's first YAML line: the
        // CLI tests' record scanners (and a human reading a diff) find a record by that line.
        //
        // The #252 fields follow the facts they qualify: a status's basis and date right after
        // it; the release's own dates and identities (introduced, releaseKey, lineage,
        // formerNames, formerIds) after firstSeen; its SKU history after the barcodes it explains.
        string[] expected =
        [
            "Name", "Id", "Category", "Status", "StatusBasis", "StatusDate", "Availability", "SoldSeparately",
            "Colourless", "Role", "FirstSeen", "Introduced", "ReleaseKey", "Lineage", "FormerNames",
            "FormerIds", "ProductCode", "Ean", "AdditionalEans", "Skus", "ImageUrl", "PriceGbp", "PriceUsd", "PriceEur",
            "PriceCad", "Supersedes", "SupersededBy", "Details",
        ];
        string[] actual = typeof(PaintRecord).GetProperties().Select(p => p.Name).ToArray();
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void BrandArchive_FieldOrder()
    {
        // The brand's own lifecycle sits with its name; `retiredIds` precedes `paints` so a
        // brand's id history reads before its records.
        string[] expected =
            ["Brand", "BrandSlug", "Status", "RenamedOn", "SucceededBy", "Source", "License", "RetiredIds", "Paints"];
        string[] actual = typeof(BrandArchive).GetProperties().Select(p => p.Name).ToArray();
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void PaintSku_PaintGradient_And_GradientStop_FieldOrder()
    {
        Assert.Equal(["Code", "Ean", "Region", "Introduced", "Withdrawn"],
            typeof(PaintSku).GetProperties().Select(p => p.Name));
        Assert.Equal(["Axis", "Stops"], typeof(PaintGradient).GetProperties().Select(p => p.Name));
        Assert.Equal(["Pos", "Hex"], typeof(GradientStop).GetProperties().Select(p => p.Name));
    }

    [Fact]
    public void PaintDetails_FieldOrder()
    {
        // `WeightG` sits immediately after `VolumeMl` because the two are the same fact measured
        // two ways and the archive YAML should read that way; `container` follows both, as the
        // vessel the contents are in. The colour facts (the hex's basis, gradient, family, tone
        // group and tone) follow the hex they describe. Property order here IS the on-disk key order.
        string[] expected =
        [
            "Set", "R", "G", "B", "Hex", "HexBasis", "Gradient", "ColourFamily", "ColourGroup", "Tone",
            "VolumeMl", "WeightG", "Container", "Type", "Finish",
        ];
        string[] actual = typeof(PaintDetails).GetProperties().Select(p => p.Name).ToArray();
        Assert.Equal(expected, actual);
    }

    /// <summary>
    /// `soldSeparately` is a TRI-STATE and the whole design rests on that: null means no source
    /// said, `false` means a source stated the pot is set-exclusive, and those are different
    /// claims. A non-nullable bool would read every silence as "not sold separately", turning
    /// 8,460 absences into assertions -- measured 2026-08-11: 8,461 committed records, of which
    /// exactly one states the field. So the nullability is a contract, not a style choice.
    /// </summary>
    /// <summary>
    /// Spec #252 section 2: every field the release model added is optional, so a record from a
    /// brand without manufacturer evidence writes none of them, and a list is never empty.
    /// </summary>
    [Fact]
    public void EveryReleaseField_IsNullable_AndListsAreLists()
    {
        string[] recordFields =
            ["StatusBasis", "StatusDate", "Introduced", "ReleaseKey", "Lineage", "FormerNames", "FormerIds", "Skus"];
        string[] detailFields = ["HexBasis", "Gradient", "ColourFamily", "ColourGroup", "Tone"];
        string[] brandFields = ["Status", "RenamedOn", "SucceededBy", "RetiredIds"];

        var nullability = new System.Reflection.NullabilityInfoContext();
        foreach ((Type type, string[] names) in new[]
            { (typeof(PaintRecord), recordFields), (typeof(PaintDetails), detailFields), (typeof(BrandArchive), brandFields) })
        {
            foreach (string name in names)
            {
                System.Reflection.PropertyInfo property = type.GetProperty(name)!;
                Assert.True(nullability.Create(property).WriteState == System.Reflection.NullabilityState.Nullable,
                    $"{type.Name}.{name} must be nullable");
                if (property.PropertyType.IsGenericType && Nullable.GetUnderlyingType(property.PropertyType) is null)
                    Assert.Equal(typeof(List<>), property.PropertyType.GetGenericTypeDefinition());
            }
        }
    }

    [Fact]
    public void SoldSeparately_IsNullable_SoAbsenceStaysDistinctFromFalse()
    {
        System.Reflection.PropertyInfo property =
            typeof(PaintRecord).GetProperty("SoldSeparately")!;
        Assert.Equal(typeof(bool?), property.PropertyType);

        // And it defaults to null, so a record written without mentioning it asserts nothing.
        var record = new PaintRecord
        {
            Name = "x",
            Category = "paint",
            Status = "current",
            Availability = "unknown",
            Details = new PaintDetails { Set = "s", R = 0, G = 0, B = 0, Hex = "" },
        };
        Assert.Null(record.SoldSeparately);
    }
}
