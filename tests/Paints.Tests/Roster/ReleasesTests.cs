using WarHub.Catalog.Core;
using static WarHub.Catalog.Paints.Tests.SmallRoster;

namespace WarHub.Catalog.Paints.Tests;

public class ReleasesTests
{
    private const string A = "99100000001", B = "99100000002", C = "99100000003", D = "99100000004", Japan = "56100000001", Europe = "80100000001";

    [Fact]
    public void The_label_of_the_new_brand_starts_a_release_that_takes_the_place_of_the_old_one()
    {
        var small = new SmallRoster
        {
            Trade =
            [
                Row(B, "BASE: RED (12ML) (6-PACK)", ean: Ean(1)),
                Row(C, "B: RED 12ML ROW X6", ean: Ean(3), sheets: ["Paint"], type: "ROW", replaces: [B]),
                Row(Japan, "B: RED 12ML JUC X6", ean: Ean(4), sheets: ["Paint"], type: "JUC", replaces: [B]),
            ],
            Register = [Inserted("2020-05-04", A), Recoded("2022-04-04", A, B), Recoded("2026-03-09", B, C, "B: RED 12ML ROW X6")],
            Shop = [Page(C, "Base: Red", ml: 12, image: "https://a/red.png")],
        };
        var (old, now) = (small.Citadel("gw:21-01/base/12ml"), small.Warhammer("gw:21-01/base/12ml"));

        Assert.Equal((Status.Discontinued, StatusBasis.Superseded, Day("2026-03-09"), Day("2020-05-04")), (old.Status, old.StatusBasis, old.StatusDate, old.Introduced));
        Assert.Equal([new() { Code = A, Introduced = Day("2020-05-04"), Withdrawn = Day("2022-04-04") }, new() { Code = B, Ean = Ean(1), Introduced = Day("2022-04-04"), Withdrawn = Day("2026-03-09") }], old.Skus);
        Assert.Equal((B, Ean(1), new ReleaseLink("warhammer-colour", "gw:21-01/base/12ml", Succession.Relabel)), (old.ProductCode, old.Ean, old.SupersededBy));

        Assert.Equal((Status.Current, StatusBasis.GwStorefront, null, Day("2026-03-09")), (now.Status, now.StatusBasis, now.StatusDate, now.Introduced));
        Assert.Equal([new() { Code = Japan, Ean = Ean(4), Region = "JUC" }, new() { Code = C, Ean = Ean(3), Region = "ROW", Introduced = Day("2026-03-09"), Listed = true }], now.Skus);
        Assert.Equal((C, Ean(3), $"https://a/{C}", "https://a/red.png"), (now.ProductCode, now.Ean, now.Url, now.ImageUrl));
        Assert.Equal([Ean(4)], now.AdditionalEans);
        Assert.Equal([new("citadel-colour", "gw:21-01/base/12ml", Succession.Relabel)], now.Supersedes);
        Assert.Equal(("gw:21-01", "Red", NameSource.Storefront), (old.Lineage, old.Name, old.NameSource));
        Assert.Empty(small.Refused);
    }

    [Fact]
    public void The_price_is_what_the_shop_asks_or_what_the_last_archived_page_asked()
    {
        var small = new SmallRoster
        {
            Trade = [Row(B, "BASE: RED (12ML)", ean: Ean(1)), Row(C, "BASE: BLUE (12ML)", "21-02", Ean(2)), Row(D, "BASE: OLIVE (12ML)", "21-03", Ean(3))],
            Shop = [Page(B, "Base: Red", ml: 12) with { PriceGbp = 2.85m, PriceSince = Day("2026-12-22") }],
            FormerShop =
            [
                Copy(B, "Base: Red", "20190612", 2.55m), Copy(C, "Base: Blue", "20190612", 2.55m), Copy(C, "Base: Blue", "20210301", 2.75m), Copy(C, "Base: Blue", "20220301", null),
            ],
        };
        Assert.Equal((2.85m, Day("2026-12-22")), (small.Citadel("gw:21-01/base/12ml").PriceGbp, small.Citadel("gw:21-01/base/12ml").PriceDate));
        Assert.Equal((2.75m, Day("2021-03-01")), (small.Citadel("gw:21-02/base/12ml").PriceGbp, small.Citadel("gw:21-02/base/12ml").PriceDate));
        Assert.Equal((null, null), (small.Citadel("gw:21-03/base/12ml").PriceGbp, small.Citadel("gw:21-03/base/12ml").PriceDate));

        static Observation Copy(string code, string name, string day, decimal? price) => FormerPage(code, name, url: $"https://web.archive.org/web/{day}000000/https://a/{code}") with { PriceGbp = price };
    }

