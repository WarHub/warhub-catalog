using System.Globalization;
using System.Text.RegularExpressions;
using WarHub.Catalog.Core;

namespace WarHub.Catalog.Products;

/// <summary>
/// How many models a box holds, of what they are made and in which scale, where their maker says so: with a shelf or a tag
/// of its shop, or in the text of the page. What the text leaves open stays open.
/// </summary>
public static partial class BoxFacts
{
    private const int LongestItem = 120;
    /// <summary>The page gives numbers, but not which of them is that of the box. Then an older page does not tell it either.</summary>
    private const int Unclear = 0;

    public static IReadOnlyList<Product> AddTo(IReadOnlyList<Product> products, IReadOnlyList<Entity> entities, Taxonomy taxonomy, ProductOverrides decided)
    {
        var rows = entities.ToDictionary(entity => entity.Id, entity => entity.Members, StringComparer.Ordinal);
        return [.. products.AsParallel().AsOrdered().Select(product => product.Category is "miniatures" or "terrain" ? Read(product, rows[product.Id], taxonomy, decided.Products.GetValueOrDefault(product.Id)) : product)];
    }

    /// <summary>What one page of the maker says.</summary>
    /// <param name="Shelves">Every word that the site put to the product.</param>
    /// <param name="Words">Which of them name a material or a scale.</param>
    private sealed record Page(string Name, string Text, IReadOnlyList<string> Shelves, Mapping Words)
    {
        public IReadOnlyList<Material> Materials => [.. Shelves.Where(Words.Material.ContainsKey).Select(shelf => Words.Material[shelf]).Distinct().Order()];
        public string? Scale => Shelves.Select(shelf => Words.Scale.GetValueOrDefault(shelf)).FirstOrDefault(scale => scale is not null);
    }

    private static Product Read(Product product, IReadOnlyList<Listing> members, Taxonomy taxonomy, ProductOverride? decided)
    {
        // The newest page first: the maker may have put other models into the box.
        var rows = members.Where(row => row.IsAtMaker).OrderByDescending(row => row.LastShown).ThenBy(row => row.Stated.Key, StringComparer.Ordinal).ToList();
        if (rows.Count == 0) return product;
        var pages = rows.Select(row => new Page(row.Name, TextOf(row), [.. row.Stated.Hints.Flat.Select(hint => hint.Text)], taxonomy.MappingOf(row.Source.Id))).ToList();
        bool IsOpen(string field) => decided?.Decides(field) != true;
        return product with
        {
            Models = !IsOpen("models") || product.Category != "miniatures" ? product.Models
                : pages.Select(page => Count(page.Text) is 1 && Both().IsMatch(page.Name) && !Accessory().IsMatch(page.Name) ? Unclear : Count(page.Text)).Concat(pages.Select(page => ModelsInName(page.Name)))
                    .FirstOrDefault(number => number is not null) is int number and not Unclear ? number : null,
            Materials = !IsOpen("materials") ? product.Materials
                : pages.Select(page => page.Materials).Concat(pages.Select(page => MaterialsIn(page.Name, page.Text))).FirstOrDefault(found => found.Count > 0) ?? [],
            Scale = !IsOpen("scale") ? product.Scale : rows.Select(row => row.Stated.Hints["scale"].Text).Concat(pages.Select(page => page.Scale))
                .Concat(pages.Select(page => ScaleIn(page.Name) ?? ScaleIn(page.Text))).FirstOrDefault(scale => scale is not null),
        };
    }

    /// <summary>In lines, as the page has it. The old import kept the marks of its own way to write lists and bold letters.</summary>
    private static string TextOf(Listing row) =>
        Spaces().Replace(Marks().Replace(string.Join('\n', row.Stated.Hints["boxText"].Texts.Prepend(row.Stated.Hints["description"].Text ?? "")), ""), " ");

    /// <summary>The number that the text states for the whole box, or the sum of its list, or what "the kit builds".</summary>
    public static int? ModelsIn(string text) => Count(text) is int number and not Unclear ? number : null;

