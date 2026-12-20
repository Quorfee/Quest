using Quest.Engine.Ledger;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class TalkMenuTests
{
    private static readonly Cause Test = Cause.Of("test");

    private static (GameSession Game, Entity Brannagh) InTheTaproom()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Play("e", "n");
        return (game, game.World.Entities.Single(e => e.Name == "Brannagh"));
    }

    [Fact]
    public void Talking_offers_a_numbered_menu_of_intents()
    {
        var (game, _) = InTheTaproom();

        var text = game.Submit("talk to brannagh").Text;

        Assert.Contains("1. “Can I have a drink?”", text, StringComparison.Ordinal);
        Assert.Contains("“Tell me what's been going on.”", text, StringComparison.Ordinal);
        Assert.Contains("“What can you tell me about the brooch?”", text, StringComparison.Ordinal);
        Assert.Contains("Something else...", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Choosing_a_number_says_that_option()
    {
        var (game, brannagh) = InTheTaproom();
        game.Submit("talk to brannagh");
        var options = game.Talk.Options(brannagh);
        var brooch = options.Select((o, i) => (o, i)).First(x => x.o.Command?.EndsWith("brooch", StringComparison.Ordinal) == true).i + 1;

        var text = game.Submit(brooch.ToString(System.Globalization.CultureInfo.InvariantCulture)).Text;

        Assert.Contains("silver brooch", text, StringComparison.Ordinal);
        Assert.Equal(5, game.Score);
    }

    [Fact]
    public void A_number_out_of_range_asks_again_and_something_else_explains_how_to_ask()
    {
        var (game, brannagh) = InTheTaproom();
        game.Submit("talk to brannagh");
        var count = game.Talk.Options(brannagh).Count;

        Assert.Contains("Choose a number", game.Submit("99").Text, StringComparison.Ordinal);
        Assert.Contains("ASK them ABOUT", game.Submit(count.ToString(System.Globalization.CultureInfo.InvariantCulture)).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_drink_is_paid_for_and_quenches_thirst()
    {
        var (game, _) = InTheTaproom();
        Assert.Contains("Come back when you've got 2 copper", game.Submit("ask brannagh about a drink").Text, StringComparison.Ordinal);

        game.Purse.Give(game.Player, 10, Test);
        game.Ledger.SetBase(game.Player.Id, CoreStats.Thirst, 60, Test);
        var text = game.Submit("ask brannagh about some ale").Text;

        Assert.Contains("You drink a mug of ale.", text, StringComparison.Ordinal);
        Assert.Equal(8, game.Purse.Total(game.Player));
        Assert.True(game.Stats.Value(game.Player.Id, CoreStats.Thirst) <= 25);
    }

    [Fact]
    public void Needs_show_in_the_menu()
    {
        var (game, brannagh) = InTheTaproom();
        game.Ledger.SetBase(game.Player.Id, CoreStats.Hunger, 70, Test);

        Assert.Contains(game.Talk.Options(brannagh), o => o.Intent == "food" && o.Why == "hungry");
    }

    [Fact]
    public void Each_option_writes_its_sentiment_to_the_ledger()
    {
        var (game, brannagh) = InTheTaproom();
        var start = game.People.RegardFor(brannagh, game.Player);

        game.Submit("compliment brannagh");
        var flattered = game.People.RegardFor(brannagh, game.Player);
        game.Submit("insult brannagh");
        var insulted = game.People.RegardFor(brannagh, game.Player);

        Assert.True(flattered > start);
        Assert.True(insulted < flattered - 10);
        Assert.True(game.Gossip.Knows(brannagh, "insult", brannagh));
    }

    [Fact]
    public void The_sceptical_are_not_moved_by_flattery()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Submit("n");
        var tamsin = game.World.Entities.Single(e => e.Name == "Tamsin");
        var start = game.People.RegardFor(tamsin, game.Player);

        var text = game.Submit("compliment tamsin").Text;

        Assert.Equal(start, game.People.RegardFor(tamsin, game.Player));
        Assert.Contains("Tamsin says", text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_old_guard_tells_of_the_knee_just_once_in_a_game()
    {
        var (game, brannagh) = InTheTaproom();
        game.Ledger.SetProperty(brannagh.Id, PeopleService.OccupationProp, "base:guard", Test);
        game.Ledger.SetProperty(brannagh.Id, PeopleService.AgeProp, "60", Test);

        var told = Enumerable.Range(0, 80).Count(_ => game.Submit("talk to brannagh").Text.Contains("back of my knee", StringComparison.Ordinal));

        Assert.Equal(1, told);
    }

    [Fact]
    public void The_talk_tiles_are_the_menu()
    {
        var (game, brannagh) = InTheTaproom();
        var key = game.Chips.Things().Single(c => c.Tags.Contains("person")).Key!;

        var tiles = game.Chips.Talk(key);

        Assert.Contains(tiles, t => t.Command == "compliment brannagh");
        Assert.Contains(tiles, t => t.Command == "ask brannagh about a drink");
    }
}
