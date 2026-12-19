using Quest.Engine.Runtime;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

/// <summary>The Brackenford sample played through: the Milestone 1 vertical slice end to end.</summary>
public class SampleStoryTests
{
    [Fact]
    public void Every_verb_in_the_packs_has_a_handler()
    {
        var game = Sample.NewGame();

        Assert.Empty(game.MissingVerbHandlers);
    }

    [Fact]
    public void The_opening_names_the_story_and_where_you_are()
    {
        var game = Sample.NewGame();

        var text = game.Begin().Text;

        Assert.StartsWith("Brackenford", text, StringComparison.Ordinal);
        Assert.Contains("The West Road", text, StringComparison.Ordinal);
        Assert.Contains("Exits:", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_brooch_quest_can_be_won_for_full_marks()
    {
        var game = Sample.NewGame();
        game.Begin();

        game.Play("n", "take pick", "s", "e", "n", "ask brannagh about the brooch", "take lamp", "n", "take tinderbox", "s", "s");
        Assert.Equal(5, game.Score);

        game.Play("go to crow hill", "light lamp", "n", "n");
        Assert.Equal("brackenford:cave", game.CurrentPlace?.Key);
        for (var i = 0; i < 40 && game.Submit("hit wolf with pick").Text.Contains("strike", StringComparison.Ordinal) is var _ && !WolfDead(game); i++)
        {
        }

        Assert.True(WolfDead(game), "The wolf should fall within forty blows.");
        Assert.False(game.Over);

        game.Play("take brooch", "go to the taproom");
        Assert.Equal(15, game.Score);
        var ending = game.Submit("give brooch to brannagh").Text;

        Assert.Contains("The story is complete", ending, StringComparison.Ordinal);
        Assert.Equal(30, game.Score);
        Assert.Equal(30, game.MaxScore);
        Assert.True(game.Over);
        Assert.Contains("The story is over", game.Submit("look").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Undo_takes_back_the_last_turn()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Play("n", "take pick");

        game.Submit("undo");

        Assert.Contains("You can see a pick", game.Submit("look").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Again_repeats_the_last_command()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Submit("wait");
        var turns = game.Turns;

        game.Submit("again");

        Assert.Equal(turns + 1, game.Turns);
    }

    [Fact]
    public void The_same_seed_plays_the_same_way()
    {
        string[] lines = ["n", "take all", "s", "go to crow hill", "n", "n", "hit wolf", "hit wolf", "hit wolf"];

        var first = Sample.NewGame(seed: 7);
        var second = Sample.NewGame(seed: 7);

        Assert.Equal(first.Begin().Text + first.Play(lines), second.Begin().Text + second.Play(lines));
    }

    [Fact]
    public void Open_ground_south_of_the_road_is_a_way_into_the_village()
    {
        var game = Sample.NewGame();
        game.Begin();

        game.Submit("south");

        Assert.Equal("brackenford:village", game.CurrentPlace?.Key);
    }

    [Fact]
    public void The_wood_says_why_you_cannot_go_further_north()
    {
        var game = Sample.NewGame();
        game.Begin();

        var text = game.Submit("go to hollin wood").Text;

        Assert.Contains("To the north, north-east and east the land gives out into trackless wild.", text, StringComparison.Ordinal);
    }

    private static bool WolfDead(GameSession game) =>
        game.World.Entities.Any(e => e.Name == "grey wolf" && e.Flag(Props.Dead));
}