    private static int? Count(string text)
    {
        // What each box holds says nothing about an offer of several.
        if (EachBox().IsMatch(text)) return Unclear;
        // "To build one model" is about a part: each model can be built in one of several ways.
        var totals = Total().Matches(text).Where(found => IsMany(found) || (Number(found) == 1 && !ToBuild().IsMatch(found.Value))).Select(Number).Distinct().ToList();
        // Several numbers are the whole and its parts, or else unclear.
        if (totals.Count > 1) return totals.Max() * 2 == totals.Sum() ? totals.Max() : Unclear;
        // "One Killaboss miniature – a brutal leader – and their loyal Stab-grot"
        if (totals is [1] && Total().Matches(text).Any(found => Companion().IsMatch(RestOfLine().Match(text, found.Index + found.Length).Value))) return Unclear;
        if (totals.Count > 0) return totals[0];
        return Listed(text) ?? Kit(text);
    }

    private static int? Listed(string text)
    {
        var sum = 0;
        foreach (var line in text.Split('\n').Where(line => line.Length <= LongestItem && !Sentence().IsMatch(line)))
            if (Models().Match(line) is { Success: true } models) sum += Number(models);
            else if (Counted().IsMatch(line) ? !Accessory().IsMatch(BeforeRemark().Match(line).Value) : Uncounted().IsMatch(line)) return null; // models by another word, or another box
        return sum > 0 ? sum : null;
    }

    /// <summary>
    /// "This kit builds 10 Cryptguard, ghoul retainers for your armies". A second number or a choice makes it unclear, and so do
    /// several bases when it builds "a" thing: that can be a group.
    /// </summary>
    private static int? Kit(string text)
    {
        var kits = Builds().Matches(text).Select(found => (Number: Number(found), IsOther: found.Groups["also"].Success || AsOption().IsMatch(found.Value),
            IsGroup: found.Groups["a"].Success && Bases().Matches(text).DistinctBy(bases => bases.Value, StringComparer.Ordinal).Sum(Number) > 1, After: Asides().Replace(found.Groups["rest"].Value, ""))).ToList();
        if (kits.Count == 0 || kits.Exists(kit => kit.IsGroup)) return null;
        return kits.Exists(kit => kit.IsOther || kit.Number != kits[0].Number || MoreThanOne().IsMatch(kit.After) || (kit.Number == 1 && Companion().IsMatch(kit.After))) ? Unclear : kits[0].Number;
    }

    public static int? ModelsInName(string name)
    {
        // "3 sets (108 figures) and 1 officer" is more than the figures it counts.
        var found = InName().Matches(name).Where(IsMany).ToList();
        return found.Count == 1 && Counts().Count(name) == 1 ? Number(found[0]) : null;
    }

    public static IReadOnlyList<Material> MaterialsIn(string name, string text)
    {
        var whole = MaterialInName().Matches(name).Concat(OfMaterial().Matches(text).Concat(MadeOf().Matches(text)).Concat(ItemOfMaterial().Matches(text))
            .Where(found => !IsAboutAnother().IsMatch(text[Math.Max(0, found.Index - 40)..found.Index]) && !Without().IsMatch(found.Value))).ToList();
        // A gun of metal says nothing about its crew, but in a box of resin it is one material more.
        return whole.Count == 0 ? [] : [.. whole.Concat(PartOfMaterial().Matches(text)).SelectMany(found => AMaterial().Matches(found.Groups["of"].Value)).Select(found => found.Value.ToLowerInvariant() switch
        {
            "resin" => Material.Resin,
            "metal" or "pewter" => Material.Metal,
            "mdf" => Material.Mdf,
            _ => Material.Plastic,
        }).Distinct().Order()];
    }

