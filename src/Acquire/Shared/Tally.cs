namespace WarHub.Catalog.Acquire;

/// <summary>What a reader counts for people, by name: <c>counts["pages_gone"]++</c>. A name nobody counted is 0.</summary>
public sealed class Tally() : Dictionary<string, int>(StringComparer.Ordinal)
{
    public new int this[string name]
    {
        get => this.GetValueOrDefault(name);
        set => base[name] = value;
    }
}
