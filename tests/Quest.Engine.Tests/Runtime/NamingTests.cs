using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.Tests.Support;
using Quest.Engine.World;

namespace Quest.Engine.Tests.Runtime;

public sealed class NamingTests : IDisposable
{
    private static readonly Lazy<GameContent> Isle = new(() => PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "isle"));

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "quest-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void Generated_houses_are_named_for_the_buildings_they_are()
    {
        var game = new GameSession(Isle.Value, 1);
        game.Begin();

        var rooms = game.Places.Places.Where(p => p.Kind == PlaceKind.Room).ToList();
        Assert.NotEmpty(rooms);
        Assert.Contains(rooms, r => r.Name is "a cottage" or "a house" or "a hut");
    }

    [Fact]
    public void You_can_name_a_place_and_the_name_survives_a_restore()
    {
        var game = Sample.NewGame(saveDirectory: _directory);
        game.Begin();
        game.Submit("go to the fields");
        var unnamed = game.Places.Places.First(p => p.Area is null && p.Kind == PlaceKind.Outdoor && p.Cells.Count > 4);
        game.Ledger.SetPosition(game.Player.Id, unnamed.Anchor, Quest.Engine.Ledger.Cause.Of("test"));
        game.Settle();

        var text = game.Submit("name this place the old drove").Text;

        Assert.Contains("From now on, this place is the Old Drove.", text, StringComparison.Ordinal);
        Assert.Equal("the Old Drove", game.CurrentPlace!.Name);
        game.Submit("save");
        game.Submit("restore");
        Assert.Equal("the Old Drove", game.CurrentPlace!.Name);
    }

    [Fact]
    public void Places_with_authored_names_keep_them()
    {
        var game = Sample.NewGame();
        game.Begin();
        var name = game.CurrentPlace!.Name;

        Assert.Contains("already has a name", game.Submit("call it Mossgate").Text, StringComparison.Ordinal);
        Assert.Equal(name, game.CurrentPlace!.Name);
    }
}