    /// <summary>28mm, or 1:72. Where both are stated it is the first, and where one box has two of a kind, none.</summary>
    public static string? ScaleIn(string text)
    {
        var found = Scales().Matches(text);
        return Only(found.Select(scale => scale.Groups["mm"]), "mm") ?? Only(found.Select(scale => scale.Groups["ratio"]), "");

        static string? Only(IEnumerable<Group> groups, string unit) =>
            groups.Where(group => group.Success).Select(group => $"{group.Value.Replace('/', ':')}{unit}").Distinct(StringComparer.Ordinal).ToList() is [var one] ? one : null;
    }

    private static bool IsMany(Match found) => found.Groups["one"] is { Success: false };

    private static int Number(Match found) => found.Groups["n"].Value.ToLowerInvariant() switch
    {
        "a" or "an" or "a single" => 1,
        "thirty" => 30,
        var word when Array.IndexOf(NumberWords, word) is >= 0 and var index => index + 1,
        var digits => int.Parse(digits, CultureInfo.InvariantCulture),
    };

    private static readonly string[] NumberWords =
        ["one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen", "twenty"];

    private const RegexOptions AnyCase = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture;
    private const string N = "(?<n>[1-9][0-9]{0,2}|a single|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty|thirty)";
    private const string Miniatures = "(models|miniatures|figures|minis|(?<one>model|miniature|figure|mini))";
    // At most six words between the number and the models, and none that makes them something else.
    private const string Which = @"((?!(and|or|with|to|for|of|in|mm|free|different|other|these|more|additional|extra|alternative|bases?|cards?|sprues?|frames?|components?|parts?|heads?|inc[a-z]*)\b)[\p{L}\p{N}&’',®™-]+ ){0,6}?";
    private const string NotOfThem = @"\b(?! (bases?|cards?|cases?|holders?|stands?|sheets?|parts?|per)\b)";
    private const string M = "(plastic|resin|metal|pewter|mdf|pvc|hips)", Materials = $@"(?<of>{M}(\s*(,|and|&|/|\+|or)\s*([\p{{L}}-]+ )?{M})*)";
    private const string Some = @"((?!(bases?|glue|cards?|tokens?|dice|and|with|for|to|or|cement)\b)[\p{L}\p{N}&’'-]+ ){0,4}?";
    private const string NoBase = @"\b(?! ?(bases?|glue|cards?|tokens?|dice|require)\b)";

    [GeneratedRegex(@"[*_\\#]", RegexOptions.CultureInvariant)] private static partial Regex Marks();
    [GeneratedRegex(@"[ \t\u00A0]+", RegexOptions.CultureInvariant)] private static partial Regex Spaces();

    [GeneratedRegex($@"(?<!\b(sprues|frames|each (sprue|frame)),?( each)? (contain(s|ing)?\b[^.\n]{{0,40}})?)\b(contains?|containing|comprises?|comprising|includes|consists? of|consisting of|kit of|builds|makes( up)?|make up|supplied with|there are|(to|parts to|you to|can) (build|make|assemble)):? (a set of |a total of |enough (parts|components) (to (build|make|assemble)|for) )?{N}( ?x)? {Which}{Miniatures}{NotOfThem}", AnyCase)]
    private static partial Regex Total();
    [GeneratedRegex(@"\A(to|parts|you|can) ", AnyCase)] private static partial Regex ToBuild();
    [GeneratedRegex(@"\beach (box(ed set)?|set|pack|blister) contains\b", AnyCase)] private static partial Regex EachBox();

