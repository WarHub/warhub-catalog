using System.Text;

namespace WarHub.Catalog.Core;

/// <summary>
/// What a command wants a folder to hold. Nothing is written until <see cref="Save"/>, so a command that fails leaves the
/// folder as it was, and a check can compare instead.
/// </summary>
public sealed class OutputFiles(string root)
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly Dictionary<string, byte[]> files = new(StringComparer.Ordinal);
    private readonly List<(string Folder, string Pattern)> own = [];

    public void Yaml<T>(string path, T value, string? header = null, bool dense = false) => Text(path, Core.Yaml.Write(value, header, dense));

    /// <summary>The file <c>&lt;slug&gt;.yaml</c> of a folder where the content of each file stands under its slug.</summary>
    public void YamlUnderSlug<T>(string folder, string slug, T content, string header) =>
        Yaml($"{folder}/{slug}.yaml", new Dictionary<string, T>(StringComparer.Ordinal) { [slug] = content }, header);

    public void Text(string path, string content) => Bytes(path, Utf8.GetBytes(content));

    public void Bytes(string path, byte[] content) => files.Add(path, content);

    /// <summary>A file of <paramref name="folder"/> that fits the pattern and is not among the files of this run is deleted.</summary>
    public void OwnFolder(string folder, string pattern) => own.Add((folder, pattern));

    /// <summary>Writes in the order in which the files were named, and says how many files changed on the disk.</summary>
    public int Save()
    {
        var changed = 0;
        foreach (var (path, content) in files)
        {
            var target = Path.Combine(root, path);
            if (File.Exists(target) && File.ReadAllBytes(target).AsSpan().SequenceEqual(content)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var temporary = target + ".tmp";
            using (var file = File.Create(temporary)) file.Write(content);
            File.Move(temporary, target, overwrite: true);
            changed++;
        }
        foreach (var path in Leftovers())
        {
            File.Delete(Path.Combine(root, path));
            changed++;
        }
        return changed;
    }

    /// <summary>Each file that is not on the disk as this run would write it, with the first line that differs.</summary>
    public IReadOnlyList<Problem> Compare() =>
    [
        .. files.Select(file => Fault(file.Key, file.Value)).OfType<Problem>()
            .Concat(Leftovers().Select(path => new Problem(Name(path), null, "nothing makes this file any more")))
            .OrderBy(problem => problem.File, StringComparer.Ordinal),
    ];

    private Problem? Fault(string path, byte[] wanted)
    {
        var target = Path.Combine(root, path);
        if (!File.Exists(target)) return new(Name(path), null, "the file is missing");
        var found = File.ReadAllBytes(target);
        if (found.AsSpan().SequenceEqual(wanted)) return null;
        var (old, made) = (Utf8.GetString(found).Split('\n'), Utf8.GetString(wanted).Split('\n'));
        var line = 0;
        while (line < old.Length && line < made.Length && old[line] == made[line]) line++;
        return new(Name(path), line + 1, $"the file has '{old.ElementAtOrDefault(line)}', this run makes '{made.ElementAtOrDefault(line)}'");
    }

    private string Name(string path) => $"{Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)))}/{path}";

    private List<string> Leftovers() =>
    [
        .. own.Where(folder => Directory.Exists(Path.Combine(root, folder.Folder)))
            .SelectMany(folder => Directory.GetFiles(Path.Combine(root, folder.Folder), folder.Pattern)
                .Select(file => $"{folder.Folder}/{Path.GetFileName(file)}"))
            .Where(path => !files.ContainsKey(path)).Order(StringComparer.Ordinal),
    ];
}
