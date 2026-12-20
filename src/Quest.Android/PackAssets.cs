using Android.Content;

namespace Quest.Android;

/// <summary>
/// The engine reads packs from folders, so the packs bundled as assets are copied out to the app's
/// files once per install or update. A new version replaces them; saves live elsewhere and are kept.
/// </summary>
internal static class PackAssets
{
    public static string CopyOut(Context context)
    {
        // Changes with every install or update of the app.
        var version = context.PackageManager!.GetPackageInfo(context.PackageName!, 0)!.LastUpdateTime;
        var root = Path.Combine(context.FilesDir!.AbsolutePath, "packs");
        var stamp = Path.Combine(root, ".version");
        var current = version.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (File.Exists(stamp) && File.ReadAllText(stamp) == current)
        {
            return root;
        }

        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        Copy(context.Assets!, "packs", root);
        File.WriteAllText(stamp, current);
        return root;
    }

    private static void Copy(global::Android.Content.Res.AssetManager assets, string from, string to)
    {
        var children = assets.List(from) ?? [];
        if (children.Length == 0)
        {
            // A file: folders always list their children.
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            using var source = assets.Open(from);
            using var target = File.Create(to);
            source.CopyTo(target);
            return;
        }

        foreach (var child in children)
        {
            Copy(assets, $"{from}/{child}", Path.Combine(to, child));
        }
    }
}