    [GeneratedRegex($@"\A[ •·–*-]*{N}( ?x)? {Which}{Miniatures}{NotOfThem}", AnyCase)] private static partial Regex Models();
    // "One model can be built as the leader" is no item.
    [GeneratedRegex($@"\A[ •·–*-]*{N} ((?!(which|that|who|with)\b)[\p{{L}}\p{{N}}’'-]+ ){{1,8}}?(can|may|might|could|will|must|is|are|has|have|carr(y|ies)|wields?)\b", AnyCase)] private static partial Regex Sentence();
    [GeneratedRegex($@"\A[ •·–*-]*({N}|an?)( ?[x×])? ", AnyCase)] private static partial Regex Counted();
    [GeneratedRegex(@"\A[^,(]*?(?= with |[,(]|\z)", RegexOptions.CultureInvariant)] private static partial Regex BeforeRemark();
    // "Plastic Alice and Bob Miniatures"
    [GeneratedRegex($@"\A(?!.*\b(is|are|be|can|for|of|this|these|your|our|all)\b)[^.:]*\w {Miniatures}[ .)]*\z", AnyCase)] private static partial Regex Uncounted();
    [GeneratedRegex(@"(?<!-)\b(bases?|cards?|sheets?|decals?|flags?|banners?|transfers?|dice|die|tokens?|markers?|(rule)?books?|booklets?|manuals?|guides?|leaflets?|instructions?|templates?|rulers?|sprues?|frames?|trays?|components?|parts|counters?|boards?|mats?|stands?|pages?|weapons?|heads?|arms|shields?|sticks?|tiles?|bags?|box|posters?|warscrolls?|datasheets?|pieces?|stickers?|acrylic|accessories)\b", AnyCase)]
    private static partial Regex Accessory();

    [GeneratedRegex($@"\b(?<also>additionally,? (this|the) )?(kits?|sets?|box|miniature|model)\b[^.\n]{{0,60}}?\b(?<also>also )?(builds?|makes?) (?!one of )({N}|(?<a>(?<n>an?))) (?<rest>[^.\n]*)", AnyCase)] private static partial Regex Builds();
    // "Ten models, including head options to make a Sergeant"
    [GeneratedRegex(@"\boptions? to make\b", AnyCase)] private static partial Regex AsOption();
    [GeneratedRegex($@"\b({N}|(?<n>an?))( ?x)? ([\p{{L}}\p{{N}}.-]+ ){{0,7}}?bases?\b", AnyCase)] private static partial Regex Bases();
    // Names with numbers in them, which one of them is the leader, and whose armies they fight in or how they are used.
    [GeneratedRegex(@"\bone of (which|them|these|whom)\b|\b[34]0,000\b|\b1[0-9]{3}\b|\bgames of ([^,]|,000)*|(\bfor (your|use)\b|,? (which|that) can be (fielded|used)\b).*?(?= accompanied by | along with |\z)|,? and (is|are) supplied with\b.*", AnyCase)] private static partial Regex Asides();
    [GeneratedRegex($@"\A((of|x|plastic|components?|([\p{{L}}’'-]+ ){{0,5}}(units?|squads?|squadrons?|sections?|platoons?|compan(y|ies)|battalions?|brigades?|detachments?|packs?|teams?|sets?|(war)?bands?|groups?|pairs?|regiments?|crews?|gangs?|army|armies|force|cohorts?|variety|range|number|selection|host|horde|mob))\b|([\p{{L}}’'-]+ ){{0,3}}(weapons?|cannons?|heads?|arms|pads|shields?|bases?|sprues?|frames?|cards?|parts|pieces)( (for|with|which|that|to|and)\b|[ ,–(-]*\z|,))|\b({N}|[0-9]+|or|either|both|alternatively|optional|plus|as well as|accompanied by|along with|and (his|her|its|their|an?))\b", AnyCase)] private static partial Regex MoreThanOne();

    // "One Painboss and Grot Orderly", "one Doom Diver Catapult with Goblin crew", "one Killaboss miniature – a brutal leader – and their loyal Stab-grot"
    [GeneratedRegex(@"\A[\p{L}\p{N}’' -]* and \p{Lu}|\bwith ([\p{L}-]+ ){0,3}(crew|retinue|familiar)\b|\b(accompanied by|along with|and (his|her|its|their)) (?!new\b)", RegexOptions.CultureInvariant)] private static partial Regex Companion();
    [GeneratedRegex(@"\G[^.\n]*", RegexOptions.CultureInvariant)] private static partial Regex RestOfLine();
    [GeneratedRegex(@"\A(?!.* with ).* and (?!the\b)", AnyCase)] private static partial Regex Both();

