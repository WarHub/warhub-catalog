namespace WarHub.Catalog.Core;

/// <summary>A number printed in a shop, as the maker writes it. Null: it is none of the maker's codes.</summary>
public sealed class MakerCodes(IReadOnlyDictionary<string, Maker> makers)
{
    /// <summary>The code of one product.</summary>
    public string? Normalize(string maker, string? printed)
    {
        if (!makers.TryGetValue(maker, out var rules) || rules.CodePattern is null || string.IsNullOrEmpty(printed)) return null;
        var code = Bare(rules, printed);
        // Shops mark the English edition and the dented copy at the end.
        foreach (var ending in (string[])["-EN", "-DING"])
            if (code.EndsWith(ending, StringComparison.Ordinal)) code = code[..^ending.Length];
        foreach (var rewrite in rules.CodeRewrite)
            code = DataPattern.Whole(rewrite.Match).Replace(code, DataPattern.Replacement(rewrite.Replace), 1);
        var match = DataPattern.Whole(rules.CodePattern, ignoreCase: true).Match(code);
        if (!match.Success) return null;
        var named = match.Groups.Values.FirstOrDefault(group => !char.IsAsciiDigit(group.Name[0]) && group.Length > 0);
        return named?.Value ?? code;
    }

    /// <summary>The code of one, when the number is that of a pack of several.</summary>
    public string? PackCode(string maker, string? printed)
    {
        if (!makers.TryGetValue(maker, out var rules) || rules.PackCode is null || string.IsNullOrEmpty(printed)) return null;
        var pack = DataPattern.Whole(rules.PackCode, ignoreCase: true).Match(printed.Replace(" ", "", StringComparison.Ordinal));
        return pack.Success ? Normalize(maker, pack.Groups[1].Value) : null;
    }

    /// <summary>The maker's second, shorter number: the printed one, or else the only one in the title.</summary>
    public string? ShortCode(string maker, string? printed, string title)
    {
        if (!makers.TryGetValue(maker, out var rules) || rules.ShortCode is null) return null;
        var number = Bare(rules, printed ?? "");
        if (DataPattern.Whole(rules.ShortCode).IsMatch(number)) return number;
        var found = DataPattern.Find($@"(?<![\p{{L}}\p{{N}}_-])(?:{rules.ShortCode})(?![\p{{L}}\p{{N}}_-])").Matches(title)
            .Select(match => match.Value).Distinct(StringComparer.Ordinal).ToList();
        return found is [var only] ? only : null;
    }

    private static string Bare(Maker rules, string printed)
    {
        var code = printed.ToUpperInvariant().Replace(" ", "", StringComparison.Ordinal);
        foreach (var prefix in rules.CodeStrip.Select(prefix => prefix.ToUpperInvariant()))
            if (code.StartsWith(prefix, StringComparison.Ordinal)) code = code[prefix.Length..];
        return code;
    }
}