    [Theory]
    [InlineData("22-01", "OLIVE (12ML)", null, "Layer")]
    [InlineData("27-20", "C: OLIVE (12ML)", null, "Contrast")] // it moved and kept its number
    [InlineData("27-20", "C: OLIVE (12ML)", "Shade", "Shade")]
    [InlineData("27-20", "TN: OLIVE (12ML)", "Technical", "Tone Pro")]
    [InlineData("27-20", "OLIVE (12ML)", "Layer | Tone Pro", "Tone Pro")]
    [InlineData("22-01", "A: OLIVE (24ML)", null, "Air")]
    [InlineData("20-01", "B: OLIVE (12ML)", "Base", "Tone Pro")]
    public void The_set_is_what_the_shop_says_then_the_label_then_the_short_code(string shortCode, string text, string? line, string set)
    {
        var small = new SmallRoster { Trade = [Row(A, text, shortCode)], Shop = line is null ? [] : [Page(A, "Olive", line)] };
        Assert.Equal(set, Assert.Single(small.Releases).Set);
        Assert.Equal(set == "Tone Pro" ? "warhammer-colour" : "citadel-colour", Assert.Single(small.Result.Rosters).Key);
    }

    [Theory]
    [InlineData("SPRAY BLACK (UK/ROW) (6-PK)", null, null, "citadel-colour", "Spray", "ROW")]
    [InlineData("SPRAY BLACK (N/EUROPE)", null, null, "citadel-colour", "Spray", "ROE")]
    [InlineData("SPRAY BLACK (R/O EUROPE)", null, null, "citadel-colour", "Spray", "ROE")]
    [InlineData("SPRAY BLACK (ROW) (ROE)", null, null, "citadel-colour", "Spray", null)]
    [InlineData("SPRAY BLACK 400ML row X6", null, null, "warhammer-colour", "Spray", "ROW")]
    [InlineData("SPRAY BLACK", "Paint", "JUC", "warhammer-colour", "Spray", "JUC")]
    [InlineData("SPRAY BLACK", "Paint", null, "warhammer-colour", "Tone Pro", null)] // only the list of Tone Pro leaves the region out
    [InlineData("SPRAY BLACK", "Paints", "JUC", "citadel-colour", "Spray", null)]
    public void The_brand_and_the_region_come_from_the_label_and_the_list_of_new_codes(string text, string? sheet, string? type, string brand, string set, string? region)
    {
        var small = new SmallRoster { Trade = [Row(A, text, "62-01", sheets: sheet is null ? null : [sheet], type: type)] };
        var release = Assert.Single(small.Result.Rosters[brand].Releases);
        Assert.Equal((set, region), (release.Set, release.Skus[0].Region));
    }

    [Fact]
    public void A_code_in_place_of_another_is_not_on_the_list_of_Tone_Pro() =>
        Assert.Equal("Spray", Assert.Single(new SmallRoster { Trade = [Row(A, "SPRAY BLACK", "62-01", sheets: ["Paint"], replaces: [B])] }.Releases).Set);

    [Fact]
    public void A_code_that_only_a_newer_one_names_has_the_short_code_and_the_barcode_that_stand_there()
    {
        var old = Hint.Of(new[] { new { productCode = A, ssc = "21-01", ean = Ean(1) } });
        var small = new SmallRoster
        {
            Trade = [Row(B, "RED") with { Hints = new() { ["sscCode"] = "21-01", ["supersedes"] = old } }],
            Register = [Recoded("2022-01-01", C, D, "RED") with { OldEan = Ean(3) }],
        };
        Assert.Equal([$"{A} {Ean(1)}", $"{B} ", $"{C} {Ean(3)}", $"{D} "], Assert.Single(small.Releases).Skus.Select(sku => $"{sku.Code} {sku.Ean}").ToList());
    }

