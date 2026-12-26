using System.Globalization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Paints;

internal readonly record struct PotStatus(Status Status, StatusBasis Basis, DateOnly? Date = null);

/// <summary>From the codes of paints to releases, their dates and their status.</summary>
internal static class Releases
{
    /// <summary>A pot that two readings of the shop in a row did not find is still on sale.</summary>
    private const int Grace = 2;

    /// <summary>In the order of brand, short code, set and size.</summary>
    public static List<Pot> Of(IReadOnlyList<PaintCode> codes, ISet<string> refused)
    {
        var pots = codes.GroupBy(code => (code.Brand, code.ShortCode, code.Set)).SelectMany(paint => BySize(paint, refused))
            .OrderBy(pot => pot.Brand, StringComparer.Ordinal).ThenBy(pot => pot.ShortCode, StringComparer.Ordinal)
            .ThenBy(pot => pot.Set, StringComparer.Ordinal).ThenBy(pot => pot.SizeMl).ToList();
        TakeSharedBarcodes(pots, refused);
        foreach (var pot in pots)
        {
            // Nearly every paint got a new code in 2022: the first day in the register is not that of an older paint.
            pot.Introduced = pot.Codes.Any(code => code.IsOlderThanRegister) ? null : pot.Codes.Min(code => code.Introduced);
            pot.Withdrawal = WithdrawalOf(pot);
        }
        return pots;
    }

    /// <summary>A code without a size is one of the only size there is.</summary>
    private static IEnumerable<Pot> BySize(IGrouping<(string Brand, string ShortCode, string Set), PaintCode> paint, ISet<string> refused)
    {
        var sizes = paint.Select(code => code.SizeMl).OfType<int>().Distinct().ToList();
        if (sizes.Count > 1)
            foreach (var code in paint.Where(code => code.SizeMl is null))
                refused.Add($"{code.Number} has no size, and {paint.Key.ShortCode} {paint.Key.Set} has {string.Join(" and ", sizes.Order())} ml");
        return sizes.Count < 2
            ? [new(paint.Key.Brand, paint.Key.ShortCode, paint.Key.Set, sizes is [var only] ? only : null, [.. paint])]
            : sizes.Select(size => new Pot(paint.Key.Brand, paint.Key.ShortCode, paint.Key.Set, size, [.. paint.Where(code => code.SizeMl == size)]));
    }

    private static void TakeSharedBarcodes(IEnumerable<Pot> pots, ISet<string> refused)
    {
        var held = pots.SelectMany(pot => pot.Codes, (pot, code) => (Pot: pot, Code: code)).Where(one => one.Code.Ean is not null);
        foreach (var barcode in held.GroupBy(one => one.Code.Ean!, StringComparer.Ordinal).ToList())
        {
            var claimants = barcode.Select(one => one.Pot).Distinct().ToList();
            if (claimants.Count == 1) continue;
            refused.Add($"{barcode.Key} is the barcode of {string.Join(" and ", claimants)}, so it is of neither");
            foreach (var (_, code) in barcode) code.Ean = null;
        }
    }

    /// <summary>
    /// The register withdrew every code; or, when the trade files have none of them any more, the last thing it did was to withdraw
    /// one, because it does not list every withdrawal. Without a register, the trade files' own word counts.
    /// </summary>
    private static Withdrawal? WithdrawalOf(Pot pot)
    {
        var last = pot.Codes.Max(code => code.Withdrawn);
        var isInFiles = pot.Codes.Any(code => code.Row is not null);
        bool HasEnded(PaintCode code) => code.Withdrawn is not null || !isInFiles && !(code.LastStart >= last);
        if (last is not null && pot.Codes.All(HasEnded)) return new(StatusBasis.GwRegister, last);
        return pot.Codes.All(code => code.Row is { Archived: true }) ? new(StatusBasis.GwTrade, null) : null;
    }

    /// <summary>
    /// The shop's launch day is that of the paint, so it dates the release that followed no other, unless the files date it or know
    /// it longer. When several followed none, it is the one that the files know longest.
    /// </summary>
    public static void DateByLaunch(IReadOnlyList<Pot> pots)
    {
        var successors = pots.Select(pot => pot.Successor).ToHashSet();
        foreach (var paint in pots.GroupBy(pot => pot.ShortCode, StringComparer.Ordinal))
        {
            var launch = paint.SelectMany(pot => pot.Offers).Select(offer => offer.Row.Hints["launchDate"].Text).Min(StringComparer.Ordinal);
            if (launch is null) continue;
            var firsts = paint.Where(pot => !successors.Contains(pot)).OrderBy(pot => pot.FirstEvent).ToList();
            if (firsts.Count > 1 && (firsts[0].FirstEvent is null || firsts[0].FirstEvent == firsts[1].FirstEvent)) continue;
            var day = DateOnly.ParseExact(launch, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (firsts is [{ Introduced: null } first, ..] && !(first.FirstEvent < day)) first.Introduced = day;
        }
    }

    /// <summary>
    /// The weekly order forms list a set as a whole or not at all. When they have every pot of a set that is known to sell, one that
    /// they leave out is no longer sold.
    /// </summary>
    public static void WithdrawWhatFormsLeaveOut(IReadOnlyList<Pot> pots)
    {
        foreach (var set in pots.Where(pot => pot.Withdrawal is null).GroupBy(pot => (pot.Brand, pot.Set)))
        {
            var selling = set.Where(pot => pot.Offers.Count > 0 || pot.Successor is not null).ToList();
            if (selling.Count == 0 || !selling.All(IsOnForm)) continue;
            foreach (var pot in set.Where(pot => !IsOnForm(pot) && !pot.Codes.Any(code => code.IsOnCodeMap)))
                pot.Withdrawal = new(StatusBasis.GwTrade, null);
        }

        static bool IsOnForm(Pot pot) => pot.Codes.Any(code => code.IsOnOrderForm);
    }

    /// <param name="firstReading">The first day on which the shop was read; null when it never was.</param>
    public static PotStatus StatusOf(Pot pot, DateOnly? firstReading)
    {
        var missed = pot.Offers.FirstOrDefault()?.Missed;
        if (missed == 0) return new(Status.Current, StatusBasis.GwStorefront);
        if (pot.Withdrawal is { } withdrawal) return new(Status.Discontinued, pot.Successor is null ? withdrawal.Basis : StatusBasis.Superseded, withdrawal.Date);
        if (missed <= Grace) return new(Status.Current, StatusBasis.GwStorefront);
        if (pot.Codes.Any(code => code.IsOnCodeMap) && !pot.Codes.Any(code => code.WasOnSale)) return new(Status.Upcoming, StatusBasis.GwCodeMap);
        return firstReading is null ? new(Status.Current, StatusBasis.GwTrade)
            : new(Status.SuspectedDiscontinued, StatusBasis.AbsentFromGwStorefront, pot.Offers.Max(offer => (DateOnly?)offer.Row.LastSeen) ?? firstReading);
    }
}
