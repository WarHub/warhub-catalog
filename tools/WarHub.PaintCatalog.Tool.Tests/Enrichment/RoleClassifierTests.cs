using WarHub.PaintCatalog.Tool.Enrichment;
using WarHub.PaintCatalog.Tool.Models;

namespace WarHub.PaintCatalog.Tool.Tests.Enrichment;

public class RoleClassifierTests
{
    private static Paint MakePaint(string set, string name) => new()
    {
        Name = name,
        Set = set,
        R = 100,
        G = 100,
        B = 100,
        Hex = "#646464",
    };

    /// <summary>A whole range that is one thing decides its members, whatever the name says.</summary>
    [Theory]
    [InlineData("vallejo", "Pigment FX", "Rust", "pigment")]
    [InlineData("vallejo", "Pigment FX", "Titanium White", "pigment")]
    [InlineData("vallejo", "Surface Primer", "Black", "primer")]
    [InlineData("vallejo", "Surface Primer", "German Dark Yellow", "primer")]
    [InlineData("ak-interactive", "Auxiliary (3rd Gen)", "Retarder", "medium")]
    [InlineData("ak-interactive", "Auxiliary (3rd Gen)", "Crackle Medium", "medium")]
    [InlineData("ak-interactive", "Primer (3rd Gen)", "Rust Surface Primer", "primer")]
    [InlineData("ak-interactive", "Primer (3rd Gen)", "Dunkelgelb Ral 7028 Dark Yellow", "primer")]
    [InlineData("ak-interactive", "Primer (3rd Gen)", "Varnish Gloss", "varnish")]
    [InlineData("ak-interactive", "Primer (3rd Gen)", "Varnish Ultra Matt", "varnish")]
    [InlineData("ak-interactive", "Abteilung 502 Pigments", "Gulf War Sand", "pigment")]
    [InlineData("ak-interactive", "Pigments", "Smoke", "pigment")]
    [InlineData("ak-interactive", "Wargame Terrains", "Dark Earth", "texture")]
    [InlineData("ak-interactive", "Pastes & Textures", "Puddles", "texture")]
    [InlineData("ak-interactive", "Pastes & Textures", "Natural Leaves & Plants Neutral Protection", "medium")]
    [InlineData("ak-interactive", "Auxiliary Products", "Varnish Ultra Matte", "varnish")]
    [InlineData("ak-interactive", "Auxiliary Products", "Gauzy Agent Glass Coat", "varnish")]
    [InlineData("ak-interactive", "Auxiliary Products", "Atomizer Cleaner for Acrylic", "cleaner")]
    [InlineData("ak-interactive", "Auxiliary Products", "White Spirit", "medium")]
    [InlineData("ak-interactive", "Xtreme Metal", "Black Primer and Microfiller", "primer")]
    [InlineData("ak-interactive", "Xtreme Metal", "Xtreme Cleaner and Thinner", "cleaner")]
    [InlineData("ak-interactive", "Xtreme Metal", "Xtreme Metal Black Base 30ml", "colour")]
    [InlineData("ak-interactive", "Super Chrome", "Super Chrome", "colour")]
    [InlineData("ak-interactive", "Spray", "Matte Varnish", "varnish")]
    [InlineData("ak-interactive", "Spray", "Grey Primer", "primer")]
    [InlineData("ak-interactive", "Spray", "Dunkelgelb", "colour")]
    [InlineData("army-painter", "GameMaster", "Dungeon & Subterrain", "primer")]
    [InlineData("army-painter", "GameMaster", "Terrain Sealer", "varnish")]
    [InlineData("kimera-kolors", "Kimera Kolors Pure Pigments", "Satin Medium", "medium")]
    [InlineData("mr-paint", "Lacquer", "Zinc-Chromate Primer FS 33481", "colour")]
    [InlineData("mr-paint", "Lacquer", "Super Clear Semimatt", "varnish")]
    [InlineData("mr-paint", "Lacquer", "HAVE Glass", "varnish")]
    [InlineData("italeri", "Acrylic Paint", "Gloss Clear Acryl", "varnish")]
    [InlineData("italeri", "Acrylic Paint", "Thinner for Brush Colors", "medium")]
    [InlineData("italeri", "Model Wash", "Rust", "colour")]
    [InlineData("mr-paint", "Lacquer", "Flat Base", "medium")]
    [InlineData("revell", "Aqua Color - Matt", "Clear Matt", "varnish")]
    [InlineData("revell", "Email Color - Gloss", "Clear Red", "colour")]
    [InlineData("revell", "Auxiliaries", "Basic Color", "primer")]
    [InlineData("revell", "Auxiliaries", "Chrome Spray", "colour")]
    [InlineData("revell", "Auxiliaries", "Color Stop", "medium")]
    [InlineData("mr-paint", "Fine Surface Primer", "Fine Surface Primer Black", "primer")]
    [InlineData("mr-paint", "Auxiliaries", "MR. Degreaser", "cleaner")]
    [InlineData("andrea-color", "Andrea Color", "Airbrush Medium", "medium")]
    [InlineData("andrea-color", "Andrea Color", "Matte Varnish", "varnish")]
    [InlineData("andrea-color", "Andrea Color", "Pearl Grey", "colour")]
    [InlineData("andrea-color", "Primer", "Multipurpose Primer (White)", "primer")]
    [InlineData("mission-models", "Mission Models RC", "Clear", "varnish")]
    [InlineData("secret-weapon-miniatures", "Weathering Pigments", "Fixer", "medium")]
    [InlineData("secret-weapon-miniatures", "Weathering Pigments", "Rust Red", "pigment")]
    [InlineData("secret-weapon-miniatures", "Washes", "Sewer Water", "colour")]
    [InlineData("ttcombat", "Auxiliaries", "Airbrush Cleaner", "cleaner")]
    [InlineData("ttcombat", "Auxiliaries", "Airbrush Flow Improver", "medium")]
    [InlineData("ttcombat", "Auxiliaries", "Airbrush Thinner", "medium")]
    [InlineData("ttcombat", "Auxiliaries", "Gloss Varnish", "varnish")]
    [InlineData("ttcombat", "Auxiliaries", "Thinning Medium", "medium")]
    [InlineData("ttcombat", "Effect Paints", "Old Rust", "colour")]
    [InlineData("ttcombat", "Metallics", "Opulent White", "colour")]
    [InlineData("ttcombat", "Spray Primers", "Matt Varnish", "varnish")]
    [InlineData("ttcombat", "Spray Primers", "Phantom Ivory", "primer")]
    [InlineData("mission-models", "Mission Models RC", "Translucent Red", "colour")]
    [InlineData("mission-models", "Mission Models Additives", "Semi Gloss Clear Coat", "varnish")]
    [InlineData("mission-models", "Mission Models Additives", "Polyurethane Mix Additive", "medium")]
    [InlineData("mission-models", "Mission Models Additives", "Thinner / Airbrush Cleaner 2 oz", "medium")]
    [InlineData("monument-pro-acryl", "Pro Acryl Mediums", "Glaze & Wash Medium", "medium")]
    [InlineData("monument-pro-acryl", "Pro Acryl Mediums", "Matte Varnish", "varnish")]
    [InlineData("monument-pro-acryl", "Pro Acryl Weathering Pigments", "Titanium White", "pigment")]
    [InlineData("monument-pro-acryl", "Pro Acryl Expert Acrylics", "Titanium White", "colour")]
    [InlineData("monument-pro-acryl", "Pro Acryl Spray", "Matte Black Primer", "primer")]
    [InlineData("monument-pro-acryl", "Pro Acryl Spray", "Clear Matte Varnish", "varnish")]
    [InlineData("green-stuff-world", "Varnish", "Chrome Clear Coat 17 ml", "varnish")]
    [InlineData("green-stuff-world", "Spray Varnish", "Gloss Varnish", "varnish")]
    [InlineData("green-stuff-world", "Natural Earth Pigments", "Titanium White", "pigment")]
    [InlineData("green-stuff-world", "Ground Textures", "Desert Sand", "texture")]
    [InlineData("green-stuff-world", "Mud Textures", "Black Mud", "texture")]
    [InlineData("green-stuff-world", "Mud Textures", "Mud Effect Medium", "medium")]
    [InlineData("green-stuff-world", "Slime Effects", "Slime Thinner", "medium")]
    [InlineData("green-stuff-world", "Slime Effects", "Black Goo", "colour")]
    [InlineData("green-stuff-world", "Auxiliary", "Pigment Fixer", "medium")]
    [InlineData("green-stuff-world", "Auxiliary", "Paint Remover", "cleaner")]
    [InlineData("humbrol", "Humbrol Weathering Powders", "Dark Rust", "pigment")]
    [InlineData("humbrol", "Humbrol Auxiliaries", "Matt Model Cote", "varnish")]
    [InlineData("humbrol", "Humbrol Auxiliaries", "Gloss Clear Varnish", "varnish")]
    [InlineData("humbrol", "Humbrol Auxiliaries", "Smart Mud Diorama Texturing Paste", "texture")]
    [InlineData("humbrol", "Humbrol Auxiliaries", "Enamel Thinners", "medium")]
    [InlineData("humbrol", "Humbrol Enamels - Matt", "Grey Primer", "primer")]
    [InlineData("green-stuff-world", "Matt Surface", "Primer Black", "primer")]
    [InlineData("green-stuff-world", "Spray Primer", "Black Gloss Spray Paint 400ml", "primer")]
    [InlineData("green-stuff-world", "Primer", "Foam Primer and Coat - Black 250gr", "primer")]
    [InlineData("citadel-colour", "Spray", "Chaos Black", "primer")]
    [InlineData("citadel-colour", "Spray", "Mephiston Red", "primer")]
    [InlineData("citadel-colour", "Spray", "Munitorum Varnish", "varnish")]
    [InlineData("citadel-colour", "Foundation Primer (discontinued)", "Smelly Primer", "primer")]
    [InlineData("coat-darmes", "Brushscape Range", "Dark Earth", "texture")]
    [InlineData("warcolours", "Paints for undercoating", "Black", "primer")]
    [InlineData("monument-pro-acryl", "Monument Pro Acrylic Primer", "PRIME Black", "primer")]
    [InlineData("monument-pro-acryl", "Monument Pro Signature Series", "AdeptiCon Spray-Team Red Oxide", "colour")]
    [InlineData("reaper", "Master Series Paints Core Colors Primer", "Brush-On Black Primer", "primer")]
    [InlineData("scale75", "Primers", "Primer Surface Black", "primer")]
    [InlineData("mission-models", "Mission Models Primer", "Red Oxide Primer", "primer")]
    [InlineData("army-painter", "Warpaints Primer", "Alien Purple", "primer")]
    [InlineData("army-painter", "Warpaints Primer", "Matt Black", "primer")]
    [InlineData("army-painter", "D&D Nolzur's Marvelous Pigments Primer", "Grey Primer", "primer")]
    [InlineData("ammo-mig", "Primers", "One Shot Primer - Grey", "primer")]
    [InlineData("vallejo", "Diorama FX", "Still Water", "texture")]
    [InlineData("vallejo", "Diorama FX", "Atlantic Blue", "texture")]
    [InlineData("vallejo", "Diorama FX", "Terrain Fixer", "medium")]
    [InlineData("vallejo", "Diorama FX", "Alkaline White 0.5-1 mm", "basing")]
    [InlineData("vallejo", "Diorama FX", "Vulcan Black 2-5 mm", "basing")]
    [InlineData("vallejo", "Weathering FX", "Brown Thick Mud", "texture")]
    [InlineData("vallejo", "Weathering FX", "Brown Splash Mud", "texture")]
    [InlineData("vallejo", "Weathering FX", "Light Brown Mud", "texture")]   // 73.810, the chart's name for Light Brown Thick Mud
    [InlineData("vallejo", "Weathering FX", "Mud and Grass", "texture")]
    [InlineData("vallejo", "Weathering FX", "Crushed Grass", "texture")]
    [InlineData("vallejo", "Weathering FX", "Moss and Lichen", "texture")]
    [InlineData("vallejo", "Weathering FX", "Rust Texture", "texture")]
    [InlineData("vallejo", "Weathering FX", "Snow", "texture")]
    [InlineData("vallejo", "Weathering FX", "Wet Effects", "medium")]
    [InlineData("vallejo", "Weathering FX", "Engine Grime", "colour")]
    [InlineData("vallejo", "Weathering FX", "Oil Stains", "colour")]
    [InlineData("vallejo", "Weathering FX", "Rain Marks", "colour")]
    [InlineData("vallejo", "Weathering FX", "Brown Engine Soot", "colour")]
    [InlineData("vallejo", "Weathering FX", "Slimy Grime Dark", "colour")]
    [InlineData("scale75", "Soil Works", "City Dust", "pigment")]
    [InlineData("scale75", "Soil Works", "Dust In Summertime", "pigment")]
    [InlineData("scale75", "Soil Works", "Mid Ground / Earth", "pigment")]
    [InlineData("scale75", "Soil Works", "Light Rust", "colour")]
    [InlineData("scale75", "Soil Works", "Fuel And Grease", "colour")]
    [InlineData("scale75", "Soil Works", "Medium Wet", "medium")]
    [InlineData("scale75", "Soil Works", "Odorless Thinner", "medium")]
    public void Classify_RangeDecidesItsMembers(string brand, string set, string name, string expected)
    {
        Assert.Equal(expected, RoleClassifier.Classify(brand, set, name));
    }

