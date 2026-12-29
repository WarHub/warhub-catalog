using WarHub.Catalog.Core;
using static WarHub.Catalog.Paints.Tests.Small;

namespace WarHub.Catalog.Paints.Tests;

public class LivenessTests
{
    private const string Red = "acme/base|red|a1|#ff0000";

    private static LivenessFile Ledger(int redMissed, int paints = 1) => new()
    {
        SchemaVersion = 1,
        Sources = new Dictionary<string, BrandLiveness>(StringComparer.Ordinal) { ["acme"] = new(Yesterday, Yesterday, LastRunSucceeded: true, paints) },
        Records = new Dictionary<string, PaintLiveness>(StringComparer.Ordinal) { [Red] = new(Yesterday, redMissed), ["acme/base|gone|a9|"] = new(Yesterday, 7) },
    };

    [Theory]
    [InlineData(0, 1, Status.Current)]
    [InlineData(1, 2, Status.Current)]
    [InlineData(2, 3, Status.SuspectedDiscontinued)]
    [InlineData(3, 4, Status.Current)] // Someone has looked at it since, or it would still be under suspicion.
    public void A_paint_that_is_missing_the_third_time_comes_under_suspicion(int before, int after, Status status)
    {
        var small = new Small { Upstream = ["Blue|B1|Base|#0000FF"], Published = [Was("acme/red", "Red", code: "A1", hex: "#FF0000")], Liveness = Ledger(before) };
        Assert.Equal(status, small["acme/red"].Status);
        var ledger = small.Catalog.Liveness!;
        Assert.Equal([KeyValuePair.Create(Red, new PaintLiveness(Yesterday, after))], ledger.Records.ToList());
        Assert.Equal(new BrandLiveness(Today, Today, LastRunSucceeded: true, 1), ledger.Sources["acme"]);
    }

    [Fact]
    public void A_paint_that_is_gone_does_not_come_under_suspicion_and_other_brands_keep_their_counts()
    {
        var ledger = Ledger(2);
        ledger = ledger with { Records = new Dictionary<string, PaintLiveness>(ledger.Records, StringComparer.Ordinal) { ["acme-two/base|red||"] = new(Yesterday, 1) } };
        var small = new Small { Upstream = ["Blue|B1|Base|#0000FF"], Published = [Was("acme/red", "Red", code: "A1", hex: "#FF0000") with { Status = Status.Discontinued }], Liveness = ledger };
        Assert.Equal(Status.Discontinued, small["acme/red"].Status);
        Assert.Equal(1, small.Catalog.Liveness!.Records["acme-two/base|red||"].MissStreak);
    }

    [Fact]
    public void A_brand_of_which_no_source_names_a_paint_is_not_counted()
    {
        var small = new Small { Published = [Was("acme/red", "Red")], Liveness = Ledger(0) with { Sources = new Dictionary<string, BrandLiveness>(StringComparer.Ordinal) } };
        _ = small.Catalog;
        Assert.Empty(small.Catalog.Liveness!.Sources);
    }

    [Fact]
    public void A_paint_that_is_missed_for_the_first_time_was_last_seen_in_the_last_good_run()
    {
        var ledger = Ledger(0) with { Records = new Dictionary<string, PaintLiveness>(StringComparer.Ordinal) };
        var small = new Small { Upstream = ["Blue|B1|Base|#0000FF"], Published = [Was("acme/red", "Red", code: "A1", hex: "#FF0000")], Liveness = ledger };
        Assert.Equal([KeyValuePair.Create(Red, new PaintLiveness(Yesterday, 1))], small.Catalog.Liveness!.Records.ToList());
    }

    [Fact]
    public void A_paint_that_is_listed_again_is_free_of_suspicion()
    {
        var small = new Small { Upstream = ["Red|A1|Base|#FF0000"], Published = [Was("acme/red", "Red", code: "A1", hex: "#FF0000") with { Status = Status.SuspectedDiscontinued }], Liveness = Ledger(5) };
        Assert.Equal(Status.Current, small.Paint.Status);
        Assert.Empty(small.Catalog.Liveness!.Records);
    }

    [Fact]
    public void A_list_that_lost_more_than_half_of_its_paints_is_broken_and_counts_for_nothing()
    {
        Paint[] published = [Was("acme/red", "Red", code: "A1", hex: "#FF0000")];
        var broken = new Small { Upstream = ["Blue|B1|Base|#0000FF"], Published = published, Liveness = Ledger(2, paints: 3) };
        Assert.Equal(Status.Current, broken["acme/red"].Status);
        Assert.Equal(new BrandLiveness(Today, Yesterday, LastRunSucceeded: false, 3), broken.Catalog.Liveness!.Sources["acme"]);
        Assert.Equal(2, broken.Catalog.Liveness.Records[Red].MissStreak);
        Assert.Equal(Status.SuspectedDiscontinued, new Small { Upstream = ["Blue|B1|Base|#0000FF"], Published = published, Liveness = Ledger(2, paints: 2) }["acme/red"].Status);
    }

    [Fact]
    public void A_check_counts_nothing()
    {
        var small = new Small { Upstream = ["Red|A1|Base|#FF0000"] };
        Assert.Null(small.Catalog.Liveness);
    }

    [Fact]
    public void A_roster_is_not_counted()
    {
        var small = new Small { New = [Release("n1/12ml", "Blue")], Liveness = Ledger(0) };
        Assert.Equal(["acme"], small.Catalog.Liveness!.Sources.Keys.ToList());
    }
}
