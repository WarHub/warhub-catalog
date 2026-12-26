using WarHub.Catalog.Core;
using static WarHub.Catalog.Paints.Tests.Small;

namespace WarHub.Catalog.Paints.Tests;

public class BoxedSetsTests
{
    private static readonly Paint[] Acme =
    [
        Was("acme/red", "Red", code: "09.001"), Was("acme/blue", "Blue", code: "7"), Was("acme/dark-blue", "Dark Blue", code: "8") with { SupersededBy = "acme/navy" }, Was("acme/navy", "Navy", code: "8"),
        Was("acme/black", "Black", code: "20"), Was("acme/black-ink", "Black", "Inks", "21"), Was("acme/it-s", "It's \"Red\""), Was("acme/gold", "Gold", code: "30") with { Skus = [new() { Code = "SKU-30" }, new() { Code = "20" }] },
        Was("acme/twin-a", "Twin", "Base Two", "40"), Was("acme/twin-b", "Twin B", code: "40"),
    ];

    [Theory]
    [InlineData("{code: '09.001'}", "Red|Base", null)]
    [InlineData("{code: '007'}", "Blue|Base", null)]
    [InlineData("{code: 'SKU-30'}", "Gold|Base", null)]
    [InlineData("{code: '20'}", "Black|Base", null)] // Another paint has it only for its article number.
    [InlineData("{code: '8'}", "Navy|Base", null)] // The one that is still called so.
    [InlineData("{name: red}", "Red|Base", "statedName")]
    [InlineData("{name: 'Red (Satin)'}", "Red|Base", "statedName")]
    [InlineData("{name: Black}", "Black|Inks", "statedName")] // The box is one of inks.
    [InlineData("{code: X9}", "Red|Base", "correction")]
    public void What_a_box_prints_is_one_paint(string item, string paint, string? resolvedBy)
    {
        var member = Assert.Single(Resolve(item).Members);
        Assert.Equal((paint, resolvedBy, "acme"), (member.Paint, member.ResolvedBy, member.Brand));
    }

    [Theory]
    [InlineData("{code: '99'}", "99: no paint in brand(s) 'acme' carries this product code -- either it has not been acquired yet")]
    [InlineData("{code: '40'}", "40: 2 paints in brand(s) 'acme' carry this product code: acme/Twin B|Base, acme/Twin|Base Two")]
    [InlineData("{name: Pink}", "Pink: no paint in brand(s) 'acme' is called 'Pink'")]
    [InlineData("{name: 'It''s Pink'}", "It's Pink: no paint in brand(s) 'acme' is called \"It's Pink\"")]
    [InlineData("{code: X8}", "X8: set-refs.yaml corrects this to 'Pink', which names no paint in 'acme'")]
    [InlineData("{code: X7}", "X7: 2 paints in brand(s) 'acme' answer to this: acme/Twin B|Base, acme/Twin|Base Two")]
    public void What_is_not_one_paint_is_kept_with_the_reason(string item, string reason)
    {
        var set = Resolve(item);
        Assert.Empty(set.Members);
        Assert.StartsWith(reason, $"{Assert.Single(set.Unresolved).Ref}: {set.Unresolved[0].Reason}", StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{code: '7', name: Red}", "Blue|Base Red|Base", "")]
    [InlineData("{code: '7', name: Blue}", "Blue|Base", "'Blue' names a paint already in this set")]
    [InlineData("{code: '7', name: Pink}", "Blue|Base", "this set lists the same product code more than once, and no paint in brand(s) 'acme' is called 'Pink'")]
    [InlineData("{code: '007'}", "Blue|Base Blue|Base", "")] // Two numbers are two pots.
    [InlineData("{code: '7'}", "Blue|Base", "this set lists the same product code more than once, and no name is printed beside it")]
    public void A_code_printed_twice_means_its_paint_once_and_then_the_name_counts(string second, string members, string reason)
    {
        var set = Resolve("{code: '7'}", second);
        Assert.Equal((members, reason), (string.Join(' ', set.Members.Select(member => member.Paint)), string.Join(' ', set.Unresolved.Select(member => member.Reason))));
    }

    [Fact]
    public void The_counts_are_those_of_all_boxes_of_a_maker()
    {
        var file = Run([Box("acme-works/2", "{code: '7', quantity: 3}, {code: '99'}"), Box("acme-works/1", "{name: Red}"), Box("acme-works/0", "") with { ContentsFrom = ContentsFrom.Sku }])["acme-works"];
        Assert.Equal(new SetCounts(Sets: 2, Refs: 3, Members: 2, Unresolved: 1, Quantified: 1), file.Counts);
        Assert.Equal(["acme-works/1", "acme-works/2"], file.Sets.Keys.ToList());
        Assert.Equal((3, "7"), (file.Sets["acme-works/2"].Members[0].Quantity, file.Sets["acme-works/2"].Members[0].ProductCode));
    }

    [Fact]
    public void Boxes_of_a_maker_that_no_brand_names_are_told()
    {
        var review = new Review();
        Assert.Empty(Run([Box("other/1", "{code: '7'}") with { Manufacturer = "other" }], review));
        Assert.Equal("the products of other state contents, and no brand's boxesOf names it", Assert.Single(review.Notices).Message);
    }

    [Fact]
    public void The_boxes_of_a_maker_can_hold_paints_of_two_brands()
    {
        var set = Run([Box("acme-works/1", "{code: Z1}, {code: '7'}")], other: Was("other/pink", "Pink", code: "Z1"))["acme-works"].Sets["acme-works/1"];
        Assert.Equal(("acme, other", "other acme"), (set.Brand, string.Join(' ', set.Members.Select(member => member.Brand))));
    }

    private static BoxedSet Resolve(params string[] items) => Run([Box("acme-works/1", string.Join(", ", items))])["acme-works"].Sets["acme-works/1"];

    private static Product Box(string id, string items) => new()
    {
        Id = id, Name = "Box of Inks", Manufacturer = "acme-works", Status = Status.Current, FirstSeen = Yesterday, Evidence = [], Contents = Yaml.Parse<IReadOnlyList<BoxItem>>($"[{items}]", "contents"),
    };

    private static IReadOnlyDictionary<string, SetContentsFile> Run(Product[] boxes, Review? review = null, Paint? other = null) => BoxedSets.Run(
        boxes, [Brand("acme", Acme), .. other is null ? [] : new[] { Brand("other", [other]) }], new Dictionary<string, PaintMaker>(StringComparer.Ordinal) { ["acme"] = Makers()["acme"], ["other"] = Makers()["acme"] },
        Yaml.Parse<SetRefs>("""
            ranges: {acme-works: [{nameMatches: 'inks$', order: [Metals, Inks, Base]}, {order: [Base]}]}
            setRefs: {acme-works/1: {X9: '09.001', X8: Pink, X7: '40'}}
            """, "set-refs.yaml"), review ?? new());

    private static BrandFile Brand(string slug, IReadOnlyList<Paint> paints) => new() { Brand = slug, BrandSlug = slug, Source = "", License = "", Paints = paints };
}