    /// <summary>
    /// Vallejo's primer block is the one rule that reads a product code: the chart lists the five
    /// Mecha primers as bare colour names under Mecha Color, where `Grey` at 70.641 is a primer
    /// and `Grey` at 69.037 a colour. 71.097 stays a colour -- Vallejo names it Medium Gunship
    /// Gray; one retailer's "Medium Grey Primer" is a mislabel, not a fact about the pot.
    /// </summary>
    [Theory]
    [InlineData("Mecha Color", "White", "70.640", "primer")]
    [InlineData("Mecha Color", "Grey", "70.641", "primer")]
    [InlineData("Mecha Color", "Black", "70.642", "primer")]
    [InlineData("Mecha Color", "Ivory", "70.643", "primer")]
    [InlineData("Mecha Color", "Sand", "70.644", "primer")]
    [InlineData("Mecha Color", "Grey", "69.037", "colour")]
    [InlineData("Surface Primer", "Black", "70.602", "primer")]
    [InlineData("Surface Primer", "White", "74.600", "primer")]
    [InlineData("Surface Primer", "Grey", "73.601", "primer")]
    [InlineData("Model Air", "Medium Gunship Gray", "71.097", "colour")]
    [InlineData("Model Color", "Black", "70.950", "colour")]
    [InlineData("Panzer Aces", "Track Primer", "70.304", "colour")]
    [InlineData("Mecha Color", "White", null, "colour")]   // no code, no block: the name alone says nothing
    public void Classify_VallejoPrimerBlock_DecidesByCode(string set, string name, string? code, string expected)
    {
        Assert.Equal(expected, RoleClassifier.Classify("vallejo", set, name, code));
    }

