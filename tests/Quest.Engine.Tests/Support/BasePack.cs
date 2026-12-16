using Quest.Engine.Packs;

namespace Quest.Engine.Tests.Support;

/// <summary>The real base pack, loaded once for tests.</summary>
internal static class BasePack
{
    public static GameContent Content { get; } = PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "base");
}