    [GeneratedRegex($@"(?<![\p{{L}}\p{{N}}/:.,-]){N}( ?x)? {Which}{Miniatures}{NotOfThem}", AnyCase)] private static partial Regex InName();

    [GeneratedRegex(@"(?<![\p{L}\p{N}/:.,-])[0-9]{1,3}( ?x)? \p{L}|\b(one|two|three|four|five|six|seven|eight|nine|ten|twelve|twenty) \p{L}", AnyCase)] private static partial Regex Counts();

    [GeneratedRegex($@"[(\[](?!use\b)[^)\]]*\b{Materials}\b[^)\]]*[)\]]|\b{Materials} {Some}(models?|miniatures?|figures?|kits?|box(ed)? sets?|sprues?|frames?)\b", AnyCase)] private static partial Regex MaterialInName();
    [GeneratedRegex($@"\b{Materials} {Some}(models?|miniatures?|minis|figures?|kits?|components|castings?|box(ed)? sets?|sprues?|frames?|vehicles?|infantry|cavalry|soldiers?|warriors?|tanks?|terrain|scenery|buildings?|versions?){NoBase}", AnyCase)] private static partial Regex OfMaterial();
    [GeneratedRegex($@"^[ •·–*-]*{N}( ?x)? ([\p{{L}}-]+ ){{0,2}}?{Materials}\b(?! ([\p{{L}}\p{{N}}’'-]+ ){{0,4}}(bases?|cards?|tokens?|dice|stands?|parts|heads?|arms|set)\b)", AnyCase | RegexOptions.Multiline)] private static partial Regex ItemOfMaterial();
    [GeneratedRegex($@"\b((made|cast|supplied|produced|moulded|molded|sculpted|printed|available|comes?|crafted|manufactured) (from|of|in|out of|entirely in) ([\p{{L}}\p{{N}}-]+[ ,]+){{0,3}}?|materials?: *([\p{{L}}-]+ ){{0,3}}?){Materials}{NoBase}", AnyCase)] private static partial Regex MadeOf();
    [GeneratedRegex($@"\b{Materials} {Some}(crew|cannons?|guns?|pieces?|parts?|turrets?|wheels?|barrels?|heads?|weapons?|officers?|command|gunners?|details?)\b", AnyCase)] private static partial Regex PartOfMaterial();
    [GeneratedRegex(M, AnyCase)] private static partial Regex AMaterial();
    [GeneratedRegex(@"\b(our|other|separate|separately|any|existing|these|with the|alongside|compatible with|like the|as the|use|using|from the|match) ((?!(is|are)\b)[\p{L}\p{N}-]+ ){0,3}\z", AnyCase)] private static partial Regex IsAboutAnother();
    [GeneratedRegex(@"\b(not?|without|optional|sold separately)\b", AnyCase)] private static partial Regex Without();

    // A bare "32mm" may be a base, "(30mm)" too, "(75mm)" is a gun, and so is the "75mm model" of a tank.
    [GeneratedRegex(@"(?<=[(\[])(?<mm>6|10|12|15|20|28|32|35|38|54) ?mm([ /-]*1[:/][0-9]+)?[)\]]|(?<![\p{L}\p{N}.,/-])((?<mm>6|10|12|15|20|28|30|32|35|38|40|54|75) ?mm([ -](""?heroic""? )?(scale|sized)\b|,? (figures?|miniatures?)\b(?! (bases?|cards?)\b)|,? (metal|plastic|resin|pewter) ([\p{L}\p{N}’'-]+ ){0,3}(miniatures?|models?|figures?)\b)|(?<mm>6|10|12|15|20|28|32|35|38|54) ?mm,? models\b)|\bscale:? *(?<mm>[1-9][0-9]) ?mm\b|(?<![\p{L}\p{N}.,/:-])(?<ratio>1[:/](35|48|50|56|60|64|72|76|87|100|144|148|285|300|350|400|450|600|700|1000|1200|2400|3000))(?![\p{L}\p{N}/])", AnyCase)]
    private static partial Regex Scales();
}
