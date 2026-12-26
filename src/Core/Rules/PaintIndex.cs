namespace WarHub.Catalog.Core;

/// <summary>Paints, found by what a shop, a box or a list says of them. Every list is in the order of the files.</summary>
public sealed class PaintIndex(IReadOnlyList<Paint> paints)
{
    // Each is made when it is first asked for: most users ask one question.
    private ILookup<string, Paint> ByCode => field ??= Paints.Where(paint => !string.IsNullOrEmpty(paint.ProductCode)).ToLookup(paint => paint.ProductCode!, StringComparer.Ordinal);
    private ILookup<string, Paint> BySku => field ??= Expand(paint => paint.Skus.Select(sku => sku.Code));
    private ILookup<string, Paint> ByBarcode => field ??= Expand(paint => paint.Barcodes);
    private ILookup<PaintKey, Paint> ByNameAndSet => field ??= Paints.ToLookup(PaintKey.NameAndSetOf);
    private ILookup<string, Paint> ByName => field ??= Paints.ToLookup(paint => NameKey.Letters(paint.Name), StringComparer.Ordinal);

    public IReadOnlyList<Paint> Paints { get; } = paints;

    /// <summary><c>Name|Set</c>, as the harvest and the set contents name a paint. Several paints may share it.</summary>
    public static string KeyOf(Paint paint) => $"{paint.Name}|{paint.Details.Set}";

    public IEnumerable<Paint> WithCode(string? code) => ByCode[code ?? ""];

    /// <summary>The paint of this code. Several have it when one was renamed and kept its number, and then the name decides.</summary>
    public Paint? Numbered(string? code, string name) =>
        WithCode(code).FirstOrDefault(paint => NameKey.Identity(paint.Name) == NameKey.Identity(name)) ?? WithCode(code).FirstOrDefault();

    /// <summary>Those that are or were sold under this article number.</summary>
    public IEnumerable<Paint> WithSku(string code) => BySku[code];

    public IEnumerable<Paint> WithBarcode(string barcode) => ByBarcode[barcode];

    /// <summary>Those that have the name and the set of this key.</summary>
    public IEnumerable<Paint> WithNameAndSet(PaintKey key) => ByNameAndSet[key.WithoutCode];

    /// <summary>Those with this name in any spelling. A name without a letter or digit names none.</summary>
    public IEnumerable<Paint> WithName(string? name) => NameKey.Letters(name ?? "") is { Length: > 0 } letters ? ByName[letters] : [];

    /// <summary>The only paint of this name, in the given set if there is one. Never one of another set.</summary>
    public Paint? Named(string? name, string? set = null) =>
        WithName(name).Where(paint => set is null || paint.Details.Set == set).Take(2).ToList() is [var only] ? only : null;

    /// <summary>The paint a key means. Only of several that share name and set the code counts, and it has to tell them apart.</summary>
    public Paint? Meant(PaintKey key) => WithNameAndSet(key).ToList() switch
    {
        [var only] => only,
        var several => several.Where(paint => key.Code is not null && PaintKey.Of(paint) == key).ToList() is [var one] ? one : null,
    };

    private ILookup<string, Paint> Expand(Func<Paint, IEnumerable<string>> values) =>
        Paints.SelectMany(paint => values(paint).Distinct(StringComparer.Ordinal).Select(value => (value, paint)))
            .ToLookup(pair => pair.value, pair => pair.paint, StringComparer.Ordinal);
}
