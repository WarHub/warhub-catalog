using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire.Tests;

public class BoxTextTests
{
    private static readonly Source Maker = Yaml.Parse<Source>("{id: shop, kind: manufacturer, strategy: s, makes: [acme]}", "f");

    [Theory]
    [InlineData("<p>They ride to war. This kit builds 5 Knights!</p><p>28mm scale</p>", "This kit builds 5 Knights!|28mm scale")]
    [InlineData("Contents:<ul><li>3 x Knight</li><li>• one banner</li><li>12× Base</li></ul>", "3 x Knight|• one banner|12× Base")]
    [InlineData("Made of resin.<br>Made of resin.", "Made of resin.")] // once is enough
    [InlineData("Paint the plastic models with red paint. 2 x 17 ml Red", "")]
    [InlineData("2 Walkers<br>Plastic Alice and Bob Miniatures", "2 Walkers|Plastic Alice and Bob Miniatures")] // or it would look like all
    [InlineData("They are 5 brothers. The models are heroes.", "")] // a number of no models, and models without a number
    public void The_sentences_about_the_models_are_kept_as_they_stand(string page, string kept) => Assert.Equal(kept, string.Join('|', Kept(page)));

    [Fact]
    public void A_tale_is_not_kept_and_neither_is_a_whole_shop()
    {
        Assert.Empty(Kept($"Two models {new string('a', 400)}"));
        Assert.Equal(24, Kept(string.Concat(Enumerable.Range(1, 30).Select(number => $"<li>It builds {number} Knights in this kit</li>"))).Count);
    }

    [Fact]
    public void A_list_is_kept_whole_or_not_at_all()
    {
        var list = string.Concat(Enumerable.Range(1, 24).Select(number => $"<li>{number} Knights</li>"));
        Assert.Equal(24, Kept(list).Count);
        Assert.Equal(["This kit builds 5 Dukes"], Kept($"{list}<li>1 King</li><p>This kit builds 5 Dukes</p>"));
        Assert.Equal(["This kit builds 5 Dukes"], Kept($"<li>1 King</li><li>2 Queens {new string('a', 400)}</li><p>This kit builds 5 Dukes</p>"));
    }

    [Fact]
    public void Only_the_maker_knows_what_is_in_the_box()
    {
        Assert.Empty(Kept("This kit builds 5 Knights", maker: "other"));
        Assert.Empty(Kept(null));
    }

    private static IReadOnlyList<string> Kept(string? page, string maker = "acme")
    {
        var hints = new Hints();
        BoxText.AddTo(hints, Maker, maker, page);
        return [.. hints["boxText"].Texts];
    }
}
