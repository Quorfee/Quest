using Quest.Engine.Core;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class PeopleTests
{
    [Fact]
    public void Asking_tells_what_they_know_once_then_reminds_you()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Play("e", "n");

        var first = game.Submit("ask brannagh about the brooch").Text;
        var again = game.Submit("ask her about the brooch").Text;

        Assert.Contains("silver brooch", first, StringComparison.Ordinal);
        Assert.True(game.World.HasFact(new FactKey(Id.Of("brackenford", "heard-of-brooch"), game.Player.Id)));
        Assert.NotEqual(first, again);
    }

    [Fact]
    public void Talking_with_nobody_named_picks_the_only_person_here()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Play("e", "n");

        Assert.Contains("Folk ask me about brooch", game.Submit("talk").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Npcs_are_built_from_their_layers()
    {
        var game = Sample.NewGame();
        var oswy = game.World.Entities.Single(e => e.Name == "Oswy");

        Assert.Equal("miller", oswy.Property(PeopleService.TitleProp));
        Assert.Contains("terse", game.People.Leanings(oswy));
        Assert.NotNull(oswy.Property(PeopleService.HistoryProp));
    }

    [Fact]
    public void Attacking_someone_peaceful_makes_them_fight_back()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Submit("n");
        var tamsin = game.World.Entities.Single(e => e.Name == "Tamsin");

        game.Submit("hit tamsin");

        Assert.True(tamsin.Flag(Props.Hostile));
    }

    [Fact]
    public void Running_out_of_health_ends_the_story()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Ledger.SetBase(game.Player.Id, CoreStats.Health, 1, Engine.Ledger.Cause.Of("test"));
        game.Play("go to crow hill", "n", "n");

        for (var i = 0; i < 50 && !game.Over; i++)
        {
            game.Submit("wait");
        }

        Assert.True(game.Over);
        Assert.Contains("UNDO", game.Submit("look").Text, StringComparison.Ordinal);
    }
}
