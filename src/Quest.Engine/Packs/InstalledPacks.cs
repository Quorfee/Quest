namespace Quest.Engine.Packs;

/// <summary>
/// The packs a player can choose from: those that come with the game, and any they've added to their
/// own packs folder, which a new version of the game leaves alone.
/// </summary>
public static class InstalledPacks
{
    /// <summary>Where players put packs: <c>Quest/packs</c> in their local application data, beside their saves.</summary>
    public static string PlayersFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Quest", "packs");

    /// <summary>
    /// The bundled packs and then the player's. One of theirs that can't be read, or that has the id of
    /// a pack already found, is left out, so a mistake in it can't stop the other stories playing.
    /// </summary>
    public static IReadOnlyList<IPackSource> Find(string bundled, string? players)
    {
        var packs = DirectoryPackSource.FindAll(bundled).ToList();
        if (players is null || !Directory.Exists(players))
        {
            return packs;
        }

        var ids = packs.Select(p => PackLoader.ReadManifest(p)?.Id).ToHashSet(StringComparer.Ordinal);
        packs.AddRange(DirectoryPackSource.FindAll(players).Where(p => PackLoader.ReadManifest(p) is { } manifest && ids.Add(manifest.Id)));
        return packs;
    }
}
