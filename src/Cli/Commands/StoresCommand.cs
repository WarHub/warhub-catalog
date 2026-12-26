using System.CommandLine;
using WarHub.Catalog.Acquire;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Cli.Commands;

internal static class StoresCommand
{
    private const string Header = "Written by `warhub stores`: barcodes that shops state for the paints of a brand whose maker states none.\nWhich shops, and in what order we trust them, is in data/paints/store-sources.yaml.";

    public static Command Create(Option<DirectoryInfo> data, Option<DateOnly> today)
    {
        var what = new Argument<string[]>("brands") { Description = "brands, or single shops as brand/shop; the other shops of that brand keep what they said (default: every brand)", Arity = ArgumentArity.ZeroOrMore };
        var record = new Option<DirectoryInfo?>("--record") { Description = "keep every request and answer in this folder, by brand and shop" };
        var replay = new Option<DirectoryInfo>("--replay") { Description = "take the answers from such a folder and ask nobody" }.AcceptExistingOnly();
        var command = new Command("stores", "reads the barcodes of paints from the shops that sell them") { what, record, replay };
        command.SetAction((result, stop) =>
        {
            SiteClient Connect(string brand, Store store)
            {
                var played = result.GetValue(replay);
                return SiteClient.For(Recording.Around(SiteClient.Web, Path.Combine(brand, store.Id), result.GetValue(record), played), TimeProvider.System, store.BaseUrl, store.Politeness, waits: played is null);
            }
            return Run(new DataFolder(result.GetRequiredValue(data).FullName), result.GetRequiredValue(what), result.GetValue(today), Connect, result.InvocationConfiguration, stop);
        });
        return command;
    }

    /// <summary>A brand is written when all its shops are read, so what a failure ends is as it was, and the brands before it are new.</summary>
    private static async Task<int> Run(DataFolder data, IReadOnlyList<string> what, DateOnly today, Func<string, Store, SiteClient> connect, InvocationConfiguration console, CancellationToken stop)
    {
        try
        {
            foreach (var (brand, asked) in Asked(data.StoreSources, what))
            {
                var file = await StoreBarcodes.Read(data.StoreSources[brand].Stores, asked, data.Stores.GetValueOrDefault(brand), today, store => connect(brand, store), stop);
                foreach (var (store, snapshot) in file.Stores.Where(store => asked.Contains(store.Key)))
                    console.Output.WriteLine($"{brand}/{store}: {snapshot.Scanned} products, {snapshot.WithBarcode} barcodes, {snapshot.Contributed} of them new");
                if (file.Items.Count == 0) continue; // a brand without a barcode has no file
                var output = new OutputFiles(data.Root);
                output.YamlUnderSlug(DataFolder.StoresFolder, brand, file, Header);
                output.Save();
            }
            return 0;
        }
        catch (FetchException error)
        {
            console.Error.WriteLine(error.Message);
            return error.EndsQueue ? 3 : 1;
        }
    }

    /// <summary>The stores to read, by brand, both in the order of our file.</summary>
    private static IReadOnlyList<(string Brand, IReadOnlySet<string> Stores)> Asked(IReadOnlyDictionary<string, BrandStores> brands, IReadOnlyList<string> what)
    {
        var all = brands.SelectMany(brand => brand.Value.Stores.Select(store => (Brand: brand.Key, Store: store.Id))).ToList();
        bool Means(string name, (string Brand, string Store) store) => name == store.Brand || name == $"{store.Brand}/{store.Store}";
        if (what.FirstOrDefault(name => !all.Any(store => Means(name, store))) is { } unknown)
            throw new DataException("data/paints/store-sources.yaml", null, $"there is no brand or shop '{unknown}'");
        return [.. all.Where(store => what.Count == 0 || what.Any(name => Means(name, store))).GroupBy(store => store.Brand, StringComparer.Ordinal)
            .Select(brand => (brand.Key, (IReadOnlySet<string>)brand.Select(store => store.Store).ToHashSet(StringComparer.Ordinal)))];
    }
}
