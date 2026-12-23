namespace WarHub.PaintCatalog.Tool.Configuration;

/// <summary>
/// Deterministic volume and packaging lookup from (brand slug, set). The Citadel Colour rules
/// apply to Warhammer Colour too (<see cref="BrandRegistry.IsGw"/>): one range, two labels.
/// </summary>
public static class VolumeTable
{
    private static readonly List<VolumeRule> Rules =
    [
        // Citadel Colour, and its successor label Warhammer Colour (see Lookup)
        new("citadel-colour", ["Base", "Layer", "Dry", "Glaze", "Edge", "Foundation"], 12, "pot"),
        // Air ships at 24 ml, not 12. It was lumped in with Base/Layer above from this repo's first
        // commit, which made all 78 Air paints 12 ml -- a value with no support anywhere in the
        // data. Measured 2026-07-31 over the committed trade extract: of 926 rows across all 20
        // workbooks whose description names an `AIR:` paint with a size, 926 say `(24ML)` and ZERO
        // say 12; GW's own SIZE column agrees 47/47 on the barcode workbook, and 211 Citadel-Air
        // product names across five independent sources (three retailers, a barcode DB and the
        // trade sheets) all say 24.
        //
        // 24 is era-dependent, and this matters: Citadel Air LAUNCHED in September 2015 at 12 ml
        // and moved to 24 ml in June 2019 (GW's own webstore copy, "usable straight from the 12ml
        // pot", against its June-2019 catalogue listing all 78 Air products as `(24ml) (2019)` with
        // "now in a larger pot"). So a 12 ml Air pot really existed -- it is simply not what any
        // record here describes. Every Air paint in this catalog is post-2019: 30 of the 33 that
        // this rule newly corrects carry a GW-authored `(24ML)` in their own trade-register
        // description (the other 3 only miss an exact name match), and the catalog's 78 Air paints
        // map exactly onto the post-2019 SSC block 28-01..28-80.
        //
        // A PRE-2019 12 ml pot is therefore a different product with its own code and barcode, and
        // must NOT inherit this constant -- give it a roster release or an override. That is
        // also why this stays a per-(brand, set) constant rather than becoming a claim about the
        // range for all time.
        //
        // This is a TABLE fix rather than 33 entries in the barcode bridge of the time because that
        // bridge read RESOLVED observations, which only hold live SKUs: 31 of the 33 stragglers
        // were culled from GW's register on 2022-06-13 and can never be reached by it. The 2022
        // event is a re-code plus a cull, NOT a repack -- every one of the 30 Air rows in the
        // `Code Changes` register carries the same `(24ML)` description on both sides with its
        // SSC preserved, while both the product code and the barcode change. So the generations
        // are distinct products of identical volume, and the pre-2022 pots were 24 ml too.
        new("citadel-colour", ["Air"], 24, "pot"),
        new("citadel-colour", ["Shade", "Contrast"], 18, "pot"),
        new("citadel-colour", ["Technical"], 24, "pot"),
        new("citadel-colour", ["Spray"], 400, "spray"),

        // Vallejo — various ranges
        // Vallejo's own shop prints 18 ml on every colour of these ranges that states a size. The
        // three below them left the range at 17 ml, before Vallejo changed the label.
        new("vallejo", ["Model Color", "Game Color", "Game Color Special FX", "Game Color Wash", "Xpress Color", "Xpress Color Intense",
            "Model Air", "Mecha Color", "Squidmar Color", "Surface Primer"], 18, "dropper"),
        new("vallejo", ["Game Air", "Panzer Aces", "Nocturna Models"], 17, "dropper"),
        new("vallejo", ["Metal Color"], 32, "dropper"),
        new("vallejo", ["True Metallic Metal"], 18, "dropper"),
        new("vallejo", ["Pigment FX"], 35, "jar"),
        new("vallejo", ["Wash FX"], 35, "dropper"),
        new("vallejo", ["Weathering FX"], 40, "jar"),
        // AK prints "18ml" on the page of every 3rd Gen colour it lists (482 of 482, 2026-12-23). The
        // harvest carries that; these rows are for the paints its shop no longer lists.
        new("ak-interactive", ["AFV (3rd Gen)", "Air (3rd Gen)", "Auxiliary (3rd Gen)", "Color Punch (3rd Gen)", "Figures (3rd Gen)",
            "Ink (3rd Gen)", "Intense (3rd Gen)", "Metallic (3rd Gen)", "Pastel (3rd Gen)", "Primer (3rd Gen)", "Standard (3rd Gen)", "Quick Gen"], 18, "dropper"),
        // Xtreme Metal, promoted 2026-08-09 with no rule, so all 23 records took the brand-wide
        // 17 ml below while their own committed NAME said 30 -- `Xtreme Metal Aluminium 30ml`
        // published as `volumeMl: 17`. Measured 2026-08-11: 23 of 23 names state a volume, all 23
        // state 30, and 23 of 23 carried 17. Two independent signals agree against the table --
        // the record's name and the store title in the mfr-ak-interactive evidence -- which is the
        // same pair the Green Stuff World rows below were justified on.
        // `dropper` restates what all 23 already carry, so it asserts nothing new; writing null
        // would CLEAR the container on 23 records, a different change than the one intended.
        new("ak-interactive", ["Xtreme Metal"], 30, "dropper"),
        // The enamel washes, filters, streaks and deposits come in 35 ml jars. AK's page gives no
        // size; the shops do (AK012, AK045, AK046 and the box AK064, "3x 35ml enamel", 2026-12-23).
        // The panel liners state their own 30 ml, and the three acrylic effects are in overrides.yaml.
        new("ak-interactive", ["Weathering Effects"], 35, "jar"),
        new("vallejo", ["Liquid Gold"], 35, "jar"),
        new("vallejo", ["Premium Airbrush Color"], 60, "bottle"),
        new("vallejo", ["Hobby Paint"], 400, "spray"),
        new("vallejo", ["Arte Deco"], 60, "dropper"),

        // Army Painter
        new("army-painter", ["Warpaints", "Warpaints Air", "Warpaints Fanatic", "Warpaints Fanatic Wash", "Warpaints Historical", "Warpaints Tone",
            "Warpaints Wash", "John Blanche Masterclass", "Metallic Colours Paint Set", "Quickshade Washes Set", "Skin Tones Paint Set",
            "Skin Tones Paint Set - Washes", "Speedpaint Set", "Speedpaint Set 2.0"], 18, "dropper"),
        // The Dungeons & Dragons line is smaller.
        new("army-painter", ["D&D Nolzur's Marvelous Pigments", "D&D Nolzur's Marvelous Pigments Primer", "D&D Nolzur's Marvelous Pigments Wash",
            "D&D Undead Set", "D&D Underdark Set"], 12, "dropper"),
        // Two brush-on primers share the range with the cans; overrides.yaml states them.
        new("army-painter", ["Warpaints Primer"], 400, "spray"),
        new("army-painter", ["GameMaster"], 300, "spray"),
        new("army-painter", ["Quickshade Dip"], 250, "tin"),

        // AK Interactive
        new("ak-interactive", null, 17, "dropper"),

        // AK Real Color: the glass jars. The harvest states the size of the bottles that replaced them.
        new("ak-real-color", null, 10, "jar"),

        // Scale75
        new("scale75", ["Artist Range", "Scalecolor Floww"], 20, "tube"),
        new("scale75", ["Primers"], 60, "bottle"),
        new("scale75", ["Soil Works"], 30, "bottle"),
        new("scale75", null, 17, "dropper"),

        // Monument (Pro Acryl)
        new("monument-pro-acryl", null, 22, "dropper"),

        // Kimera Kolors
        new("kimera-kolors", null, 30, "dropper"),

        // Turbo Dork
        // Every paint here is the bottle with a TDK code and an 850… barcode, which the shop's own
        // pictures and the retailers call 22 ml (2026-12-23). The 20 ml one before it had other codes.
        new("turbo-dork", null, 22, "dropper"),

        // Reaper
        new("reaper", null, 15, "dropper"),

        // P3
        // The RELAUNCHED range is 18 ml too, but it is not a pot: Steamforged ships it in a
        // dropper bottle with a preloaded mixing ball. That difference is not cosmetic here --
        // `container: pot` on the original Privateer Press records against `dropper` on these is
        // half of why the relaunch is minted as its own set (`P3 Paints`) rather than backfilled
        // onto them (gen_paint_harvest.py's `bridge_p3`, and the reverted backfill in PR #128).
        // Without this rule the brand-wide default below would stamp `pot` on all 110 and erase
        // the distinction inside the very file that exists to record it.
        //
        // Ordered before the brand-wide rule because `Lookup` is first-match-wins and a
        // set-filtered rule that sits after an unfiltered one for the same brand is unreachable.
        new("p3", ["P3 Paints"], 18, "dropper"),
        new("p3", null, 18, "pot"),

        // Tamiya
        new("tamiya", ["Tamiya Spray", "Aircraft Spray", "Polycarbonate Spray"], 100, "spray"),
        new("tamiya", ["Acrylics Flat", "Acrylics Gloss"], 23, "jar"),
        new("tamiya", null, 10, "jar"),

        // Humbrol
        new("humbrol", ["Humbrol Aerosol Sprays", "Humbrol Aerosol Sprays - Matt", "Humbrol Aerosol Sprays - Satin"], 150, "spray"),
        new("humbrol", ["Humbrol Acrylics - Gloss", "Humbrol Acrylics - Matt", "Humbrol Acrylics - Metallics", "Humbrol Acrylics - Satin"], 14, "dropper"),
        new("humbrol", null, 14, "tin"),

        // Coat D'Armes
        new("coat-darmes", null, 18, "pot"),

        // Foundry
        new("foundry", null, 20, "pot"),

        // Green Stuff World
        // Five ranges GSW does not sell in the 17 ml dropper the brand-wide rule below assumes.
        // That rule is a FLOOR for a catalogue that is mostly 17 ml droppers, and it was stamping a
        // flat 17 onto records whose own barcode says otherwise. Measured 2026-08-06 by joining
        // every committed record's `ean` to data/evidence/products/mfr-greenstuffworld/
        // observations.jsonl on `hints.ml`: 412 records, 400 carry an ean, 400 join, 158 of those
        // joins carry an ml hint, and 79 of the 158 CONTRADICT `volumeMl: 17` -- 240 ml x30,
        // 30 ml x20, 400 ml x18, 60 ml x11. Two independent signals agree on all 79 with ZERO
        // disagreements and zero abstentions: the evidence hint, and the record's own NAME, which
        // already spells the volume out ("Spray Chameleon Emerald Getaway 400ml", "Paint 60 ml").
        //
        // These three rows reach 64 of the 79 and ONLY those 64, because each of the five sets is
        // volume-uniform AND fully evidenced -- every member carries an ml hint, so no record is
        // dragged to a constant that was never measured for it: Flexible 26/26 at 240, Dry Brush
        // 20/20 at 30, Spray Primer 9/9 + Chameleon Spray 7/7 + Chrome Spray 2/2 at 400. The
        // harvest adds nothing here either (all 64 of its additions in these sets dedup against a
        // record that already exists, HarvestApplier.cs:124-134), so the population is exactly 64.
        //
        // THE REMAINING 15 ARE NOT A TABLE PROBLEM. Primer (240 x3, 60 x6, and two `Foam Primer
        // and Coat … 250gr` sold by WEIGHT with no ml at all), Varnish (17 x4, 60 x4, 240 x1) and
        // Blackest Black (17 x1, 60 x1) are genuinely mixed -- `Gloss Black Primer` ships as both a
        // 60 and a 240 ml bottle under two barcodes -- so no per-set constant is right for them and
        // a Primer row would additionally stamp ml on the two records measured in grams. They are
        // asserted per record in data/paints/overrides.yaml instead. Same reason there is no
        // `Dipping Inks` row: that set is 36 records at an evidenced 17 beside 33 at an evidenced
        // 60, and a rule at 60 would flip all 31 pots minted in c709958.
        //
        // ORDER IS LOAD-BEARING. `Lookup` returns on the FIRST rule matching the brand and a null
        // set list matches every set (:196-199), so placed after the brand-wide row below these
        // three could never fire and the repair would look simply unapplied. AK Interactive
        // :54-55 above its own default at :65 is the same shape.
        //
        // `spray` IS ASSERTED; `dropper` IS ONLY CARRIED. As of 2026-08-06 `Packaging` IS nullable
        // and a "fix the volume, leave the container alone" row is now expressible (see VolumeRule
        // below) -- these two rows are NOT changed to use it, because flipping them to null would
        // move 46 genuinely volume-sold records from `dropper` to nothing, which is a separate
        // question from the one the weight change came to answer. For the 18 aerosols three
        // signals agree 18/18: the name contains "Spray", the
        // evidence `categorySlug` is colour-primers-spray / colorshift-chameleon-spray /
        // chrome-spray-paint, and the size is 400 ml -- and no GSW record at any other volume is
        // named "Spray". That is a claim, with Citadel :44 as precedent. For Flexible and Dry Brush
        // the evidence carries NO packaging signal whatever (hint keys across all 477 rows are only
        // category, categorySlug, reference, ml), so `dropper` here restates what the brand-wide
        // rule already wrote and asserts nothing new. A 240 ml Flexible paint is very probably not
        // a dropper bottle, but the committed vocabulary is exactly dropper/jar/pot/tin/spray
        // (re-measured 2026-08-06 across the 21 brand files: 5385/1449/924/115/30, plus 644 null
        // -- the same five strings this table uses, and no `packaging:` override exists anywhere
        // in data/paints), and none of them is defensible for a squeeze bottle. It stays visibly
        // wrong rather than confidently wrong. The figures quoted here before were 5399/1449/924/
        // 115/12: they describe the state BEFORE the spray row at :151 existed and were already
        // stale when this comment was written.
        new("green-stuff-world", ["Spray Primer", "Chameleon Spray", "Chrome Spray"], 400, "spray"),
        new("green-stuff-world", ["Flexible"], 240, "dropper"),
        new("green-stuff-world", ["Dry Brush"], 30, "dropper"),
        new("green-stuff-world", null, 17, "dropper"),

        // Mr Hobby. The ranges read from the maker's own list bring their sizes with them
        // (data/paints/lists/mr-hobby.yaml), and it prints none for Yakumo, whose jars differ.
        new("mr-hobby", ["Yakumo"], null, null),
        new("mr-hobby", ["Mr Color Spray", "Gundam Color Spray"], 100, "spray"),
        new("mr-hobby", ["Mr Color GX", "Mr Metallic Color GX", "Mr Clear Color GX", "Mr Crystal Color", "Mr Color Lascivus", "Primary Color Pigments",
            "Mr Color Super Metallic"], 18, "jar"),
        new("mr-hobby", null, 10, "jar"),

        // Warcolours
        new("warcolours", null, 15, "dropper"),

        // Mission Models
        new("mission-models", null, 30, "dropper"),

        // The Colour Forge, whose every can says 500 ml
        new("colour-forge", null, 500, "spray"),

        // Two Thin Coats
        new("two-thin-coats", null, 15, "dropper"),

        // AMMO by Mig Jimenez
        new("ammo-mig", ["Washes"], 35, "jar"),
        new("ammo-mig", null, 17, "dropper"),
    ];

