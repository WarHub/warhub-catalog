using WarHub.Catalog.Core;

namespace WarHub.Catalog.Acquire;

/// <summary>Reads products' own pages one after another, for what the listing does not say. What one run leaves, the next takes up.</summary>
public static class DetailQueue
{
    /// <summary>A page that was read this often in vain is left alone, or it would cost a request in every run.</summary>
    public const int MostMisses = 3;

    /// <summary>
    /// Reads the first <paramref name="budget"/> of <paramref name="queue"/>. A page that fails is one page's trouble. When the
    /// site throttles or blocks us, or the time is up, the rest waits for the next run, because it would fare no better.
    /// </summary>
    /// <param name="isAnswer">Takes a failure that says something about the item, such as a 404, and returns true. Any other changes nothing.</param>
    public static async Task Read<T>(IReadOnlyList<T> queue, int? budget, Tally counts, Func<T, Task> read, Func<T, FetchException, bool>? isAnswer = null)
    {
        var items = queue.Take(budget ?? queue.Count).ToList();
        for (var index = 0; index < items.Count; index++)
        {
            counts["details_fetched"]++;
            try
            {
                await read(items[index]);
            }
            catch (FetchException error) when (error.EndsQueue)
            {
                counts["detail_fetch_errors"]++;
                counts["details_throttled"] = items.Count - index - 1;
                return;
            }
            catch (FetchException error)
            {
                if (isAnswer?.Invoke(items[index], error) != true) counts["detail_fetch_errors"]++;
            }
        }
    }
}