    [Fact]
    public void The_text_of_a_change_of_code_says_nothing_of_the_region_and_the_codes_of_two_regions_show_it()
    {
        var small = new SmallRoster { Register = [Recoded("2021-01-01", Europe, A, "BLACK SPRAY (ROE)", "62-01"), Inserted("2021-01-01", Japan, "BLACK SPRAY", "62-01")] };
        Assert.Equal(["56100000001 JUC", "80100000001 ROE", "99100000001 "], Assert.Single(small.Releases).Skus.Select(sku => $"{sku.Code} {sku.Region}").ToList());
    }

    [Fact]
    public void A_code_without_a_size_joins_the_only_size_there_is()
    {
        var one = new SmallRoster { Trade = [Row(A, "RED"), Row(B, "RED", ml: 12)] };
        Assert.Equal([A, B], Assert.Single(one.Releases).Skus.Select(sku => sku.Code).ToList());
        var two = new SmallRoster { Trade = [Row(A, "RED"), Row(B, "RED", ml: 12), Row(C, "RED (24ML)")] };
        Assert.Equal(["gw:21-01/base/12ml", "gw:21-01/base/24ml"], two.Releases.Select(release => release.ReleaseKey).ToList());
        Assert.Contains($"{A} has no size, and 21-01 Base has 12 and 24 ml", two.Refused, StringComparer.Ordinal);
        var none = new SmallRoster { Trade = [Row(A, "RED (24ML)", ml: 12)] };
        Assert.Equal("gw:21-01/base", Assert.Single(none.Releases).ReleaseKey);
        Assert.Equal([$"{A} has the sizes 12 and 24 ml, so it counts as without one"], none.Refused);
        // Every text of a code can state it, and the shop.
        Assert.Equal("gw:21-01/base/12ml", Assert.Single(new SmallRoster { Trade = [Row(A, "RED")], Register = [Inserted("2022-01-01", A)] }.Releases).ReleaseKey);
        Assert.Equal("gw:21-01/base/12ml", Assert.Single(new SmallRoster { Trade = [Row(A, "RED")], Shop = [Page(A, "Red", ml: 12)] }.Releases).ReleaseKey);
    }

    [Fact]
    public void Only_codes_with_one_short_code_of_a_paint_are_paints()
    {
        var small = new SmallRoster
        {
            Trade = [Row(A, "BLACK SPRAY", "62-01-99"), Row(B, "BRUSH", "63-01"), Row(C, "RED", "21-01")],
            Register = [Inserted("2022-01-01", C, "RED", "21-02"), Inserted("2022-01-01", "9910000009", "BLUE", "21-03")],
            Shop = [Page(B, "Brush"), Page(D, "Stray"), Page(null, "Lost")],
        };
        Assert.Equal("gw:62-01", Assert.Single(small.Releases).Lineage);
        Assert.Equal(
        [
            $"{B} Brush is in the shop, and no trade file gives it the short code of a paint", $"{C} has two short codes: 21-01, 21-02",
            $"{D} Stray is in the shop, and no trade file gives it the short code of a paint",
            "mfr-gw-webstore-paints:Lost Lost is in the shop without a code",
        ], small.Refused);
    }

    [Fact]
    public void A_page_sells_the_codes_in_its_picture_when_the_files_lead_there()
    {
        var small = new SmallRoster
        {
            Trade = [Row(A, "BASE: RED (12ML)"), Row(C, "B: RED 12ML ROW X6"), Row(Japan, "B: RED 12ML JUC X6"), Row(D, "BLUE", "21-02")],
            Register = [Recoded("2022-01-01", A, "99100000009", shortCode: "99-99"), Recoded("2026-03-09", "99100000009", C, "B: RED 12ML ROW X6", "21-01")],
            Shop = [Page(A, "Red", shown: [C, Japan]), Page(D, "Blue", shown: [C, Japan])],
        };
        Assert.Equal([Japan, C, D], small.Releases.SelectMany(release => release.Skus).Where(sku => sku.Listed == true).Select(sku => sku.Code).Order(StringComparer.Ordinal).ToList());
        Assert.Contains($"{D} Blue: its picture shows {C}, and no trade file links the two codes", small.Refused, StringComparer.Ordinal);
        // A picture with the page's own code says nothing new.
        var own = new SmallRoster { Trade = [Row(C, "B: RED 12ML ROW X6"), Row(Japan, "B: RED 12ML JUC X6")], Shop = [Page(C, "Red", shown: [C, Japan])] };
        Assert.Equal(C, Assert.Single(own.Releases[0].Skus, sku => sku.Listed == true).Code);
    }

