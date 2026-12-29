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
    [InlineData("{code: '09.001'}", "acme/red", null)]
    [InlineData("{code: '007'}", "acme/blue", null)]
    [InlineData("{code: 'SKU-30'}", "acme/gold", null)]
    [InlineData("{code: '20'}", "acme/black", null)] // Another paint has it only for its article number.
    [InlineData("{code: '8'}", "acme/navy", null)] // The one that is still called so.
    [InlineData("{name: red}", "acme/red", "statedName")]
    [InlineData("{name: 'Red (Satin)'}", "acme/red", "statedName")]
    [InlineData("{name: Black}", "acme/black-ink", "statedName")] // The box is one of inks.
    [InlineData("{name: 'BLACK (basic)'}", "acme/black", "statedName")] // The box says the range.
    [InlineData("{name: 'Blue (dark)'}", "acme/dark-blue", "statedName")] // And we write the range into the name.
    [InlineData("{code: X9}", "acme/red", "correction")]
    public void What_a_box_prints_is_one_paint(string item, string paint, string? resolvedBy)
    {
        var member = Assert.Single(Resolve(item).Members);
        Assert.Equal((paint, resolvedBy), (member.PaintId, member.ResolvedBy));
    }

    [Theory]
    [InlineData("{code: '99'}", "99: no paint in brand(s) 'acme' carries this product code -- either it has not been acquired yet")]
    [InlineData("{code: '40'}", "40: 2 paints in brand(s) 'acme' carry this product code: acme/Twin B|Base, acme/Twin|Base Two")]
    [InlineData("{name: Pink}", "Pink: no paint in brand(s) 'acme' is called 'Pink'")]
    [InlineData("{name: Red (Inks)}", "Red (Inks): no paint in brand(s) 'acme' is called 'Red' in Inks")]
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
    [InlineData("{code: '7', name: Red}", "acme/blue acme/red", "")]
    [InlineData("{code: '7', name: Blue}", "acme/blue", "'Blue' names a paint already in this set")]
    [InlineData("{code: '7', name: Pink}", "acme/blue", "this set lists the same product code more than once, and no paint in brand(s) 'acme' is called 'Pink'")]
    [InlineData("{code: '007'}", "acme/blue acme/blue", "")] // Two numbers are two pots.
    [InlineData("{code: '7'}", "acme/blue", "this set lists the same product code more than once, and no name is printed beside it")]
    public void A_code_printed_twice_means_its_paint_once_and_then_the_name_counts(string second, string members, string reason)
    {
        var set = Resolve("{code: '7'}", second);
        Assert.Equal((members, reason), (string.Join(' ', set.Members.Select(member => member.PaintId)), string.Join(' ', set.Unresolved.Select(member => member.Reason))));
    }

    [Theory]
    [InlineData("2", "{name: Oil}", "acme/Oil-Shade-12")] // the pots that boxes with this code have
    [InlineData("22", "{name: Oil}", "acme/Oil-Shade-24")]
    [InlineData(null, "{name: Oil}", "acme/Oil-Shade-24")]
    [InlineData("2", "{name: Oil (shade)}", "acme/Oil-Shade-12")] // the range is printed, the pot is not
    [InlineData("2", "{name: Stone}", "acme/Stone-Layer-12")]
    [InlineData("22", "{name: Stone}", "")] // pots of both, and nothing says which
    [InlineData("2", "{name: Mud}", "acme/Mud-Air-24")] // one paint alone needs no rule
    public void Of_several_pots_of_one_name_the_box_has_that_of_its_time(string? code, string item, string pot)
    {
        static Paint Pot(string name, string set, int size) => Was($"acme/{name}-{set}-{size}", name, set) is var paint ? paint with { Details = paint.Details with { VolumeMl = size } } : paint;
        Paint[] pots = [Pot("Oil", "Shade", 12), Pot("Oil", "Shade", 24), Pot("Oil", "Air", 24), Pot("Stone", "Layer", 12), Pot("Stone", "Dry", 12), Pot("Mud", "Air", 24)];
        var set = BoxedSets.Run([Box("acme-works/1", item) with { ProductCode = code }], [Brand("acme", pots)], new Dictionary<string, PaintMaker>(StringComparer.Ordinal) { ["acme"] = Makers()["acme"] },
            Yaml.Parse<SetRefs>("""
                ranges: {acme-works: [{codeMatches: '2', potsMl: {Shade: 12, Layer: 12, Dry: 12}, order: [Layer]}, {potsMl: {Shade: 24, Layer: 12, Dry: 12}}]}
                printed: {acme-works: [{item: '(?<name>.+) \(shade\)', set: Shade}]}
                setRefs: {}
                """, "set-refs.yaml"), new())["acme-works/1"];
        Assert.Equal(pot, string.Join(' ', set.Members.Select(member => member.PaintId)));
    }

    [Fact]
    public void A_box_that_states_nothing_is_no_set_and_the_others_stand_by_their_ids()
    {
        var sets = Run([Box("acme-works/2", "{code: '7', quantity: 3}, {code: '99'}"), Box("acme-works/1", "{name: Red}"), Box("acme-works/0", "") with { ContentsFrom = ContentsFrom.Sku }]);
        Assert.Equal(["acme-works/1", "acme-works/2"], sets.Keys.ToList());
        Assert.Equal(new SetMember("acme/blue", "7", 3, null, null), Assert.Single(sets["acme-works/2"].Members));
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
        var set = Run([Box("acme-works/1", "{code: Z1}, {code: '7'}")], other: Was("other/pink", "Pink", code: "Z1"))["acme-works/1"];
        Assert.Equal("other/pink acme/blue", string.Join(' ', set.Members.Select(member => member.PaintId)));
    }

    private static BoxedSet Resolve(params string[] items) => Run([Box("acme-works/1", string.Join(", ", items))])["acme-works/1"];

    private static Product Box(string id, string items) => new()
    {
        Id = id, Name = "Box of Inks", Manufacturer = "acme-works", Status = Status.Current, FirstSeen = Yesterday, Evidence = [], Contents = Yaml.Parse<IReadOnlyList<BoxItem>>($"[{items}]", "contents"),
    };

    private static IReadOnlyDictionary<string, BoxedSet> Run(Product[] boxes, Review? review = null, Paint? other = null) => BoxedSets.Run(
        boxes, [Brand("acme", Acme), .. other is null ? [] : new[] { Brand("other", [other]) }], new Dictionary<string, PaintMaker>(StringComparer.Ordinal) { ["acme"] = Makers()["acme"], ["other"] = Makers()["acme"] },
        Yaml.Parse<SetRefs>("""
            ranges: {acme-works: [{nameMatches: 'inks$', order: [Metals, Inks, Base]}, {order: [Base]}]}
            printed: {acme-works: [{nameMatches: metals, item: '(?<name>.+)', set: Metals}, {item: '(?<name>.+) \(basic\)', set: Base}, {item: '(?<name>.+) \(dark\)', set: Base, namedAs: 'Dark {name}'},
              {nameMatches: 'inks$', item: '(?<name>.+) \(inks\)', set: Inks}]}
            setRefs: {acme-works/1: {X9: '09.001', X8: Pink, X7: '40'}}
            """, "set-refs.yaml"), review ?? new());

    private static BrandFile Brand(string slug, IReadOnlyList<Paint> paints) => new() { Brand = slug, BrandSlug = slug, Source = "", License = "", Paints = paints };
}
