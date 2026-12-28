using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

/// <summary>Places a pack writes and an island's rules put in the wilds, played in the Wilder Isle example.</summary>
public class SetPieceTests
{
    private static readonly GameContent Content = PackLoader.Load(
        [.. DirectoryPackSource.FindAll(Repo.Packs), .. DirectoryPackSource.FindAll(Path.Combine(Repo.Root, "examples"))],
        "wilder-isle");

    [Fact]
    public void People_nearby_speak_of_it_and_then_you_can_walk_there()
    {
        var game = new GameSession(Content);
        game.Begin();
        Assert.Contains("You don't know the way to the Leaning Stone", game.Play("go to the leaning stone"), StringComparison.Ordinal);

        var site = Assert.Single(game.Overland.Sites);
        var town = Assert.Single(game.Overland.Island!.Plan.Settlements, s => game.Overland.SpokenOf(s).Count > 0);
        game.Ledger.SetPosition(game.Player.Id, game.Overland.Island.StartIn(town), Cause.Of("test"));
        game.Follow(force: true);
        Assert.Contains("Folk here speak of the Leaning Stone (", game.Play("look"), StringComparison.Ordinal);

        // The road may be interrupted; carry on until there.
        var told = game.Play("go to leaning stone");
        for (var i = 0; i < 20 && game.CurrentPlace?.Area?.Name != site.Name; i++)
        {
            told += game.Play("continue");
        }

        Assert.Equal("the Leaning Stone", game.CurrentPlace?.Name);
        Assert.Contains("nothing grows", told, StringComparison.Ordinal);
        Assert.Contains("offering bowl", told, StringComparison.Ordinal);
        Assert.Single(game.World.Entities, e => e.Template == Id.Parse("wilder-isle:offering-bowl"));

        // It is furnished once: leaving and coming back doesn't put another there.
        game.Play("look", "wait", "look");
        Assert.Single(game.World.Entities, e => e.Template == Id.Parse("wilder-isle:offering-bowl"));
        Assert.Single(game.World.Entities, e => e.Name == "wight of the stone");
    }
}