    [Fact]
    public void Enrich_PassesTheProductCode()
    {
        Paint primer = MakePaint("Mecha Color", "White") with { ProductCode = "70.640" };
        Assert.Equal("primer", RoleClassifier.Enrich(primer, "vallejo").Role);
    }

    /// <summary>The utilities scattered through colour ranges are found by name.</summary>
    [Theory]
    [InlineData("citadel-colour", "Technical", "'Ardcoat", "varnish")]
    [InlineData("citadel-colour", "Technical", "Stormshield", "varnish")]
    [InlineData("citadel-colour", "Technical", "Lahmian Medium", "medium")]
    [InlineData("citadel-colour", "Technical", "Contrast Medium", "medium")]
    [InlineData("citadel-colour", "Technical", "Stirland Mud", "texture")]
    [InlineData("citadel-colour", "Technical", "Astrogranite Debris", "texture")]
    [InlineData("citadel-colour", "Technical", "Valhallan Blizzard", "texture")]
    [InlineData("citadel-colour", "Technical", "Blood For The Blood God", "colour")]
    [InlineData("citadel-colour", "Technical", "Nihilakh Oxide", "colour")]
    [InlineData("citadel-colour", "Air", "Air Caste Thinner", "medium")]
    [InlineData("vallejo", "Auxiliaries", "Airbrush Cleaner", "cleaner")]
    [InlineData("vallejo", "Auxiliaries", "Brush Restorer", "cleaner")]
    [InlineData("vallejo", "Auxiliaries", "Black Gesso", "primer")]
    [InlineData("vallejo", "Auxiliaries", "Plastic Putty", "build")]
    [InlineData("vallejo", "Auxiliaries", "Bookbinding Glue", "build")]
    [InlineData("vallejo", "Auxiliaries", "Sandy Paste", "texture")]
    [InlineData("vallejo", "Auxiliaries", "Extra Heavy Coarse Pumice", "texture")]
    [InlineData("vallejo", "Auxiliaries", "Heavy Gel Gloss", "texture")]
    [InlineData("vallejo", "Auxiliaries", "Black Lava", "texture")]
    [InlineData("vallejo", "Auxiliaries", "Gel Medium", "medium")]
    [InlineData("vallejo", "Auxiliaries", "Liquid Mask", "medium")]
    [InlineData("vallejo", "Auxiliaries", "Decal Fix", "medium")]
    [InlineData("vallejo", "Auxiliaries", "Pigment Binder", "medium")]
    [InlineData("vallejo", "Auxiliaries", "Acrylic Matt Spray Varnish", "varnish")]
    [InlineData("vallejo", "Auxiliaries", "Gloss Removable Acrylic Varnish", "varnish")]
    [InlineData("vallejo", "Premium Airbrush Color", "Clear Base", "medium")]
    [InlineData("vallejo", "Premium Airbrush Color", "Reducer", "medium")]
    [InlineData("vallejo", "Premium Airbrush Color", "Cleaner", "cleaner")]
    [InlineData("vallejo", "Premium Airbrush Color", "White Primer", "primer")]
    [InlineData("vallejo", "Xpress Color", "Medium Xpress", "medium")]
    [InlineData("vallejo", "Metal Color", "Gloss Metal Varnish", "varnish")]
    [InlineData("mr-hobby", "Mr Color", "Clear", "varnish")]
    [InlineData("mr-hobby", "Mr Color", "Flat Clear", "varnish")]
    [InlineData("mr-hobby", "Mr Color", "Semi-gloss Super Clear", "varnish")]
    [InlineData("mr-hobby", "Mr Color GX", "Super Smooth Clear", "varnish")]
    [InlineData("mr-hobby", "Mr Color GX", "Super Clear III", "varnish")]
    [InlineData("mr-hobby", "Mr Color", "Flat Base Rough", "medium")]
    [InlineData("mr-hobby", "Mr Color GX", "Super Clear III UV Cut Flat", "varnish")]
    [InlineData("mr-hobby", "Mr Color GGX", "GGX Clear UV Cut Matt", "varnish")]
    [InlineData("mr-hobby", "Mr Color Lascivus", "Smooth Pearl Coat", "varnish")]
    [InlineData("mr-hobby", "Mr Color Lascivus", "Clear White", "colour")]
    [InlineData("mr-hobby", "Mr Color Lascivus Stocking Color", "Gold Pearl Base", "medium")]
    [InlineData("mr-hobby", "Acrysion Base Color", "Base White", "colour")]
    [InlineData("mr-hobby", "Mr Surfacer Spray", "Mr Finishing Surfacer 1500 Black", "primer")]
    [InlineData("mr-hobby", "Aqueous Top Coat Spray", "Premium Top Coat Matt", "varnish")]
    [InlineData("mr-hobby", "Mr Weathering Paste", "Mud White", "texture")]
    [InlineData("mr-hobby", "Thinners and Cleaners", "Mr Color Leveling Thinner 400 ml", "medium")]
    [InlineData("mr-hobby", "Thinners and Cleaners", "Mr Tool Cleaner 250 ml", "cleaner")]
    [InlineData("mr-hobby", "Yakumo", "Dry Mud", "texture")]
    [InlineData("mr-hobby", "Yakumo", "Light Dust", "pigment")]
    [InlineData("mr-hobby", "Yakumo", "Rust", "colour")]
    [InlineData("tamiya", "Lacquer Paint", "Pearl clear", "varnish")]
    [InlineData("tamiya", "Lacquer Paint", "Semi gloss clear", "varnish")]
    [InlineData("tamiya", "Lacquer Paint", "Lacquer thinner", "medium")]
    [InlineData("tamiya", "Acrylics Mini Gloss", "Flat base", "medium")]
    [InlineData("reaper", "Master Series Paints Core Colors", "Brush-on Sealer", "varnish")]
    [InlineData("reaper", "Master Series Paints Core Colors", "Anti-Shine Additive", "medium")]
    [InlineData("reaper", "Master Series Paints Core Colors", "Flow Improver", "medium")]
    [InlineData("army-painter", "Warpaints Air", "Anti-shine Varnish, 100 ml", "varnish")]
    [InlineData("army-painter", "Warpaints Air", "Matt Black Primer, 100 ml", "primer")]
    [InlineData("army-painter", "Warpaints Fanatic Wash", "Brush-On Primer", "primer")]
    [InlineData("army-painter", "Warpaints Fanatic", "Warpaints Stabilizer", "medium")]
    [InlineData("army-painter", "Warpaints Wash", "Quickshade Wash Mixing Medium", "medium")]
    [InlineData("ak-interactive", "Weathering Effects", "Oxidizing Agent", "medium")]
    [InlineData("ak-interactive", "Figures", "Glaze Medium -90-", "medium")]
    [InlineData("ak-real-color", "Real Colors - Standard", "Flat Varnish", "varnish")]
    [InlineData("ammo-mig", "Acrylics", "Matt Varnish", "varnish")]
    [InlineData("humbrol", "Humbrol Aerosol Sprays", "Primer", "primer")]
    [InlineData("humbrol", "Humbrol Acrylics - Gloss", "Satin Varnish", "varnish")]
    [InlineData("p3", "P3 Paints", "Mixing Medium", "medium")]
    [InlineData("monument-pro-acryl", "Monument Pro Acrylic Paints", "Metallic Medium", "medium")]
    [InlineData("mission-models", "Mission Models", "Transparent Medium", "medium")]
    [InlineData("coat-darmes", "Fantasy Range", "Grey Primer", "primer")]
    public void Classify_NameDecidesTheUtilitiesInsideColourRanges(string brand, string set, string name, string expected)
    {
        Assert.Equal(expected, RoleClassifier.Classify(brand, set, name));
    }

