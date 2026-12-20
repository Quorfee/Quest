using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

/// <summary>The story bends, it never breaks: remove whoever the quest needs and it still ends.</summary>
public class QuestGraphTests
{
    private static readonly Cause Test = Cause.Of("test");

    private static GameSession Begun()
    {
        var game = Sample.NewGame();
        game.Begin();
        return game;
    }

    private static Entity Npc(GameSession game, string name) => game.World.Entities.Single(e => e.Name == name);

    private static void Kill(GameSession game, string name) => game.Ledger.SetFlag(Npc(game, name).Id, Props.Dead, true, Test);

    private static void Hear(GameSession game) => game.Ledger.SetFact(new FactKey(Id.Of("brackenford", "heard-of-brooch"), game.Player.Id), "true", Test);

    private static void TakeBrooch(GameSession game)
    {
        var brooch = game.Items.Spawn(Id.Of("brackenford", "brooch"), Test);
        game.Ledger.Move(brooch.Id, game.Player.Id, Test);
    }

    private static string GiveBroochTo(GameSession game, string name)
    {
        TakeBrooch(game);
        var npc = Npc(game, name);
        game.Ledger.SetPosition(game.Player.Id, npc.Position!.Value, Test);
        game.Items.Spawn(Id.Of("base", "lamp"), Test, game.Player.Id);
        game.Submit("look");
        return game.Submit($"give brooch to {name.ToLowerInvariant()}").Text;
    }

    [Fact]
    public void The_journal_follows_the_quest()
    {
        var game = Begun();
        Assert.Contains("Your journal is empty", game.Submit("journal").Text, StringComparison.Ordinal);

        Hear(game);
        game.Submit("wait");

        Assert.Contains("The Silver Brooch: Find the silver brooch lost in the cave under Crow Hill, and bring it back to Brannagh.", game.Submit("journal").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Returning_the_brooch_to_the_owner_ends_the_story_as_written()
    {
        var game = Begun();
        Hear(game);
        game.Submit("wait");

        var text = GiveBroochTo(game, "Brannagh");

        Assert.True(game.Over);
        Assert.Contains("Brannagh turns the brooch over in her hands", text, StringComparison.Ordinal);
        Assert.Contains("(done): You brought the silver brooch home to Brannagh.", game.Submit("journal").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void If_the_owner_dies_the_brooch_goes_to_her_kin_and_the_narrator_says_so()
    {
        var game = Begun();
        Hear(game);
        game.Submit("wait");

        Kill(game, "Brannagh");
        Assert.Contains("Brannagh is gone. If the brooch is to go home now, it should go to Oswy.", game.Submit("wait").Text, StringComparison.Ordinal);
        Assert.Contains("bring it back to Oswy", game.Submit("journal").Text, StringComparison.Ordinal);

        Assert.DoesNotContain("story is complete", GiveBroochTo(game, "Tamsin"), StringComparison.Ordinal);
        Assert.False(game.Over);
        var text = GiveBroochTo(game, "Oswy");

        Assert.True(game.Over);
        Assert.Contains("She'd have wanted it kept in the family", text, StringComparison.Ordinal);
        Assert.Equal(30, game.Score);
    }

    [Fact]
    public void With_nobody_left_to_tell_you_the_brooch_can_still_be_found_and_taken_home()
    {
        var game = Begun();
        Kill(game, "Brannagh");
        Kill(game, "Oswy");
        game.Submit("wait");

        TakeBrooch(game);
        Assert.Contains("brooch", game.Submit("wait").Text, StringComparison.Ordinal);

        var heir = QuestSystem.Holder(game, game.Content.Quests[Id.Of("brackenford", "brooch")], "owner");
        Assert.NotNull(heir);
        Assert.False(heir.Flag(Props.Dead));
        GiveBroochTo(game, heir.Name);

        Assert.True(game.Over);
    }

    [Theory]
    [InlineData("Brannagh")]
    [InlineData("Oswy")]
    [InlineData("Tamsin")]
    public void Removing_anyone_still_lets_the_story_reach_an_ending(string name)
    {
        var game = Begun();
        Kill(game, name);
        game.Submit("wait");
        Hear(game);
        game.Submit("wait");

        var owner = QuestSystem.Holder(game, game.Content.Quests[Id.Of("brackenford", "brooch")], "owner")!;
        GiveBroochTo(game, owner.Name);

        Assert.True(game.Over);
    }

    [Fact]
    public void A_stalled_stage_runs_its_fallback_once()
    {
        var game = Begun();
        Hear(game);
        game.Submit("wait");

        game.Clock.Advance(TimeSpan.FromDays(2));
        var nudge = game.Submit("wait").Text;
        var again = game.Submit("wait").Text;

        Assert.Contains("the cave on the south face of Crow Hill", nudge, StringComparison.Ordinal);
        Assert.DoesNotContain("south face", again, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("2 days", 48)]
    [InlineData("6 hours", 6)]
    [InlineData("90 minutes", 1.5)]
    public void Fallback_times_are_written_plainly(string text, double hours) =>
        Assert.Equal(TimeSpan.FromHours(hours), QuestSystem.Span(text));
}
