using System.Text.Json;

namespace WarHub.Catalog.Core;

/// <summary>A fault in one of our files, for the person who has to correct it.</summary>
public sealed record Problem(string File, int? Line, string Message)
{
    public override string ToString() => Line is null ? $"{File}: {Message}" : $"{File}:{Line}: {Message}";
}

/// <summary>Input that cannot be used. It holds every fault found, so that one run shows them all.</summary>
public sealed class DataException(IReadOnlyList<Problem> problems) : Exception(string.Join('\n', problems))
{
    public DataException(string file, int? line, string message) : this([new Problem(file, line, message)]) { }

    public DataException(string file, int? line, JsonException error) : this(file, line, Json.Describe(error)) { }

    public IReadOnlyList<Problem> Problems { get; } = problems;

    public static void ThrowIfAny(IReadOnlyList<Problem> problems)
    {
        if (problems.Count > 0) throw new DataException(problems);
    }

    /// <summary>The faults of our files that an exception stands for: work that is done side by side throws them wrapped. Null when it is about anything else.</summary>
    public static DataException? In(Exception error) => error switch
    {
        DataException fault => fault,
        AggregateException all when all.InnerExceptions.All(inner => inner is DataException) => new([.. all.InnerExceptions.Cast<DataException>().SelectMany(fault => fault.Problems).Distinct()]),
        _ => null,
    };
}