    [Fact]
    public void A_paint_that_ended_before_it_began_is_older_than_the_register()
    {
        var small = new SmallRoster { Register = [Deleted("2021-01-01", A), Inserted("2021-01-01", A), Inserted("2022-01-01", B)] };
        var release = Assert.Single(small.Releases);
        Assert.Equal([null, Day("2022-01-01")], release.Skus.Select(sku => sku.Introduced));
        Assert.Null(release.Introduced);
        // It came back on the day it went, so it is on sale.
        Assert.All(release.Skus, sku => Assert.Null(sku.Withdrawn));
        Assert.Equal(StatusBasis.GwTrade, release.StatusBasis);
    }

    [Theory]
    [InlineData("+2020 -2021", "2021-01-01")]
    [InlineData("+2020 -2021 +2022", null)]
    [InlineData("+2020 -2021 +2022 -2023", "2023-01-01")]
    [InlineData("+2020 <2021", "2021-01-01")] // another code took its place, and the line does not say which
    [InlineData("-2021 =2022", null)] // a price list has it later
    public void A_code_is_withdrawn_when_the_last_word_of_it_is_that(string history, string? withdrawn)
    {
        RegisterEvent[] register = [.. history.Split(' ').Where(word => word[0] != '=').Select(word => word[0] switch
        {
            '+' => Inserted($"{word[1..]}-01-01", A),
            '-' => Deleted($"{word[1..]}-01-01", A),
            _ => Deleted($"{word[1..]}-01-01", A) with { Event = RegisterEventKind.RecodeFrom },
        })];
        Observation[] trade = history.Split('=') is [_, var year] ? [Row(A, "RED (12ML)", releaseDate: $"{year}-01-01")] : [];
        var sku = Assert.Single(Assert.Single(new SmallRoster { Register = register, Trade = trade }.Releases).Skus);
        Assert.Equal(withdrawn is null ? null : Day(withdrawn), sku.Withdrawn);
    }

    [Fact]
    public void A_price_list_says_when_a_code_began_as_long_as_the_register_does_not()
    {
        var small = new SmallRoster { Trade = [Row(A, "RED", releaseDate: "2023-01-01"), Row(B, "BLUE", "21-02", releaseDate: "2023-01-01")], Register = [Inserted("2024-01-01", B, "BLUE", "21-02")] };
        Assert.Equal([Day("2023-01-01"), Day("2024-01-01")], small.Releases.Select(release => release.Introduced));
    }

    [Fact]
    public void A_release_is_withdrawn_when_all_its_codes_are_or_when_that_was_the_last_word()
    {
        var register = new[] { Inserted("2020-01-01", A), Deleted("2022-01-01", B) };
        Assert.Equal((StatusBasis.GwRegister, Day("2022-01-01")), Of(new() { Register = register }));
        Assert.Null(new SmallRoster { Register = register }.Releases[0].Introduced); // nobody says when the second began
        // The files still have one of them, so the register has not said all.
        Assert.Equal((StatusBasis.GwTrade, null), Of(new() { Register = register, Trade = [Row(A, "RED (12ML)")] }));
        Assert.Equal((StatusBasis.GwTrade, null), Of(new() { Register = [.. register, Inserted("2022-01-01", C)] }));
        var archived = new SmallRoster { Trade = [Row(A, "RED", archived: true), Row(B, "RED", archived: true)] };
        Assert.Equal((Status.Discontinued, StatusBasis.GwTrade), (archived.Releases[0].Status, archived.Releases[0].StatusBasis));
        Assert.Equal(Status.Current, new SmallRoster { Trade = [Row(A, "RED", archived: true), Row(B, "RED")] }.Releases[0].Status);

        static (StatusBasis, DateOnly?) Of(SmallRoster small) => (Assert.Single(small.Releases).StatusBasis, small.Releases[0].StatusDate);
    }

