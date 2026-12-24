using WarHub.PaintCatalog.Tool.Models;
using WarHub.PaintCatalog.Tool.Reconcile;
using Xunit;

namespace WarHub.PaintCatalog.Tool.Tests.Reconcile;

public class PaintRecordMapperTests
{
    private static Paint P(bool discontinued = false) => new()
    {
        Name = "Retributor Armour", ProductCode = "AURIC-1", Set = "Base",
        R = 138, G = 110, B = 62, Hex = "#8A6E3E", VolumeMl = 12,
        Packaging = "pot", Ean = "5011921027330", IsDiscontinued = discontinued,
        Type = "Base", Finish = "Metallic", ImageUrl = "https://img/x.jpg",
    };

    [Fact]
    public void ToRecord_SetsSharedCore_AndNestsDetails()
    {
        PaintRecord r = PaintRecordMapper.ToRecord(P());
        Assert.Equal("Retributor Armour", r.Name);
        Assert.Equal("paint", r.Category);
        Assert.Equal("current", r.Status);
        Assert.Equal("unknown", r.Availability);
        Assert.Null(r.FirstSeen);                 // reconciler stamps it
        Assert.Equal("AURIC-1", r.ProductCode);
        Assert.Equal("5011921027330", r.Ean);
        Assert.Equal("https://img/x.jpg", r.ImageUrl);
        Assert.Equal("Base", r.Details.Set);
        Assert.Equal(12, r.Details.VolumeMl);
        Assert.Equal("pot", r.Details.Container);  // renamed from Packaging
        Assert.Equal("Metallic", r.Details.Finish);
    }

    [Fact]
    public void ToRecord_Discontinued_MapsLifecycle()
    {
        PaintRecord r = PaintRecordMapper.ToRecord(P(discontinued: true));
        Assert.Equal("discontinued", r.Status);
        Assert.Equal("out_of_stock", r.Availability);
    }

    [Fact]
    public void ToRecord_CarriesPricesAndLineage()
    {
        Paint p = P() with
        {
            PriceGbp = 3.30m, PriceUsd = 5.60m, PriceEur = 4.40m, PriceCad = 7.25m,
            SupersededBy = "citadel-colour/retributor-armour-contrast",
            Supersedes = ["citadel-colour/shining-gold"],
        };
        PaintRecord r = PaintRecordMapper.ToRecord(p);

        Assert.Equal(3.30m, r.PriceGbp);
        Assert.Equal(5.60m, r.PriceUsd);
        Assert.Equal(4.40m, r.PriceEur);
        Assert.Equal(7.25m, r.PriceCad);
        Assert.Equal("citadel-colour/retributor-armour-contrast", r.SupersededBy);
        Assert.Equal(["citadel-colour/shining-gold"], r.Supersedes);
    }

    [Fact]
    public void Role_SurvivesBothDirections()
    {
        // The archival record is what gets written and what the equivalence pass reads back
        // through ToPaint; a role that fell off either hop would quietly reappear as absent.
        PaintRecord r = PaintRecordMapper.ToRecord(P() with { Role = "varnish", Colourless = true });
        Assert.Equal("varnish", r.Role);
        Assert.True(r.Colourless);

        Paint back = PaintRecordMapper.ToPaint(r);
        Assert.Equal("varnish", back.Role);
        Assert.True(back.Colourless);

        Assert.Null(PaintRecordMapper.ToRecord(P()).Role);   // unstated stays unstated
    }

    [Fact]
    public void Id_SurvivesBothDirections()
    {
        // OverrideApplier.ApplyToArchived round-trips every unseen and archive-only record through
        // the working shape on every run; an id that fell off either hop would be re-minted --
        // possibly as a different value -- on the next run.
        PaintRecord r = PaintRecordMapper.ToRecord(P() with { Id = "citadel-colour/retributor-armour" });
        Assert.Equal("citadel-colour/retributor-armour", r.Id);
        Assert.Equal("citadel-colour/retributor-armour", PaintRecordMapper.ToPaint(r).Id);
        Assert.Null(PaintRecordMapper.ToRecord(P()).Id);   // no source produces one
    }

    /// <summary>
    /// THE MAPPER IS LOSSLESS, BY REFLECTION: every property of the record (and of its details,
    /// SKUs and gradient) is given a value, mapped to the working shape and back, and must come
    /// back identical. A field added to PaintRecord and not to Paint and the mapper fails here --
    /// it used to be erased silently from every unseen and archive-only record, every run
    /// (OverrideApplier.ApplyToArchived).
    /// </summary>
    [Fact]
    public void RecordToPaintToRecord_IsLossless_ForEveryField()
    {
        var record = (PaintRecord)Populate(typeof(PaintRecord), "r");
        AssertEveryPropertySet(record);

        Assert.Equal(Yaml(record), Yaml(PaintRecordMapper.ToRecord(PaintRecordMapper.ToPaint(record))));

        // ...whatever the status: the flag the working shape derives always agrees on the way back.
        foreach (string status in new[] { "current", "upcoming", "suspected-discontinued", "discontinued" })
        {
            PaintRecord r = record with { Status = status };
            Assert.Equal(Yaml(r), Yaml(PaintRecordMapper.ToRecord(PaintRecordMapper.ToPaint(r))));
        }
    }

