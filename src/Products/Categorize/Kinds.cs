using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>What a product is: its category, its packaging, what a supply is for, and how much is in it.</summary>
internal sealed class Kinds(Taxonomy taxonomy, PaintIndex paints)
{
    private readonly HashSet<string> sets = taxonomy.Words.Packaging.Where(word => word.MapsTo == "set").Select(word => word.Slug).Append("set").ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// A category that a source or a person gave stays. Else the shops' shelves decide, then what the maker's codes and names
    /// say, then the paint catalog's barcodes, and last the words of the name.
    /// </summary>
    public Product Category(Product product, Subject subject)
    {
        var answer = Voted(product, subject) ?? subject.MakersTable?.First(Question.Category);
        var isPaint = PaintsOn(product, paints).Any();
        if (isPaint && answer is not null && answer.Clause.Category != "paint")
            subject.Report("paint-barcode-vs-taxonomy", $"the paint catalog publishes this barcode, but {answer} says {answer.Clause.Category}");
        if (product.CategoryBasis != Basis.Unknown) return product;
        if (answer is not null) return product with { Category = answer.Clause.Category, CategoryBasis = answer.Basis };
        if (isPaint) return product with { Category = "paint", CategoryBasis = Basis.PaintBarcode };
        return InName(product, Question.Category, taxonomy.Lexicon) is { } word ? product with { Category = word.Category, CategoryBasis = Basis.Lexicon } : product;
    }

    /// <summary>Each source of the best rank that answers has one vote for each category it gives. A tie decides nothing.</summary>
    private static Answer? Voted(Product product, Subject subject)
    {
        var answers = subject.OfSources(Question.Category).ToList();
        var best = answers.Where(answer => answer.Rank == answers[0].Rank).ToList();
        var votes = best.DistinctBy(answer => (answer.Who, answer.Clause.Category)).CountBy(answer => answer.Clause.Category!, StringComparer.Ordinal)
            .OrderByDescending(vote => vote.Value).ToList();
        if (votes.Count < 2) return best.FirstOrDefault();
        var winner = votes[0].Value > votes[1].Value ? best.First(answer => answer.Clause.Category == votes[0].Key) : null;
        if (product.CategoryBasis is not (Basis.Stated or Basis.Override))
        {
            var said = string.Join("; ", best.Select(answer => $"{answer.Who}={answer.Clause.Category}").Order(StringComparer.Ordinal));
            var outcome = winner is null ? "a tie, left to the code and name rungs" : $"decided {winner.Clause.Category}";
            subject.Report("category-disagreement", $"{Json.WordOf(best[0].Rank)}: {said} -- {outcome}");
        }
        return winner;
    }

    public static Product Packaging(Product product, Subject subject)
    {
        var packaging = product.Packaging ?? subject.First(Question.Packaging)?.Clause.Packaging;
        return product with { Packaging = product.Category == "paint-set" && packaging is (null or "single") ? "set" : packaging };
    }

    /// <summary>Only a paint or a supply that is no set has a role. What a source or a person gave stays.</summary>
    public Product Role(Product product, Subject subject)
    {
        var archived = PaintsOn(product, paints).LastOrDefault()?.Role;
        var answer = subject.First(Question.Role);
        var isDecided = product.RoleBasis is Basis.Stated or Basis.Override;
        // Asked of the product as it came: what is a paint or a supply only since this run is missing in the report.
        if (archived is { } role && answer is not null && answer.Clause.Role != role && !isDecided && HasRole(subject.Found))
            subject.Report("role-disagreement", $"the paint archive says {Json.WordOf(role)}, but {answer} says {Json.WordOf(answer.Clause.Role!.Value)}");

        if (!isDecided)
            product = !HasRole(product) ? product with { Role = null, RoleBasis = null }
                : answer is not null ? product with { Role = answer.Clause.Role, RoleBasis = answer.Basis }
                : archived is not null ? product with { Role = archived, RoleBasis = Basis.PaintArchive }
                : InName(product, Question.Role, taxonomy.Lexicon) is { } word ? product with { Role = word.Role, RoleBasis = Basis.Lexicon }
                : product with { Role = null, RoleBasis = Basis.Unknown };

        if ((product.Category, product.Role) is
            ("paint", Core.Role.Applicator or Core.Role.Tool) or
            ("hobby-auxiliary", Core.Role.Colour or Core.Role.Primer or Core.Role.Varnish or Core.Role.Medium or Core.Role.Cleaner or Core.Role.Texture or Core.Role.Pigment))
            subject.Report("role-category-mismatch", $"{product.Category} with role {Json.WordOf(product.Role!.Value)} ({Json.WordOf(product.RoleBasis!.Value)})");
        return product;
    }

    private bool HasRole(Product product) => product.Category is "paint" or "hobby-auxiliary" && !sets.Contains(product.Packaging ?? "");

    /// <summary>For what is sold by measure. The paint catalog read the maker's label, and shops' titles are often behind it.</summary>
    public Product Size(Product product, Subject subject)
    {
        if (product.VolumeMl is not null || product.WeightG is not null || product.Category is not ("paint" or "hobby-auxiliary")
            || product.Packaging is not (null or "single" or "multipack")) return product;
        if (PaintsOn(product, paints).LastOrDefault(paint => paint.Details.VolumeMl is not null || paint.Details.WeightG is not null)?.Details is { } details)
            return product with { VolumeMl = details.VolumeMl, WeightG = details.WeightG };
        var titles = subject.Rows.Select(row => row.Name).Distinct(StringComparer.Ordinal).ToList();
        var size = TitleSize.Of(titles);
        if (size.Disagree) subject.Report("size-disagreement", string.Join(" | ", titles.Order(StringComparer.Ordinal)));
        return product with { VolumeMl = size.VolumeMl, WeightG = size.WeightG };
    }

    /// <summary>The paints on the first of its barcodes that a paint has. Of several the last counts.</summary>
    public static IEnumerable<Paint> PaintsOn(Product product, PaintIndex paints) => product.Barcodes.Select(paints.WithBarcode).FirstOrDefault(found => found.Any()) ?? [];

    /// <summary>What the words of the name say, if nobody knows better.</summary>
    public static LexiconEntry? InName(Product product, Question question, Lexicon lexicon) =>
        lexicon.Entries.Where(entry => question == Question.Category ? entry.Category is not null : entry.Role is not null)
            .FirstOrDefault(entry => DataPattern.Find(entry.NameMatches, ignoreCase: true).IsMatch(product.Name));
}