    [Theory]
    [InlineData(0, true, Status.Current, StatusBasis.GwStorefront, null)]
    [InlineData(1, true, Status.Discontinued, StatusBasis.GwRegister, "2026-12-01")]
    [InlineData(2, false, Status.Current, StatusBasis.GwStorefront, null)]
    [InlineData(3, false, Status.SuspectedDiscontinued, StatusBasis.AbsentFromGwStorefront, "2026-12-21")]
    [InlineData(null, false, Status.SuspectedDiscontinued, StatusBasis.AbsentFromGwStorefront, "2026-12-20")]
    public void The_shop_of_today_says_the_status_then_the_files_then_the_shop_of_the_last_days(int? missed, bool isWithdrawn, Status status, StatusBasis basis, string? day)
    {
        var small = new SmallRoster
        {
            Trade = [Row(A, "RED (12ML)"), Row(B, "BLUE", "21-02")],
            Register = isWithdrawn ? [Deleted("2026-12-01", A)] : [],
            Shop = missed is { } count ? [Page(A, "Red", missed: count), Page(B, "Blue")] : [Page(B, "Blue")],
        };
        var release = small.Citadel("gw:21-01/base/12ml");
        Assert.Equal((status, basis, day is null ? null : Day(day)), (release.Status, release.StatusBasis, release.StatusDate));
        Assert.Equal(missed == 0 ? true : null, release.Skus[0].Listed);
    }

    [Fact]
    public void A_code_that_was_only_given_out_is_a_paint_to_come()
    {
        Assert.Equal((Status.Upcoming, StatusBasis.GwCodeMap), Of(["Paint"]));
        Assert.Equal((Status.Current, StatusBasis.GwTrade), Of(["Paint", "14.12.2026"]));
        Assert.Equal((Status.SuspectedDiscontinued, StatusBasis.AbsentFromGwStorefront), Of(["Paint"], Page(A, "Red", missed: 3)));
        var begun = new SmallRoster { Trade = [Row(A, "B: RED 12ML ROW X6", sheets: ["Paint"], type: "ROW")], Register = [Inserted("2026-03-09", A)] };
        Assert.Equal(StatusBasis.GwTrade, begun.Releases[0].StatusBasis);

        static (Status, StatusBasis) Of(string[] sheets, params Observation[] shop)
        {
            var release = Assert.Single(new SmallRoster { Trade = [Row(A, "B: RED 12ML ROW X6", sheets: sheets, type: "ROW")], Shop = shop }.Releases);
            return (release.Status, release.StatusBasis);
        }
    }

    [Fact]
    public void A_paint_is_gone_when_the_order_forms_have_its_whole_set_without_it()
    {
        Observation red = Row(A, "RED", sheets: ["14.12.2026"]), blue = Row(B, "BLUE", "21-02"), lime = Row(C, "LIME", "21-03");
        Assert.Equal((Status.Discontinued, StatusBasis.GwTrade), Blue(new() { Trade = [red, blue], Shop = [Page(A, "Red")] }));
        // What a form leaves out of another set or of the other brand says nothing of this one.
        Assert.Equal(Status.Discontinued, Blue(new() { Trade = [red, blue, Row(C, "LIME", "22-03")], Shop = [Page(A, "Red"), Page(C, "Lime", "Layer")] }).Item1);
        Assert.Equal(Status.Discontinued, Blue(new() { Trade = [red, blue, Row(C, "B: LIME 12ML ROW X6", "21-03")], Shop = [Page(A, "Red"), Page(C, "Lime")] }).Item1);
        // The shop sells lime, or lime has a new code, so the form leaves out what is sold.
        Assert.Equal(Status.SuspectedDiscontinued, Blue(new() { Trade = [red, blue, lime], Shop = [Page(A, "Red"), Page(C, "Lime")] }).Item1);
        var newLime = Row(D, "B: LIME 12ML ROW X6", "21-03", replaces: [C]);
        Assert.Equal(Status.SuspectedDiscontinued, Blue(new() { Trade = [red, blue, lime, newLime], Shop = [Page(A, "Red")] }).Item1);
        Assert.Equal(Status.Discontinued, Blue(new() { Trade = [red, blue, lime, newLime], Shop = [Page(A, "Red")], Register = [Deleted("2026-01-01", C, "LIME", "21-03")] }).Item1);
        // Nothing of the set is known to sell, and a code that was only given out is not sold yet.
        Assert.Equal(Status.SuspectedDiscontinued, Blue(new() { Trade = [blue], Shop = [Page(A, "Red")] }).Item1);
        Observation newRed = Row(A, "RED", sheets: ["Paint", "14.12.2026"], type: "ROW"), newBlue = Row(B, "BLUE", "21-02", sheets: ["Paint"], type: "ROW");
        Assert.Equal((Status.Upcoming, StatusBasis.GwCodeMap), Blue(new() { Trade = [newRed, newBlue], Shop = [Page(A, "Red")] }));

        static (Status, StatusBasis) Blue(SmallRoster small) =>
            small.Releases.Single(release => release.Lineage == "gw:21-02") is var release ? (release.Status, release.StatusBasis) : default;
    }