    [Fact]
    public void PaintToRecordToPaint_IsLossless_ForEveryField()
    {
        // A status the flag agrees with: the one combination a working paint can carry both of
        // without one overruling the other (see the next test).
        var paint = (Paint)Populate(typeof(Paint), "p") with { Status = "discontinued", IsDiscontinued = true };
        AssertEveryPropertySet(paint);

        Assert.Equal(Yaml(paint), Yaml(PaintRecordMapper.ToPaint(PaintRecordMapper.ToRecord(paint))));
    }

    [Theory]
    [InlineData(null, false, "current", "unknown")]
    [InlineData(null, true, "discontinued", "out_of_stock")]
    [InlineData("discontinued", true, "discontinued", "out_of_stock")]
    [InlineData("suspected-discontinued", true, "suspected-discontinued", "unknown")]
    public void ToRecord_DerivesTheAvailabilityOfAFreshPaint(string? status, bool discontinued, string expected, string availability)
    {
        PaintRecord r = PaintRecordMapper.ToRecord(P() with { Status = status, Availability = null, IsDiscontinued = discontinued });
        Assert.Equal((expected, availability), (r.Status, r.Availability));
    }

    [Fact]
    public void ToRecord_KeepsTheCarriedStatus_UnlessTheFlagWasFlipped()
    {
        Paint archived = PaintRecordMapper.ToPaint(PaintRecordMapper.ToRecord(P()) with
        {
            Status = "suspected-discontinued", Availability = "unknown",
            StatusBasis = "absent-from-gw-storefront", StatusDate = "2026-11-29",
        });
        Assert.True(archived.IsDiscontinued);

        // Untouched: the archived status, its basis and date, and availability come back as they were.
        PaintRecord kept = PaintRecordMapper.ToRecord(archived);
        Assert.Equal(("suspected-discontinued", "unknown"), (kept.Status, kept.Availability));
        Assert.Equal(("absent-from-gw-storefront", "2026-11-29"), (kept.StatusBasis, kept.StatusDate));

        // An override cleared the flag: the flag wins, exactly as on the fresh path, and the
        // storefront no longer decides the status -- the override does.
        PaintRecord flipped = PaintRecordMapper.ToRecord(archived with { IsDiscontinued = false });
        Assert.Equal(("current", "unknown"), (flipped.Status, flipped.Availability));
        Assert.Equal("override", flipped.StatusBasis);
        Assert.Null(flipped.StatusDate);

        // And the other way round, on a record no roster decides: it gains no basis.
        PaintRecord ended = PaintRecordMapper.ToRecord(
            archived with { Status = "current", StatusBasis = null, StatusDate = null, IsDiscontinued = true });
        Assert.Equal(("discontinued", "out_of_stock"), (ended.Status, ended.Availability));
        Assert.Null(ended.StatusBasis);
    }

    private static string Yaml(object value) => WarHub.CatalogStore.CatalogSerializer.CreateSerializer().Serialize(value);

    private static object Populate(Type type, string path)
    {
        object instance = Activator.CreateInstance(type)!;
        foreach (System.Reflection.PropertyInfo property in type.GetProperties())
            property.SetValue(instance, Sample(property.PropertyType, $"{path}.{property.Name}"));
        return instance;
    }

    private static object Sample(Type type, string path)
    {
        Type t = Nullable.GetUnderlyingType(type) ?? type;
        int n = path.Sum(c => c) % 900 + 100;
        if (t == typeof(string)) return path;
        if (t == typeof(int)) return n;
        if (t == typeof(double)) return n / 1000.0;
        if (t == typeof(decimal)) return n / 100m;
        if (t == typeof(bool)) return true;
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>))
        {
            var list = (System.Collections.IList)Activator.CreateInstance(t)!;
            list.Add(Sample(t.GetGenericArguments()[0], path + "[0]"));
            list.Add(Sample(t.GetGenericArguments()[0], path + "[1]"));
            return list;
        }
        return Populate(t, path);
    }

    private static void AssertEveryPropertySet(object value)
    {
        foreach (System.Reflection.PropertyInfo property in value.GetType().GetProperties())
        {
            object? v = property.GetValue(value);
            Assert.True(v is not null, $"{value.GetType().Name}.{property.Name} was not populated");
            if (v is PaintDetails or PaintGradient)
                AssertEveryPropertySet(v);
        }
    }

    [Fact]
    public void ToRecord_EmptyLineageAndPrice_StayNull_SoTheKeysAreOmitted()
    {
        PaintRecord r = PaintRecordMapper.ToRecord(P() with { Supersedes = [] });
        Assert.Null(r.Supersedes);      // never an empty list -> omitted from the archive YAML
        Assert.Null(r.SupersededBy);
        Assert.Null(r.PriceGbp);
        Assert.Null(r.PriceCad);
    }
}
