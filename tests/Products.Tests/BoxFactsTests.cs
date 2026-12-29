using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products.Tests;

public sealed class BoxFactsTests
{
    [Theory]
    [InlineData("This set contains 12 plastic miniatures.", 12)]
    [InlineData("Contains twelve multi-part resin figures and 12 bases", 12)]
    [InlineData("The kit has enough parts to make 10 models.", 10)]
    [InlineData("The box contains one miniature.", 1)]
    [InlineData("This kit builds one Boss miniature – a brutal leader for War armies – and their loyal hound", null)]
    [InlineData("Contains 1 Walker miniature, enough for 1 heavy unit, along with new cards.", 1)]
    [InlineData("The sprues contain enough parts to build three figures, or even four.\n39x plastic Zombie models", 39)] // each of the sprues
    [InlineData("The kit has two frames, each containing five models.", null)]
    [InlineData("The sprue contains enough parts to build ten figures.", 10)] // it is sold by itself
    [InlineData("There are parts to build one model as the leader.", null)] // which says nothing about the others
    [InlineData("This set contains 12 miniatures. It contains 8 infantry figures and contains 4 cavalry figures.", 12)] // the whole, and its parts
    [InlineData("This set contains 12 miniatures. It contains 9 infantry figures.", null)]
    [InlineData("A resin kit of ten models, including head options to make a Sergeant.", 10)]
    [InlineData("Each box contains 12 miniatures.", null)] // of how many boxes?
    [InlineData("This set contains 12 miniature bases", null)]
    [InlineData("This set contains 12 heads for your models", null)]
    [InlineData("Red models fight blue models.", null)]
    public void The_text_states_a_number_for_the_whole_box(string text, int? models) => Assert.Equal(models, BoxFacts.ModelsIn(text));

    [Theory]
    [InlineData("Contents:\n1 x officer model\n• 5 plastic soldier miniatures\n6 x 25mm bases\n1 sheet of decals", 6)]
    [InlineData("5 plastic soldier miniatures\n1 officer", null)] // is he one of them?
    [InlineData("5 plastic soldier miniatures\nOne model can be built as the leader", 5)]
    [InlineData("1 x officer (with 2 heads)\n1 x horse", null)]
    [InlineData("1 x officer model\n90 x soldier with weapons", null)]
    [InlineData("2 plastic walker miniatures\nPlastic Alice and Bob Miniatures", null)] // some are not counted
    [InlineData("2 plastic walker miniatures\nGlue is required for these miniatures.", 2)]
    public void Or_it_has_a_list_of_models(string text, int? models) => Assert.Equal(models, BoxFacts.ModelsIn(text));

    [Theory]
    [InlineData("This multipart kit builds 10 Guards, old soldiers for your armies in games of War 40,000.", 10)]
    [InlineData("This kit makes a single Rider on Drake", 1)]
    [InlineData("This kit builds a Guard Captain. It comes with 1x 40mm Round Base.", 1)]
    [InlineData("This kit builds a Guard Command. It comes with 4x 32mm Round Bases and a 40mm Round Base.", null)] // so it is a group
    [InlineData("This kit builds a squad of Guards", null)]
    [InlineData("This kit builds 10 Guards and 2 Hounds", null)]
    [InlineData("This kit builds 10 Guards or 5 Riders", null)]
    [InlineData("This kit builds 10 Guards. The set also builds 10 Archers.", null)]
    [InlineData("This kit builds 10 Guards. The set makes 5 Riders.", null)]
    [InlineData("This kit builds 5 Guards. This kit can alternatively build 5 Archers.", 5)]
    [InlineData("This kit builds 5 Guards. Additionally, this kit makes 5 Hawks.", null)]
    [InlineData("This kit builds 10 Guards, accompanied by a Squire", null)]
    [InlineData("This kit builds one Catapult for your army, along with a crew of three", null)]
    [InlineData("This kit builds one Catapult with Goblin crew", null)]
    [InlineData("This kit builds one Boss and Hound", null)]
    [InlineData("This kit builds 10 Guards for use in Iron armies in games of War 40,000.", 10)]
    [InlineData("This kit makes one of three miniatures", null)]
    [InlineData("This kit builds one weapon for a Guard", null)]
    [InlineData("This kit builds 60 special weapons for your Guards", null)]
    [InlineData("This set allows you to build a large battalion of Guards", null)]
    [InlineData("These kits have the options to make a Sergeant", null)]
    [InlineData("This kit builds five Guards, one of which can be the leader", 5)]
    public void Or_it_says_what_the_kit_builds(string text, int? models) => Assert.Equal(models, BoxFacts.ModelsIn(text));

    [Theory]
    [InlineData("Infantry (36 plastic figures)", 36)]
    [InlineData("Army deal: 12 sets (456 figures), 1 command pack", null)]
    [InlineData("Infantry 1914 figures", null)]
    [InlineData("Officer figure", null)]
    public void A_name_can_count_them(string name, int? models) => Assert.Equal(models, BoxFacts.ModelsInName(name));

