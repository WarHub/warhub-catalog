namespace WarHub.Catalog.Core.Tests;

public class RobotsTests
{
    [Theory]
    // who is meant
    [InlineData("User-agent: *|Disallow: /", "/a", false)]
    [InlineData("User-agent: ClaudeBot|Disallow: /", "/a", true)]
    [InlineData("User-agent: *|Disallow: /|User-agent: WarHub-Catalog-Bot|Disallow: /b", "/a", true)]
    [InlineData("User-agent: bot|Disallow: /", "/a", false)]
    [InlineData("User-agent: bot|Disallow: /|User-agent: catalog-bot|Allow: /", "/a", true)]
    [InlineData("User-agent:|Disallow: /", "/a", true)]
    [InlineData("User-agent: x|User-agent: *|Disallow: /a", "/a", false)]
    [InlineData("User-agent: *|Disallow:|User-agent: x|Disallow: /a", "/a", true)]
    [InlineData("User-agent: *|Allow: /|User-agent: x|Disallow: /b|User-agent: *|Disallow: /a", "/a", false)]
    [InlineData("Disallow: /|User-agent: *|Allow: /b", "/a", true)]
    // how a line is read
    [InlineData("USER-AGENT : * # all|  disallow :/a # no", "/a", false)]
    [InlineData("User-agent: *|# note|Sitemap: https://shop.test/x.xml|Noindex: /b|Disallow: /a", "/a", false)]
    // which rule decides
    [InlineData("User-agent: *|Disallow: /a|Allow: /a/b", "/a/b/c", true)]
    [InlineData("User-agent: *|Disallow: /a|Allow: /a", "/a", true)]
    [InlineData("User-agent: *|Disallow: /A", "/a", true)]
    [InlineData("User-agent: *|Disallow: /*.json$", "/x/a.json", false)]
    [InlineData("User-agent: *|Disallow: /*.json$", "/a.json?page=2", true)]
    [InlineData("User-agent: *|Disallow: /*.json$", "/a.json.json", false)]
    [InlineData("User-agent: *|Disallow: /a$", "/a/a", true)]
    [InlineData("User-agent: *|Disallow: /ab*b$", "/ab", true)]
    [InlineData("User-agent: *|Disallow: /*?*page=", "/a?limit=1&page=2", false)]
    [InlineData("User-agent: *|Disallow: /a(b", "/a(b", false)]
    [InlineData("User-agent: *|Disallow: /%7Ea", "/~a", true)]
    public void Judges_an_address(string file, string address, bool allowed) =>
        Assert.Equal(allowed, Robots.Parse(file.Replace("|", "\r\n", StringComparison.Ordinal)).Refusal(address) is null);

    [Theory]
    [InlineData("User-agent: *|Crawl-delay: 2.5|User-agent: x|Crawl-delay: 9", 2.5)]
    [InlineData("User-agent: *|Crawl-delay: 10|User-agent: *|Crawl-delay: 3", 10.0)]
    [InlineData("User-agent: *|Crawl-delay: soon", null)]
    [InlineData("User-agent: *|Crawl-delay: 5|User-agent: bot|Allow: /", null)]
    public void Reads_the_delay(string file, double? delay) => Assert.Equal(delay, Robots.Parse(file.Replace('|', '\n')).CrawlDelay);

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("404", null)]
    [InlineData("410", null)]
    [InlineData("301>/en/robots.txt 404", null)]
    [InlineData("301>/1 302>/2 303>/3 307>/4 308>/5 200", null)]
    [InlineData("301>/1 301>/1 301>/1 301>/1 301>/1 301>/1", "https://shop.test/1 (status=301)")]
    [InlineData("301", "https://shop.test/robots.txt (status=301)")]
    [InlineData("301>ftp://shop.test/robots.txt", "https://shop.test/robots.txt (status=301)")]
    [InlineData("403", "https://shop.test/robots.txt (status=403)")]
    [InlineData("503 503 503", "https://shop.test/robots.txt (status=503)")]
    public async Task No_answer_is_not_a_permission(string script, string? failure)
    {
        var shop = new Shop(script) { Body = "" };
        var work = shop.Run(shop.Client().ObeyRobots(Stop));
        if (failure is null) await work;
        else Assert.EndsWith(failure, (await Assert.ThrowsAsync<RobotsException>(() => work)).Message, StringComparison.Ordinal);
    }

    /// <summary>Nothing is broken then, and a later run may get through.</summary>
    [Theory]
    [InlineData("429:3600", FetchKind.RateLimited)]
    [InlineData("403+cf-ray=1", FetchKind.RateLimited)]
    [InlineData("403+cf-mitigated=challenge", FetchKind.Blocked)]
    [InlineData("301>/en/robots.txt 429:3600", FetchKind.RateLimited)]
    public async Task A_throttle_at_the_first_request_is_a_throttle(string script, FetchKind kind)
    {
        var shop = new Shop(script);
        Assert.Equal(kind, (await Assert.ThrowsAsync<FetchException>(() => shop.Run(shop.Client().ObeyRobots(Stop)))).Kind);
    }

    [Fact]
    public async Task Rules_found_elsewhere_bind_every_request_to_the_first_site()
    {
        var shop = new Shop("301>https://www.shop.test/robots.txt 200 200") { Body = "User-agent: *\nDisallow: /*?sort=" };
        var client = shop.Client();
        await client.ObeyRobots(Stop);
        await client.GetText("/a", Stop);
        await Assert.ThrowsAsync<RobotsException>(() => client.GetText("https://shop.test/a?sort=1", Stop));
        Assert.Equal(["https://shop.test/robots.txt", "https://www.shop.test/robots.txt", "https://shop.test/a"], shop.Asked);
    }

    [Fact]
    public async Task No_rules_are_asked_for_when_the_time_is_up()
    {
        var shop = new Shop("200");
        var refused = await Assert.ThrowsAsync<FetchException>(() => shop.Client(limit: TimeSpan.Zero).ObeyRobots(Stop));
        Assert.Equal(FetchKind.OutOfTime, refused.Kind);
        Assert.Empty(shop.Asked);
    }

    [Fact]
    public async Task A_site_that_forbids_its_front_page_is_not_read_at_all()
    {
        var shop = new Shop("200") { Body = "User-agent: *\nDisallow: /\nAllow: /products" };
        await Assert.ThrowsAsync<RobotsException>(() => shop.Client().ObeyRobots(Stop));
    }

    [Theory]
    [InlineData(0.5, 10.0, 10)] // the site asks for more patience than we have
    [InlineData(0.05, null, 20)]
    public async Task The_slower_pace_wins(double rps, double? applied, double secondStart)
    {
        var shop = new Shop("200 200") { Body = "User-agent: *\nCrawl-delay: 10" };
        var client = shop.Client(rps);
        Assert.Equal(applied, await client.ObeyRobots(Stop));
        await shop.Run(client.GetText("/a", Stop));
        Assert.Equal(secondStart, shop.Starts[1]);
    }
}