    /// <summary>
    /// Looks up the net-contents claim for a brand/set combination.
    /// Returns null if no match found; a match may still abstain on any individual field.
    /// </summary>
    public static (int? VolumeMl, string? Packaging, int? WeightG)? Lookup(string brandSlug, string set)
    {
        string ruleSlug = BrandRegistry.IsGw(brandSlug) ? BrandRegistry.CitadelColour : brandSlug;
        foreach (VolumeRule rule in Rules)
        {
            if (!string.Equals(rule.BrandSlug, ruleSlug, StringComparison.Ordinal))
                continue;

            // If rule has specific sets, match against them
            if (rule.Sets is not null)
            {
                // Match set name, handling discontinued suffix
                string cleanSet = set.Contains("(discontinued)", StringComparison.OrdinalIgnoreCase)
                    ? set[..set.IndexOf('(')].Trim()
                    : set;

                if (rule.Sets.Any(s => string.Equals(s, cleanSet, StringComparison.OrdinalIgnoreCase)))
                {
                    return (rule.VolumeMl, rule.Packaging, rule.WeightG);
                }
            }
            else
            {
                // Brand-wide default (no specific set filter)
                return (rule.VolumeMl, rule.Packaging, rule.WeightG);
            }
        }

        return null;
    }

    /// <summary>
    /// EVERY FIELD BUT THE BRAND IS OPTIONAL, and that is the point of the 2026-08-06 widening.
    /// The shape used to be <c>(string, IReadOnlyList&lt;string&gt;?, int VolumeMl, string
    /// Packaging)</c> with both content fields NON-nullable, which made three statements literally
    /// inexpressible: "this range is sold by weight", "I know the pot size but not the container"
    /// and its converse. The comment at :132-149 above records the third case being worked around
    /// by writing a `dropper` the evidence does not support. All 38 rules below compile verbatim
    /// -- an `int` literal binds to `int?`, a string literal to `string?`, and <c>WeightG</c> is a
    /// trailing optional -- and <see cref="Enrichment.VolumeEnricher"/> now folds the result
    /// through <see cref="Models.NetContents.Merge"/>, which is identity for a rule that states
    /// both fields. So this widening changes ZERO records; it only stops the table lying when it
    /// does not know.
    ///
    /// NO ROW USES <c>WeightG</c> TODAY and none should be added speculatively. Measured
    /// 2026-08-06 across 8,547 paint records: no (brand, set) is weight-sold as a RANGE. The two
    /// weight-sold records both sit in Green Stuff World `Primer`, which is genuinely mixed
    /// (240 ml x3, 60 ml x6, plus the two 250 g tubs) -- the :118-125 comment already says no
    /// `Primer` constant can be right -- so they are asserted per record in
    /// data/paints/overrides.yaml, not here. A row belongs here only when an entire set is sold by
    /// mass, and then it should also leave <c>Packaging</c> null rather than pick a lie out of the
    /// dropper/jar/pot/tin/spray vocabulary, none of which describes a tub.
    /// </summary>
    private record VolumeRule(
        string BrandSlug,
        IReadOnlyList<string>? Sets,
        int? VolumeMl,
        string? Packaging,
        int? WeightG = null);
}
