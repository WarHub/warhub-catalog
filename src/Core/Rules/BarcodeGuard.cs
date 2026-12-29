namespace WarHub.Catalog.Core;

/// <summary>
/// Finds the barcodes that were published and that nothing holds any more. People scan old boxes, so a barcode may move but
/// never go.
/// </summary>
public static class BarcodeGuard
{
    private const string Primary = "primary", Additional = "additional";

    /// <summary>
    /// <paramref name="before"/> may hold only the files that changed. A product counts as a holder of a paint's barcode; a
    /// build that must keep every paint barcode itself passes paints alone.
    /// </summary>
    public static GuardReport Compare(Holdings before, Holdings after, WithdrawnEans withdrawn) =>
        new([.. Products(before.Products, after.Products, withdrawn), .. Paints(before.Brands, after)]);

    private static IEnumerable<GuardFinding> Products(IReadOnlyList<Product> before, IReadOnlyList<Product> after, WithdrawnEans withdrawn)
    {
        var byId = after.ToDictionary(product => product.Id, StringComparer.Ordinal);
        var holders = after.SelectMany(product => product.Barcodes.Select(barcode => (barcode, product.Id))).ToLookup(pair => pair.barcode, pair => pair.Id, StringComparer.Ordinal);
        var codes = after.SelectMany(product => product.AdditionalCodes.Append(product.ProductCode)).ToHashSet(StringComparer.Ordinal);
        foreach (var old in before)
        {
            var now = byId.GetValueOrDefault(old.Id);
            GuardFinding Finding(GuardFate fate, string barcode) =>
                new(fate, old.Id, barcode, Now: now?.Ean, HeldBy: [.. holders[barcode].Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]);
            GuardFinding Gone(string barcode) => Finding(
                holders.Contains(barcode) ? GuardFate.Repackaged
                : withdrawn.Withdrawn.TryGetValue(old.Id, out var declared) && declared.Contains(barcode, StringComparer.Ordinal) ? GuardFate.Withdrawn
                : GuardFate.Lost, barcode);

            // A primary barcode that was not confirmed was a guess, which better evidence may correct.
            if (old.Ean is { } ean && old.EanConfidence != EanConfidence.Confirmed)
            {
                if (!holders.Contains(ean)) yield return Finding(GuardFate.ProvisionalDropped, ean);
            }
            else if (old.Ean is { } confirmed && now?.Ean != confirmed) yield return Gone(confirmed);
            foreach (var barcode in old.AdditionalEans.Where(barcode => now?.AdditionalEans.Contains(barcode, StringComparer.Ordinal) != true)) yield return Gone(barcode);
            if (!string.IsNullOrEmpty(old.ProductCode) && !codes.Contains(old.ProductCode)) yield return Finding(GuardFate.CodeDropped, old.ProductCode);
        }
    }

    private static IEnumerable<GuardFinding> Paints(IReadOnlyList<BrandFile> before, Holdings after)
    {
        var holders = after.Brands.SelectMany(Held).Select(held => (held.Barcode, Holder: (Name: held.Brand, held.Role)))
            .Concat(after.Products.SelectMany(product => product.Barcodes.Select(barcode => (Barcode: barcode, Holder: (Name: $"products/{product.Manufacturer}", Role: "product")))))
            .ToLookup(held => held.Barcode, held => held.Holder, StringComparer.Ordinal);
        foreach (var held in before.SelectMany(Held).Where(held => !holders[held.Barcode].Contains((held.Brand, held.Role))))
        {
            var now = holders[held.Barcode].Distinct().OrderBy(holder => holder.Name, StringComparer.Ordinal).ThenBy(holder => holder.Role, StringComparer.Ordinal);
            yield return new(holders.Contains(held.Barcode) ? GuardFate.PaintMoved : GuardFate.PaintLost, held.Paint, held.Barcode, held.Role, HeldBy: [.. now.Select(holder => $"{holder.Name} ({holder.Role})")]);
        }
    }

