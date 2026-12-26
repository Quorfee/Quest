using Quest.Engine.Ledger;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class GossipTests
{
    private static readonly Cause Test = Cause.Of("test");
    private static readonly string[] ColdGreetings = ["Ah, you again...", "What do you want now?", "You've a nerve, showing your face."];

    private static Entity Named(GameSession game, string name) => game.World.Entities.Single(e => e.Name == name);

    /// <summary>A game in the taproom with Brannagh and Oswy, and Oswy just attacked.</summary>
    private static GameSession AfterAnAttack()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Play("e", "n");
        var oswy = Named(game, "Oswy");
        game.Ledger.SetPosition(oswy.Id, game.Player.Position, Test);
        game.Submit("hit oswy");
        return game;
    }

    private static void PassHours(GameSession game, int hours)
    {
        for (var i = 0; i < hours; i++)
        {
            game.Ledger.Advance(TimeSpan.FromHours(1), Test);
            game.Submit("wait");
        }
    }

    [Fact]
    public void Witnesses_know_what_they_saw_first_hand()
    {
        var game = AfterAnAttack();
        var brannagh = Named(game, "Brannagh");
        var oswy = Named(game, "Oswy");

        var rumour = Assert.Single(game.Gossip.Known(brannagh), r => r.Kind == "attack");
        Assert.Equal(oswy, rumour.Subject);
        Assert.Equal(0, rumour.Hops);
        Assert.Equal(game.Clock.Now.Day, rumour.Day);
        Assert.True(game.Gossip.Knows(oswy, "attack", oswy));
        Assert.Contains("I saw you go for Oswy", game.Gossip.Tell(rumour), StringComparison.Ordinal);
    }

    [Fact]
    public void News_spreads_between_people_sharing_a_place_and_grows_in_the_telling()
    {
        var game = Sample.NewGame();
        game.Begin();
        var brannagh = Named(game, "Brannagh");
        var oswy = Named(game, "Oswy");
        var tamsin = Named(game, "Tamsin");
        game.Gossip.Learn(brannagh, "attack", oswy, 0, brannagh.Id, ["Oswy"], Test);
        game.Ledger.SetPosition(tamsin.Id, brannagh.Position, Test);
        game.Ledger.SetProperty(tamsin.Id, PeopleService.WorkProp, brannagh.Property(PeopleService.WorkProp), Test);
        var before = game.People.RegardFor(tamsin, game.Player);

        PassHours(game, 6);

        var heard = Assert.Single(game.Gossip.Known(tamsin), r => r.Kind == "attack");
        Assert.Equal(1, heard.Hops);
        Assert.Equal(brannagh.Id, heard.Source);
        Assert.NotEqual(game.Gossip.Tell(game.Gossip.Known(brannagh).First()), game.Gossip.Tell(heard));
        Assert.True(game.People.RegardFor(tamsin, game.Player) < before);
    }

    [Fact]
    public void Asking_for_news_tells_the_freshest_thing_they_know()
    {
        var game = AfterAnAttack();

        Assert.Contains("I saw you go for Oswy", game.Submit("ask brannagh about the news").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Greetings_remember_you_and_how_they_feel_about_you()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Play("e", "n");
        var brannagh = Named(game, "Brannagh");

        var first = game.Submit("talk to brannagh").Text;
        var second = game.Submit("talk to brannagh").Text;
        game.Ledger.SetBase(brannagh.Id, new StatKey(PeopleService.Regard, game.Player.Id), -60, Test);
        var cold = game.Submit("talk to brannagh").Text;

        Assert.StartsWith("Brannagh says, “", first, StringComparison.Ordinal);
        Assert.DoesNotContain("Folk ask me", second, StringComparison.Ordinal);
        Assert.Equal(3, game.Gossip.Meetings(brannagh));
        Assert.Contains(cold.Split('\n')[0], ColdGreetings.Select(g => $"Brannagh says, “{g}”"));
    }

    [Fact]
    public void A_greeting_brings_up_what_they_heard_of_you_once()
    {
        var game = AfterAnAttack();
        var brannagh = Named(game, "Brannagh");
        game.Ledger.SetFlag(brannagh.Id, Props.Hostile, false, Test);

        var first = game.Submit("talk to brannagh").Text;
        var second = game.Submit("talk to brannagh").Text;

        Assert.Contains("I saw you go for Oswy", first, StringComparison.Ordinal);
        Assert.DoesNotContain("I saw you go for Oswy", second, StringComparison.Ordinal);
    }

    [Fact]
    public void Debts_owed_become_news()
    {
        var game = Sample.NewGame();
        game.Begin();
        var brannagh = Named(game, "Brannagh");
        game.Ledger.SetBase(brannagh.Id, new StatKey(CoreStats.Owed, game.Player.Id), 5, Test);

        PassHours(game, 1);

        var debt = Assert.Single(game.Gossip.Known(brannagh), r => r.Kind == "debt");
        Assert.StartsWith("You owe me 5 copper", game.Gossip.Tell(debt), StringComparison.Ordinal);
    }

    [Fact]
    public void Kindness_is_seen_and_remembered()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Play("e", "n", "take bread");
        var brannagh = Named(game, "Brannagh");
        var before = game.People.RegardFor(brannagh, game.Player);

        game.Submit("give bread to brannagh");

        Assert.True(game.Gossip.Knows(brannagh, "kindness", brannagh));
        Assert.True(game.People.RegardFor(brannagh, game.Player) > before);
    }
}
