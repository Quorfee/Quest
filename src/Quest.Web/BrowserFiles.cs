using System.Runtime.InteropServices.JavaScript;

namespace Quest.Web;

/// <summary>
/// Saves and settings are files in the browser's in-memory file system, which a reload empties. This
/// copies them into the page's IndexedDB storage when they change, and back when the page opens.
/// </summary>
internal static partial class BrowserFiles
{
    public const string Root = "/quest";

    private static readonly Dictionary<string, (DateTime Written, long Length)> Kept = [];

    public static async Task Load()
    {
        Directory.CreateDirectory(Root);
        var names = await Names();
        foreach (var name in names.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var path = Path.GetFullPath(Path.Combine(Root, name));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, Convert.FromBase64String(await Read(name)));
            Kept[name] = Stamp(path);
        }
    }

    /// <summary>Stores what has changed since last time and forgets what has been deleted.</summary>
    public static void Keep()
    {
        var there = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetRelativePath(Root, path);
            there.Add(name);
            var stamp = Stamp(path);
            if (!Kept.TryGetValue(name, out var before) || before != stamp)
            {
                Kept[name] = stamp;
                Write(name, File.ReadAllBytes(path));
            }
        }

        foreach (var name in Kept.Keys.Where(k => !there.Contains(k)).ToList())
        {
            Kept.Remove(name);
            Delete(name);
        }
    }

    private static (DateTime, long) Stamp(string path)
    {
        var file = new FileInfo(path);
        return (file.LastWriteTimeUtc, file.Length);
    }

    [JSImport("fileNames", "quest")]
    private static partial Task<string> Names();

    [JSImport("readFile", "quest")]
    private static partial Task<string> Read(string name);

    [JSImport("writeFile", "quest")]
    private static partial void Write(string name, byte[] content);

    [JSImport("deleteFile", "quest")]
    private static partial void Delete(string name);
}
