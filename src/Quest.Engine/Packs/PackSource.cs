namespace Quest.Engine.Packs;

/// <summary>Where a pack's files come from: a folder on disk, or memory in tests.</summary>
public interface IPackSource
{
    /// <summary>A human-readable location for error messages.</summary>
    string Location { get; }

    /// <summary>Relative paths of every file, using forward slashes, in a stable order.</summary>
    IEnumerable<string> Files();

    string Read(string path);
}

public sealed class DirectoryPackSource(string directory) : IPackSource
{
    public string Location { get; } = Path.GetFullPath(directory);

    public IEnumerable<string> Files() =>
        Directory.EnumerateFiles(Location, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(Location, f).Replace('\\', '/'))
            .Order(StringComparer.Ordinal);

    public string Read(string path) => File.ReadAllText(Path.Combine(Location, path));

    /// <summary>Every immediate subfolder of <paramref name="root"/> that holds a <c>pack.yaml</c>.</summary>
    public static IReadOnlyList<IPackSource> FindAll(string root) =>
        [.. Directory.EnumerateDirectories(root)
            .Where(d => File.Exists(Path.Combine(d, PackLoader.ManifestFile)))
            .Order(StringComparer.Ordinal)
            .Select(d => new DirectoryPackSource(d))];
}

public sealed class InMemoryPackSource(string location, IReadOnlyDictionary<string, string> files) : IPackSource
{
    public string Location { get; } = location;

    public IEnumerable<string> Files() => files.Keys.Order(StringComparer.Ordinal);

    public string Read(string path) => files[path];
}
