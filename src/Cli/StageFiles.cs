using WarHub.Catalog.Core;
using WarHub.Catalog.Paints;
using WarHub.Catalog.Products;

namespace WarHub.Catalog.Cli;

/// <summary>
/// The files that each stage makes. A command saves them and <c>check</c> compares them with the committed ones; both ask
/// here, so no stage can write what the check does not see.
/// </summary>
public static class StageFiles
{
    private const string RosterHeader = "Written by `warhub products` from what Games Workshop's files and shop, and other shops, say of its paints.\nCorrect a fact in data/paints/overrides.yaml, not here.";
    private const string RehomedHeader = "Written by `warhub products`: what stands elsewhere than its source has it. Nothing here waits for a decision.";
    private const string ProposalsHeader = "Written by `warhub products`: which product took the place of which, by Games Workshop's registers of changed codes.\nLook at a sample of `readyToPromote`, then copy it into `supersessions` of data/catalog/matches.yaml.";
    private const string HarvestHeader = "Written by `warhub paints`: what the maker's shop and printed list say of its paints, and the barcodes that others state for them.\n"
        + "What `candidates` lists went nowhere. It keeps what the last run found, so to retire an entry, delete it here.";
    private const string BrandHeader = "Written by `warhub paints`. Correct a fact in data/paints/overrides.yaml, not here.";
    private const string SetsHeader = "Written by `warhub paints` and `warhub products`: the paints of each boxed set, found by what the box's source prints.\n"
        + "Correct a misprint in data/catalog/set-refs.yaml, not here.";

    public static void AddRosters(this OutputFiles output, RosterResult made)
    {
        foreach (var (brand, roster) in made.Rosters) output.Yaml($"{DataFolder.RostersFolder}/{brand}.yaml", roster, RosterHeader);
        output.OwnFolder(DataFolder.RostersFolder, "*.yaml");
    }

    public static void AddProducts(this OutputFiles output, ProductResult made)
    {
        foreach (var (name, text) in Shards.Of(made.Products).AsParallel().AsOrdered().Select(file => (file.Key, Yaml.Write(file.Value)))) output.Text($"{DataFolder.ProductsFolder}/{name}", text);
        output.OwnFolder(DataFolder.ProductsFolder, "*.yaml");
        output.Yaml(DataFolder.ConflictsFile, new ConflictsFile(made.Review.Conflicts));
        output.Yaml(DataFolder.RehomedFile, new RehomedFile(made.Review.Rehomed), RehomedHeader);
        output.Yaml(DataFolder.ProposalsFile, made.Proposals, ProposalsHeader);
    }

    public static void AddCategorizeReport(this OutputFiles output, ProductResult made) => output.Yaml(DataFolder.CategorizeReportFile, made.Categories);

    public static void AddHarvest(this OutputFiles output, IReadOnlyDictionary<string, HarvestFile> made) => output.AddUnderSlug(DataFolder.HarvestFolder, made, HarvestHeader);

    public static void AddBrands(this OutputFiles output, IEnumerable<BrandFile> brands)
    {
        foreach (var (slug, text) in brands.AsParallel().AsOrdered().Select(brand => (brand.BrandSlug, Yaml.Write(brand, BrandHeader)))) output.Text($"{DataFolder.BrandsFolder}/{slug}.yaml", text);
    }

    /// <summary>The two files that follow from the brands alone.</summary>
    public static void AddEquivalences(this OutputFiles output, EquivalencesFile made, IReadOnlyList<BrandFile> brands)
    {
        output.Yaml(DataFolder.EquivalencesFile, made);
        output.Yaml(DataFolder.PaintManifestFile, PaintBuild.ManifestOf(brands));
    }

    public static void AddSetContents(this OutputFiles output, IReadOnlyDictionary<string, SetContentsFile> made) => output.AddUnderSlug(DataFolder.SetContentsFolder, made, SetsHeader);

    private static void AddUnderSlug<T>(this OutputFiles output, string folder, IReadOnlyDictionary<string, T> made, string header)
    {
        foreach (var (slug, file) in made) output.YamlUnderSlug(folder, slug, file, header);
        output.OwnFolder(folder, "*.yaml");
    }

    public static string Summary(ProductResult made) =>
        $"{made.Products.Count} products of {made.Products.DistinctBy(product => product.Manufacturer, StringComparer.Ordinal).Count()} makers, {made.Categories.Summary.Undecided} without a category; " +
        $"for people: {made.Review.Conflicts.Count} conflicts, {made.Categories.Conflicts.Count} disagreements, {made.Proposals.ReadyToPromote.Count} supersessions";
}