    /// <summary>
    /// The traps, each one measured before its rule was written: MEDIUM, PRIMER, DUST, SAND, MUD,
    /// RUST, CLEAR and PIGMENT(S) as colour words or range words. Every one is a colour.
    /// </summary>
    [Theory]
    [InlineData("ak-interactive", "AFV", "Red Primer Base")]
    [InlineData("ak-interactive", "AFV", "Red Primer Shine")]
    [InlineData("ammo-mig", "Primers", "Red Primer  High Lights")]
    [InlineData("ammo-mig", "Primers", "Red Primer Base")]
    [InlineData("vallejo", "Panzer Aces", "Track Primer")]
    [InlineData("scale75", "Warfront Range", "Rotbraun Primer")]
    [InlineData("mr-hobby", "Mr Color", "Chromate Yellow Primer Fs33481")]
    [InlineData("ak-interactive", "Air (3rd Gen)", "Wwi German Grey-green Primer")]
    [InlineData("ak-interactive", "Air", "FS 36118 Medium Gunship Grey")]
    [InlineData("humbrol", "Humbrol Aerosol Sprays - Satin", "Medium Sea Grey")]
    [InlineData("kimera-kolors", "Kimera Kolors Expansion Set 1", "Oxide Brown Medium")]
    [InlineData("mission-models", "Mission Models", "Sea Grey Medium RAF WWII BS 637")]
    [InlineData("green-stuff-world", "Liquid Pigments", "Medium Earth")]
    [InlineData("ammo-mig", "Acrylics", "Medium Rust")]
    [InlineData("ak-real-color", "Real Colors - Standard", "Clear Smoke")]
    [InlineData("ak-real-color", "Real Colors - Standard", "Clear Red")]
    [InlineData("mr-hobby", "Mr Clear Color GX", "Clear Black")]
    [InlineData("citadel-colour", "Air", "Angron Red Clear")]
    [InlineData("citadel-colour", "Base", "Zandri Dust")]
    [InlineData("citadel-colour", "Dry", "Ryza Rust")]
    [InlineData("army-painter", "Warpaints Air", "Fairy Dust")]
    [InlineData("army-painter", "Skin Tones Paint Set", "Pearl Pigment Toner")]
    [InlineData("army-painter", "D&D Nolzur's Marvelous Pigments", "Abyssal Black")]
    [InlineData("army-painter", "Warpaints", "Wet Mud")]
    [InlineData("army-painter", "Warpaints Fanatic", "Lava Orange")]
    [InlineData("kimera-kolors", "Kimera Kolors Pure Pigments", "Carbon Black")]
    [InlineData("mr-hobby", "Primary Color Pigments", "Cyan")]
    [InlineData("mr-hobby", "Aqueous Hobby Color", "Cement Gray")]
    [InlineData("vallejo", "Game Color Special FX", "Rust")]
    [InlineData("vallejo", "Wash FX", "Desert Dust")]
    [InlineData("vallejo", "Model Color", "Black Glaze")]
    [InlineData("ak-interactive", "General", "Varnished Wood")]
    [InlineData("ak-interactive", "General", "Dust")]
    [InlineData("ak-interactive", "General", "Wood Base")]
    [InlineData("ak-interactive", "Standard (3rd Gen)", "Snow Blue")]
    [InlineData("ak-interactive", "Weathering Effects", "Streaking Grime")]
    [InlineData("ak-interactive", "Weathering Effects", "Dust Effects")]
    [InlineData("ak-interactive", "Xtreme Metal", "Xtreme Metal Black Base 30ml")]
    [InlineData("green-stuff-world", "Dry Brush", "Metallic Dry Brush - Cursed Gold 30 ml")]
    [InlineData("green-stuff-world", "Effects", "Blood effect - True Blood")]
    [InlineData("green-stuff-world", "Chrome", "Airbrush")]
    [InlineData("mission-models", "Mission Models", "Gloss Black Base for Chrome")]
    [InlineData("two-thin-coats", "Acrylic", "Bone Wash")]
    [InlineData("foundry", "Foundry Paint System", "Base Sand")]
    [InlineData("turbo-dork", "Turbo Dork", "Ground Is Lava")]
    [InlineData("scale75", "Inktensity Range", "Inktense Black")]
    public void Classify_TheTrapsStayColour(string brand, string set, string name)
    {
        Assert.Equal("colour", RoleClassifier.Classify(brand, set, name));
    }

