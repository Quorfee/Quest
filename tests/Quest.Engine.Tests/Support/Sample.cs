using Quest.Engine.Packs;
using Quest.Engine.Runtime;

namespace Quest.Engine.Tests.Support;

/// <summary>The Brackenford sample story, loaded once; each test gets a fresh game from it.</summary>
internal static class Sample
{
    public static GameContent Content { get; } = PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "brackenford");

    public static GameSession NewGame(int seed = 1, string? saveDirectory = null) => new(Content, seed, saveDirectory);

    /// <summary>Plays lines one by one and returns everything printed.</summary>
    public static string Play(this GameSession game, params string[] lines) =>
        string.Join("\n", lines.Select(line => $"> {line}\n{game.Submit(line).Text}"));
}
