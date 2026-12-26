using System.Collections.ObjectModel;
using System.Globalization;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>What a product's page said; or only how often it was read in vain.</summary>
public interface IPageFacts
{
    int? DetailMisses { get; init; }
}

/// <summary>
/// The pages of a site's products, of which each is read once and then remembered here, in the source's cursor. So a price
/// is that of the day it was read. To have all pages read again, delete the cursor.
/// </summary>
public sealed record PagesReadOnce<T> where T : class, IPageFacts, new()
{
    /// <summary>By the site's id of the product.</summary>
    public IReadOnlyDictionary<string, T> Details { get; init; } = ReadOnlyDictionary<string, T>.Empty;

    /// <summary>What the product's page said, if it has been read and said anything.</summary>
    public T? Of(string id) => Details.GetValueOrDefault(id) is { DetailMisses: null } facts ? facts : null;

    /// <summary>Reads the pages that are due and returns what is known then of the products that are listed.</summary>
    /// <param name="addresses">The page of every listed product, by its id.</param>
    /// <param name="factsOf">What the text of a product's page says, or null when it is no product's page.</param>
    public async Task<PagesReadOnce<T>> ReadDue(SourceRun run, IReadOnlyDictionary<string, string> addresses, Tally counts, Func<string, string, T?> factsOf, CancellationToken stop)
    {
        var details = Details.Where(page => addresses.ContainsKey(page.Key)).ToDictionary(StringComparer.Ordinal);
        await DetailQueue.Read(Due(addresses.Keys), run.Budget, counts, async id =>
        {
            var page = await run.Site.GetText(addresses[id], stop);
            details[id] = factsOf(id, page) ?? new() { DetailMisses = (Details.GetValueOrDefault(id)?.DetailMisses ?? 0) + 1 };
        }, (id, failure) =>
        {
            if (failure.Status != 404) return false;
            details[id] = new() { DetailMisses = DetailQueue.MostMisses }; // the site lists it and has no page of it
            return true;
        });
        return new() { Details = details };
    }

    /// <summary>First the pages never read, then those that said nothing yet, each by number.</summary>
    public IReadOnlyList<string> Due(IEnumerable<string> ids) =>
    [
        .. ids.Where(id => !Details.TryGetValue(id, out var facts) || facts.DetailMisses < DetailQueue.MostMisses)
            .OrderBy(Details.ContainsKey).ThenBy(id => long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0).ThenBy(id => id, StringComparer.Ordinal),
    ];
}
