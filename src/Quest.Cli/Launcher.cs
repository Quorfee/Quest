using Quest.Engine.Packs;

namespace Quest.Cli;

/// <summary>Finding packs, stories and the save folder.</summary>
internal static class Launcher
{
    /// <summary>The packs folder next to the program, or the nearest one above the working folder.</summary>
    public static string? FindPacks()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "packs");
                if (File.Exists(Path.Combine(candidate, "base", "pack.yaml")))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    /// <summary>Installed story packs: those that set a title. The base pack and add-ons don't.</summary>
    public static IReadOnlyList<(string Id, string Name)> Stories(IReadOnlyList<IPackSource> packs) =>
        [.. packs
            .Select(p => PackLoader.ReadManifest(p))
            .Where(m => m is not null && m.Settings.ContainsKey("title"))
            .Select(m => (m!.Id, m.Settings["title"]))
            .OrderBy(s => s.Id, StringComparer.Ordinal)];

    /// <summary>The story to play when none is named: the only one installed, else the bundled sandbox.</summary>
    public static string? DefaultStory(IReadOnlyList<IPackSource> packs)
    {
        var stories = Stories(packs);
        if (stories.Count == 1)
        {
            return stories[0].Id;
        }

        return packs
            .Select(p => PackLoader.ReadManifest(p))
            .Where(m => m is not null && m.Settings.ContainsKey("title") && m.Settings.TryGetValue("sandbox", out var sandbox) && sandbox == "true")
            .Select(m => m!.Id)
            .Order(StringComparer.Ordinal)
            .FirstOrDefault();
    }

    public static string DataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Quest");

    public static string DefaultSaves(string story) => Path.Combine(DataFolder, "saves", story);

    public static int TerminalWidth()
    {
        try
        {
            return Console.IsOutputRedirected ? 80 : Math.Clamp(Console.WindowWidth, 20, 100);
        }
        catch (IOException)
        {
            return 80;
        }
    }
}
