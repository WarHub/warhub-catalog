using System.Collections.ObjectModel;

namespace WarHub.Catalog.Core.Tests;

public class BarcodeGuardTests
{
    private const string A = "4006381333931", B = "0036000291452", C = "96385074";

    private static readonly WithdrawnEans None = new() { Withdrawn = ReadOnlyDictionary<string, IReadOnlyList<string>>.Empty };

    private static Product Confirmed(string id, string? ean, params string[] more) => Some.Product(id) with { Ean = ean, EanConfidence = ean is null ? null : EanConfidence.Confirmed, AdditionalEans = more };

    private static string Fates(GuardReport report) => string.Join('\n', report.Findings.Select(finding => $"{finding.Fate} {finding}"));

    private static GuardReport Products(Product before, params Product[] after) => BarcodeGuard.Compare(new([before], []), new(after, []), None);

    [Fact]
    public void A_barcode_may_move_but_not_go()
    {
        var before = Confirmed("m/1", A, B);
        Assert.Equal("", Fates(Products(before, before)));
        Assert.Equal($"Repackaged m/1 had {A} and has none now; {A} is with m/2\nRepackaged m/1 had {B} and has none now; {B} is with m/2", Fates(Products(before, Confirmed("m/2", B, A))));

        var lost = Products(before, Confirmed("m/1", C, B));
        Assert.Equal($"Lost m/1 had {A} and has {C} now", Fates(lost));
        Assert.True(lost.IsLoss);
        Assert.Equal($"Lost m/1 had {B} and has {A} now", Fates(Products(before, Confirmed("m/1", A))));
        // An additional one that became the primary is a change to look at.
        Assert.Equal($"Repackaged m/1 had {A} and has it as an additional barcode now\nRepackaged m/1 had {B} and has it as its first barcode now", Fates(Products(before, Confirmed("m/1", B, A))));
    }

    [Fact]
    public void A_guess_may_go_and_so_may_what_we_took_back()
    {
        foreach (var confidence in (EanConfidence[])[EanConfidence.Provisional, EanConfidence.Conflicted])
        {
            var before = Confirmed("m/1", A) with { EanConfidence = confidence };
            var guess = Products(before, Confirmed("m/1", C));
            Assert.Equal($"ProvisionalDropped m/1 had {A} and has {C} now", Fates(guess));
            Assert.False(guess.IsLoss);
            Assert.Equal("", Fates(Products(before, Confirmed("m/2", A))));
        }

        var declared = new WithdrawnEans { Withdrawn = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["m/1"] = [A] } };
        GuardReport After(Product before, params Product[] after) => BarcodeGuard.Compare(new([before], []), new(after, []), declared);
        var withdrawn = After(Confirmed("m/1", A));
        Assert.Equal($"Withdrawn m/1 had {A} and has none now", Fates(withdrawn));
        Assert.False(withdrawn.IsLoss);
        Assert.Equal($"Lost m/1 had {B} and has none now", Fates(After(Confirmed("m/1", B)))); // only this barcode of this product
        Assert.Equal($"Lost m/2 had {A} and has none now", Fates(After(Confirmed("m/2", A))));
        Assert.Equal($"Repackaged m/1 had {A} and has none now; {A} is with m/2", Fates(After(Confirmed("m/1", A), Confirmed("m/2", A))));

        var code = Products(Some.Product("m/1") with { ProductCode = "7" });
        Assert.Equal("CodeDropped m/1 had the code 7, and no product has it now", Fates(code));
        Assert.False(code.IsLoss);
        Assert.Equal("", Fates(Products(Some.Product("m/1") with { ProductCode = "7" }, Some.Product("m/2") with { ProductCode = "7" })));
        Assert.Equal("", Fates(Products(Some.Product("m/1") with { ProductCode = "7" }, Some.Product("m/2") with { AdditionalCodes = ["7"] })));
    }

    [Fact]
    public void A_barcode_of_a_paint_is_safe_with_another_paint_or_a_product()
    {
        var before = new Holdings([], [Some.Brand("b", Some.Paint("Red") with { Ean = A, AdditionalEans = [B] })]);
        GuardReport After(IReadOnlyList<Product> products, params Paint[] paints) => BarcodeGuard.Compare(before, new(products, [Some.Brand("b", paints)]), None);

        Assert.Equal("", Fates(After([], Some.Paint("New name") with { Ean = A[..], AdditionalEans = [B[1..]] })));
        Assert.Equal($"PaintMoved b/Red|Base had {A} (primary), which is with b (additional) now\nPaintMoved b/Red|Base had {B} (additional), which is with b (primary) now",
            Fates(After([], Some.Paint("Red") with { Ean = B, AdditionalEans = [A] })));
        Assert.Equal($"PaintMoved b/Red|Base had {A} (primary), which is with products/m (product) now\nPaintMoved b/Red|Base had {B} (additional), which is with products/m (product) now", Fates(After([Confirmed("m/1", A, B)])));

        Assert.Equal($"PaintMoved b/Red|Base had {A} (primary), which is with c (primary) now\nPaintMoved b/Red|Base had {B} (additional), which is with c (additional) now",
            Fates(BarcodeGuard.Compare(before, new([], [Some.Brand("c", Some.Paint("Red") with { Ean = A, AdditionalEans = [B] })]), None)));

        var lost = After([], Some.Paint("Red") with { Ean = A });
        Assert.Equal($"PaintLost b/Red|Base had {B} (additional), and nothing has it now", Fates(lost));
        Assert.True(lost.IsLoss);
    }

    [Fact]
    public void The_report_has_a_section_for_each_fate()
    {
        var report = BarcodeGuard.Compare(new([Confirmed("m/2", B), Confirmed("m/1", A, B), Confirmed("m/3", C)], []), new([Confirmed("m/4", C)], []), None);
        Assert.Equal($"""

            ## Lost barcodes of products

            - m/1 had {B} and has none now
            - m/1 had {A} and has none now
            - m/2 had {B} and has none now

            ## Barcodes of products that moved (no loss)

            - m/3 had {C} and has none now; {C} is with m/4

            """.ReplaceLineEndings("\n"), report.ToMarkdown());
        Assert.Equal("", new GuardReport([]).ToMarkdown());
        var fates = Enum.GetValues<GuardFate>();
        Assert.Equal(fates.Length, fates.Select(fate => new GuardReport([new(fate, "m/1", A, HeldBy: [])]).ToMarkdown().Split('\n')[1]).Distinct(StringComparer.Ordinal).Count());
    }
}
