using WarHub.Catalog.Core;
using static WarHub.Catalog.Paints.Tests.SmallRoster;

namespace WarHub.Catalog.Paints.Tests;

public class SuccessorsTests
{
    private const string A = "99100000001", B = "99100000002", C = "99100000003";

    /// <summary>Each release that has a successor, as "set/size > set/size reason".</summary>
    private static List<string> Links(SmallRoster small)
    {
        return [.. small.Releases.Where(release => release.SupersededBy is not null).Select(release => $"{Short(release.ReleaseKey)} > {Short(release.SupersededBy!.ReleaseKey)} {release.SupersededBy.Reason}")];
        static string Short(string key) => key["gw:21-01/".Length..];
    }

    [Fact]
    public void A_new_code_leads_to_the_release_that_has_it()
    {
        Assert.Equal(["base/12ml > layer/12ml Range"], Links(new() { Trade = [Row(A, "BASE: RED (12ML)"), Row(B, "LAYER: RED (12ML)", replaces: [A])] }));
        Assert.Equal(["base/12ml > base/18ml Resize"], Links(new() { Register = [Recoded("2022-01-01", A, B, "RED (18ML)"), Inserted("2021-01-01", A)] }));
        // The code knows better than the days, by which the second size would follow the first.
        Assert.Equal(["base/12ml > base/24ml Resize", "base/18ml > base/24ml Resize"], Links(new()
        {
            Register = [Inserted("2020-01-01", A), Inserted("2021-01-01", B, "RED (18ML)"), Deleted("2021-06-01", B, "RED (18ML)"), Recoded("2022-01-01", A, C, "RED (24ML)")],
        }));
    }

    [Fact]
    public void A_code_that_goes_back_to_the_old_label_makes_nothing_older()
    {
        var small = new SmallRoster { Register = [Inserted("2020-01-01", A), Recoded("2026-03-09", A, B, "B: RED 12ML ROW X6"), Recoded("2026-03-23", B, A)] };
        Assert.Equal(["base/12ml > base/12ml Relabel"], Links(small));
        Assert.Empty(small.Refused);
    }

    [Fact]
    public void Two_successors_are_none_and_so_is_a_circle()
    {
        var two = new SmallRoster { Trade = [Row(A, "RED (12ML)"), Row(B, "RED (18ML)", replaces: [A]), Row(C, "RED (24ML)", replaces: [A])] };
        Assert.Empty(Links(two));
        Assert.Contains("citadel-colour gw:21-01/base/12ml got new codes as citadel-colour gw:21-01/base/18ml and as citadel-colour gw:21-01/base/24ml, so it has no successor", two.Refused, StringComparer.Ordinal);
        // The third leads into the circle and is not of it.
        var circle = new SmallRoster { Trade = [Row(A, "RED (12ML)", replaces: [B]), Row(B, "RED (18ML)", replaces: [A, C]), Row(C, "RED (24ML)")] };
        Assert.Equal(["base/24ml > base/18ml Resize"], Links(circle));
    }

    [Theory]
    [InlineData("2021-01-01", "2022-01-01", true)]
    [InlineData("2021-01-01", null, false)] // it is still sold beside the other
    [InlineData("2022-02-01", "2022-03-01", false)] // both began on one day
    public void Without_a_code_that_leads_there_a_size_follows_the_one_that_began_before_and_is_gone(string began, string? ended, bool follows)
    {
        var small = new SmallRoster { Register = [Inserted(began, A), .. ended is null ? Array.Empty<RegisterEvent>() : [Deleted(ended, A)], Inserted("2022-02-01", B, "BASE: RED (18ML)")] };
        Assert.Equal(follows ? ["base/12ml > base/18ml Resize"] : [], Links(small));
        Assert.Equal(follows ? [] : ["nothing says in which order these came: citadel-colour gw:21-01/base/12ml, citadel-colour gw:21-01/base/18ml"], small.Refused);
    }

    [Theory]
    [InlineData("2022-02-01", true)]
    [InlineData("2022-02-02", false)]
    public void A_set_follows_another_that_was_withdrawn_before_it_came(string ended, bool follows)
    {
        var small = new SmallRoster { Register = [Inserted("2020-01-01", A), Deleted("2021-01-01", A), Inserted("2021-02-01", B, "BASE: RED (18ML)"), Deleted(ended, B, "BASE: RED (18ML)"), Inserted("2022-02-01", C, "LAYER: RED (12ML)")] };
        Assert.Equal(follows ? ["base/12ml > base/18ml Resize", "base/18ml > layer/12ml Range"] : ["base/12ml > base/18ml Resize"], Links(small));
    }

    [Fact]
    public void The_launch_day_of_the_shop_dates_the_first_release_when_the_files_do_not_know_it_longer()
    {
        Observation[] trade = [Row(A, "BASE: RED (12ML)"), Row(B, "B: RED 12ML ROW X6", replaces: [A])];
        Observation[] shop = [Page(B, "Red", launched: "2015-04-01")];
        Assert.Equal([Day("2015-04-01"), null], new SmallRoster { Trade = trade, Shop = shop }.Releases.Select(release => release.Introduced));
        Assert.Null(new SmallRoster { Trade = trade, Shop = shop, Register = [Deleted("2015-03-31", A)] }.Releases[0].Introduced);
        Assert.Equal(Day("2014-01-01"), new SmallRoster { Trade = trade, Shop = shop, Register = [Inserted("2014-01-01", A)] }.Releases[0].Introduced);
        Assert.Equal(Day("2016-01-01"), new SmallRoster { Trade = trade, Shop = shop, Register = [Inserted("2016-01-01", A)] }.Releases[0].Introduced);
        Assert.Null(new SmallRoster { Trade = [.. trade, Row(C, "BASE: RED (12ML)", releaseDate: "2015-03-31")], Shop = shop, Register = [Deleted("2016-01-01", A)] }.Releases[0].Introduced);
        Assert.Equal(Day("2014-04-01"), new SmallRoster { Trade = trade, Shop = [.. shop, Page(A, "Red", launched: "2014-04-01")] }.Releases[0].Introduced);
        // Of two that nothing links, it is the one that the files knew first, if they knew one first.
        trade[1] = Row(B, "B: RED 12ML ROW X6");
        Assert.All(new SmallRoster { Trade = trade, Shop = shop }.Releases, release => Assert.Null(release.Introduced));
        Assert.All(new SmallRoster { Trade = trade, Shop = shop, Register = [Deleted("2021-01-01", A), Deleted("2021-01-01", B, "RED")] }.Releases, release => Assert.Null(release.Introduced));
        Assert.Equal([null, Day("2015-04-01")], new SmallRoster { Trade = trade, Shop = shop, Register = [Deleted("2022-01-01", A), Deleted("2021-01-01", B, "RED")] }.Releases.Select(release => release.Introduced));
    }
}