    [Theory]
    [InlineData("Box", "A plastic kit. Metal models require super glue.", "Plastic")]
    [InlineData("Box", "Made from high quality resin", "Resin")]
    [InlineData("Box", "Material: pewter", "Metal")]
    [InlineData("Box", "Laser cut MDF building", "Mdf")]
    [InlineData("Box", "These are plastic and metal miniatures", "Plastic,Metal")]
    [InlineData("Box", "A resin tank with metal crew", "Resin,Metal")]
    [InlineData("Box", "With metal gun barrels", "")] // the rest may be of anything
    [InlineData("Box", "1 x metal officer\n1 x plastic base", "Metal")]
    [InlineData("Box", "Supplied with plastic bases", "")]
    [InlineData("Box", "It fits our plastic soldiers", "")]
    [InlineData("Box", "Models supplied without plastic bases", "")]
    [InlineData("Tank (Resin)", "", "Resin")]
    [InlineData("Tank (use plastic wheels)", "", "")]
    [InlineData("Metal Cheerleaders", "", "")]
    [InlineData("Resin Orc Miniature", "", "Resin")]
    public void What_the_models_are_made_of(string name, string text, string materials) => Assert.Equal(materials, string.Join(',', BoxFacts.MaterialsIn(name, text)));

    [Theory]
    [InlineData("28mm scale", "28mm")]
    [InlineData("Sized for 1/72 scale and 1:72 trains", "1:72")]
    [InlineData("Fine 28 mm miniatures (1/56)", "28mm")]
    [InlineData("28mm scale, also good for 32mm scale", null)]
    [InlineData("Comes with 32mm bases", null)]
    [InlineData("On a 40mm model base", null)]
    [InlineData("Fine figures (28mm)", "28mm")]
    [InlineData("1x Powder Keg (30mm), 1x Trap (base size: 32mm)", null)]
    [InlineData("A tank with the short 75mm model and a pack howitzer (75mm)", null)]
    [InlineData("Price 1/2", null)]
    public void In_which_scale(string text, string? scale) => Assert.Equal(scale, BoxFacts.ScaleIn(text));

    private static readonly Mapping Tags = Bench.Read<Mapping>("{material: {Hard: plastic, Soft: resin}, scale: {Small: 15mm}}");

    [Fact]
    public void A_tag_of_the_shop_goes_before_the_text()
    {
        var product = Read([Bench.Row("maker", "{description: 'Metal models, 28mm scale', tags: [Soft, Small, Hard, New]}")]);
        Assert.Equal([Material.Plastic, Material.Resin], product.Materials);
        Assert.Equal("15mm", product.Scale);
    }

    [Fact]
    public void The_newest_page_of_the_maker_goes_first_and_what_it_leaves_open_the_others_tell()
    {
        var older = Bench.Row("maker", "{description: 'Contains 10 metal miniatures. 28mm scale'}", id: "1");
        var newer = Bench.Row("maker", "{boxText: ['Contains 12 plastic miniatures.']}", id: "2");
        newer = newer with { Stated = newer.Stated with { LastSeen = new(2026, 2, 1) } };
        var product = Read([older, newer]);
        Assert.Equal((12, "28mm"), (product.Models, product.Scale));
        Assert.Equal([Material.Plastic], product.Materials);
    }

    [Theory]
    [InlineData("Box", "Contains 12 miniatures.", "Contains 10 miniatures.", 12)]
    [InlineData("Box", "Good fun.", "Contains 10 miniatures.", 10)]
    [InlineData("Box", "This kit builds 10 Guards and 2 Hounds.", "Contains 10 miniatures.", null)] // the box is another now, or was always more
    [InlineData("25 models", "Contains 4 miniatures.", "", 4)] // whatever the name means
    [InlineData("25 models", "Good fun.", "Contains 4 miniatures.", 4)]
    [InlineData("25 models", "Good fun.", "", 25)]
    [InlineData("Boss and Hound", "This kit builds one Boss.", "", null)]
    [InlineData("Boss with Axe and Shield", "This kit builds one Boss.", "", 1)]
    [InlineData("Boss and Cards", "This kit builds one Boss.", "", 1)]
    public void An_unclear_text_is_not_mended_by_an_older_one(string name, string newer, string older, int? models)
    {
        var rows = new[] { newer, older }.Select((text, number) => Bench.Row("maker", $"{{description: '{text}'}}", name, $"{number}")).ToList();
        rows[0] = rows[0] with { Stated = rows[0].Stated with { LastSeen = new(2026, 2, 1) } };
        Assert.Equal(models, Read(rows).Models);
    }

    [Theory]
    [InlineData("shop", "miniatures", null, 0)] // a shop may count another box
    [InlineData("maker", "miniatures", 12, 1)]
    [InlineData("maker", "terrain", null, 1)] // a house has no number of models
    [InlineData("maker", "book", null, 0)]
    public void Only_the_maker_is_asked_and_only_about_models(string source, string category, int? models, int materials)
    {
        var product = Read([Bench.Row(source, "{description: 'Contains 12 plastic miniatures.'}")], category);
        Assert.Equal((models, materials), (product.Models, product.Materials.Count));
    }

    [Fact]
    public void What_a_person_decided_stays()
    {
        var product = Read([Bench.Row("maker", "{description: 'Contains 12 plastic miniatures. 28mm scale'}")], decided: "{iron/1: {models: null, materials: [metal]}}");
        Assert.Equal((null, "28mm"), (product.Models, product.Scale));
        Assert.Empty(product.Materials); // as it came, for the record had the decision already
    }

    private static Product Read(IReadOnlyList<Listing> rows, string category = "miniatures", string decided = "{}") =>
        BoxFacts.AddTo([Bench.Found with { Category = category }], [new("iron/1", rows)], new Bench { Words = Tags }.Taxonomy, Bench.Read<ProductOverrides>($"{{retract: [], products: {decided}}}"))[0];
}
