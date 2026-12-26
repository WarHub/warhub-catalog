using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class DetailQueueTests
{
    /// <summary>Each letter is a page: o is read, x fails, g is gone, t throttles us.</summary>
    [Theory]
    [InlineData("oxo", null, "oxo", "detail_fetch_errors=1, details_fetched=3")]
    [InlineData("ogo", null, "ogo", "details_fetched=3")]
    [InlineData("otoo", null, "ot", "detail_fetch_errors=1, details_fetched=2, details_throttled=2")]
    [InlineData("otoo", 3, "ot", "detail_fetch_errors=1, details_fetched=2, details_throttled=1")]
    [InlineData("oooo", 2, "oo", "details_fetched=2")]
    [InlineData("oooo", 0, "", "")]
    public async Task One_bad_page_is_passed_over_and_a_throttle_ends_the_queue(string pages, int? budget, string asked, string counted)
    {
        var (read, counts) = ("", new Tally());
        await DetailQueue.Read([.. pages], budget, counts, page =>
        {
            read += page;
            return page == 'o' ? Task.CompletedTask : throw new FetchException(page == 't' ? FetchKind.RateLimited : FetchKind.Failed, page == 'g' ? 404 : 500, "/");
        }, (_, failure) => failure.Status == 404);
        Assert.Equal(asked, read);
        Assert.Equal(counted, string.Join(", ", counts.OrderBy(count => count.Key, StringComparer.Ordinal).Select(count => $"{count.Key}={count.Value}")));
    }

    /// <summary>Such a page is no trouble of its own: the site does not want to be read as we read it.</summary>
    [Fact]
    public async Task A_page_that_the_site_forbids_fails_the_source() =>
        await Assert.ThrowsAsync<RobotsException>(() => DetailQueue.Read([1], null, new(), _ => throw new RobotsException("robots.txt disallows /1")));
}