    /// <summary>
    /// Hobby hardware a chart should never list but a harvest can. No archived record matches
    /// today; the rule exists so the first dropper bottle a harvest brings gets the honest role
    /// rather than `colour`.
    /// </summary>
    [Theory]
    [InlineData("vallejo", "Auxiliaries", "Mixing Balls", "tool")]
    [InlineData("ak-interactive", "Weathering Effects", "Empty Dropper Bottle 17ml", "tool")]
    [InlineData("vallejo", "Auxiliaries", "Plastic Palette", "tool")]
    public void Classify_HardwareGetsTheHonestRole(string brand, string set, string name, string expected)
    {
        Assert.Equal(expected, RoleClassifier.Classify(brand, set, name));
    }

    [Fact]
    public void Enrich_AlwaysWritesARole_AndColourIsTheDefault()
    {
        Paint enriched = RoleClassifier.Enrich(MakePaint("Some Set", "Some Paint"), "Unknown Brand");
        Assert.Equal("colour", enriched.Role);

        // And it preserves everything else.
        Paint paint = MakePaint("Model Color", "Black") with { ProductCode = "70.950", VolumeMl = 18, Type = "Standard" };
        Paint result = RoleClassifier.Enrich(paint, "vallejo");
        Assert.Equal("70.950", result.ProductCode);
        Assert.Equal(18, result.VolumeMl);
        Assert.Equal("Standard", result.Type);
        Assert.Equal("colour", result.Role);
    }

    [Fact]
    public void Vocabulary_IsClosed_AndTheColourlessRolesAreInsideIt()
    {
        Assert.Equal(
            ["colour", "primer", "varnish", "medium", "cleaner", "texture", "pigment", "applicator", "tool", "basing", "build"],
            RoleClassifier.Roles);
        Assert.All(RoleClassifier.ColourlessRoles, r => Assert.Contains(r, RoleClassifier.Vocabulary));
        Assert.Equal(new HashSet<string> { "varnish", "medium", "cleaner" }, RoleClassifier.ColourlessRoles);
    }
}