    private static IEnumerable<(string Brand, string Paint, string Barcode, string Role)> Held(BrandFile brand) =>
        from paint in brand.Paints
        from held in paint.AdditionalEans.Select(barcode => (Code: barcode, Role: Additional)).Prepend((Code: paint.Ean ?? "", Role: Primary))
        where held.Code.Length > 0
        select (brand.BrandSlug, $"{brand.BrandSlug}/{PaintIndex.KeyOf(paint)}", Barcode.Normalize(held.Code) ?? held.Code, held.Role);
}

/// <summary>What the catalog holds, or held.</summary>
public sealed record Holdings(IReadOnlyList<Product> Products, IReadOnlyList<BrandFile> Brands);

/// <summary>What became of a barcode or code. The order is that of the report.</summary>
public enum GuardFate { Lost, Withdrawn, Repackaged, ProvisionalDropped, CodeDropped, PaintLost, PaintMoved }

/// <param name="Was">The barcode, or for <see cref="GuardFate.CodeDropped"/> the code.</param>
/// <param name="Role">For a paint: whether it was the primary barcode or an additional one.</param>
/// <param name="Now">For a product: its primary barcode today.</param>
public sealed record GuardFinding(GuardFate Fate, string Entity, string Was, string? Role = null, string? Now = null, IReadOnlyList<string>? HeldBy = null)
{
    public override string ToString() => Fate switch
    {
        GuardFate.Repackaged when HeldBy!.Contains(Entity, StringComparer.Ordinal) => $"{Entity} had {Was} and has it as {(Now == Was ? "its first" : "an additional")} barcode now",
        GuardFate.Repackaged => $"{Entity} had {Was} and has {Now ?? "none"} now; {Was} is with {string.Join(", ", HeldBy!)}",
        GuardFate.CodeDropped => $"{Entity} had the code {Was}, and no product has it now",
        GuardFate.PaintLost => $"{Entity} had {Was} ({Role}), and nothing has it now",
        GuardFate.PaintMoved => $"{Entity} had {Was} ({Role}), which is with {string.Join(", ", HeldBy!)} now",
        _ => $"{Entity} had {Was} and has {Now ?? "none"} now",
    };
}

public sealed record GuardReport(IReadOnlyList<GuardFinding> Findings)
{
    /// <summary>A published barcode is gone. Nothing else in the report is a reason to stop.</summary>
    public bool IsLoss => Findings.Any(finding => finding.Fate is GuardFate.Lost or GuardFate.PaintLost);

    /// <summary>One for each fate that there is, with a line for each barcode.</summary>
    public IEnumerable<(string Heading, IReadOnlyList<string> Lines)> Sections =>
        from section in Findings.GroupBy(finding => finding.Fate).OrderBy(section => section.Key)
        select (Heading(section.Key), (IReadOnlyList<string>)[.. section.OrderBy(finding => finding.Entity, StringComparer.Ordinal).ThenBy(finding => finding.Was, StringComparer.Ordinal).Select(finding => $"- {finding}")]);

    /// <summary>Empty when there is nothing to say.</summary>
    public string ToMarkdown() => string.Concat(Sections.Select(section => $"\n## {section.Heading}\n\n{string.Join('\n', section.Lines)}\n"));

    private static string Heading(GuardFate fate) => fate switch
    {
        GuardFate.Lost => "Lost barcodes of products",
        GuardFate.Withdrawn => "Barcodes that went as withdrawn-eans.yaml says (no loss)",
        GuardFate.Repackaged => "Barcodes of products that moved (no loss)",
        GuardFate.ProvisionalDropped => "Unconfirmed barcodes that are gone (no loss)",
        GuardFate.CodeDropped => "Product codes that are gone (no loss)",
        GuardFate.PaintLost => "Lost barcodes of paints",
        _ => "Barcodes of paints that moved (no loss)",
    };
}