    [Fact]
    public void The_main_code_is_the_one_the_shop_sells_outside_japan_else_the_latest()
    {
        Observation[] trade = [Row(Japan, "B: RED 12ML JUC X6", ean: Ean(1)), Row(A, "B: RED 12ML ROW X6", ean: Ean(2)), Row(B, "B: RED 12ML ROW X6", ean: Ean(3))];
        Assert.Equal(A, new SmallRoster { Trade = trade, Shop = [Page(A, "Red", shown: [A, Japan])] }.Releases[0].ProductCode);
        Assert.Equal(B, new SmallRoster { Trade = trade }.Releases[0].ProductCode);
        Assert.Equal(A, new SmallRoster { Trade = trade, Register = [Inserted("2022-01-01", A), Inserted("2023-01-01", Japan)] }.Releases[0].ProductCode);
        Assert.Equal(Japan, new SmallRoster { Trade = trade[..1] }.Releases[0].ProductCode);
        Assert.Equal(C, new SmallRoster { Trade = [trade[0], Row(C, "B: RED 12ML ROW X6", replaces: [D])], Shop = [Page(D, "Red", shown: [C, Japan])] }.Releases[0].ProductCode);
        // The day of a price list counts, and so does that of a withdrawal.
        Assert.Equal(A, new SmallRoster { Trade = [Row(A, "RED", releaseDate: "2021-01-01"), Row(B, "RED")] }.Releases[0].ProductCode);
        Assert.Equal(A, new SmallRoster { Register = [Deleted("2023-01-01", A), Inserted("2022-01-01", B)] }.Releases[0].ProductCode);
    }

    [Fact]
    public void A_code_has_the_barcode_of_its_row_else_the_lowest_that_a_line_states()
    {
        RegisterEvent[] register = [Inserted("2021-01-01", A) with { Ean = Ean(2) }, Inserted("2022-01-01", A) with { Ean = Ean(1) }];
        Assert.Equal(Ean(1), new SmallRoster { Register = register }.Releases[0].Ean);
        Assert.Equal(Ean(3), new SmallRoster { Register = register, Trade = [Row(A, "RED (12ML)", ean: Ean(3))] }.Releases[0].Ean);
        // Two codes of one pot can share theirs.
        Assert.Equal([Ean(1)], new SmallRoster { Trade = [Row(A, "RED", ean: Ean(1)), Row(B, "RED", ean: Ean(1)), Row(C, "RED", ean: Ean(2))] }.Releases[0].AdditionalEans);
    }

    [Fact]
    public void A_barcode_of_two_releases_is_of_neither()
    {
        var small = new SmallRoster { Trade = [Row(A, "RED", ean: Ean(1)), Row(B, "BLUE", "21-02", ean: Ean(1))] };
        Assert.All(small.Releases, release => Assert.Null(release.Ean));
        Assert.Equal([$"{Ean(1)} is the barcode of citadel-colour gw:21-01/base and citadel-colour gw:21-02/base, so it is of neither"], small.Refused);
    }

    [Fact]
    public void Without_a_trade_file_there_is_no_roster() =>
        Assert.Throws<DataException>(() => GwRoster.Run(new() { Evidence = new Dictionary<string, IReadOnlyList<Observation>>(StringComparer.Ordinal), Register = [], RejectEans = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal), Makers = new Dictionary<string, PaintMaker>(StringComparer.Ordinal) }));
}
