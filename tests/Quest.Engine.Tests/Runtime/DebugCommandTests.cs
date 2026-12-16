using Quest.Engine.Runtime;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

/// <summary>The slash commands for testing and bug reports, answered only in debug mode.</summary>
public class DebugCommandTests
{
    private static GameSession DebugGame()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.DebugMode = true;
        return game;
    }

    [Fact]
    public void Slash_commands_are_refused_outside_debug_mode()
    {
        var game = Sample.NewGame();
        game.Begin();

        Assert.Contains("I beg your pardon?", game.Submit("/dump").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Dump_gives_markdown_with_the_recent_commands()
    {
        var game = DebugGame();
        game.Submit("look");

        var dump = game.Submit("/dump").Text;

        Assert.Contains("brackenford:road", dump, StringComparison.Ordinal);
        Assert.Contains("look", dump, StringComparison.Ordinal);
        Assert.Contains("```", dump, StringComparison.Ordinal);
    }

    [Fact]
    public void Goto_jumps_to_the_nearest_place_of_that_name()
    {
        var game = DebugGame();

        game.Submit("/goto mill");

        Assert.Equal("brackenford:mill", game.CurrentPlace?.Key);
    }

    [Fact]
    public void Goto_an_unknown_place_says_so()
    {
        var game = DebugGame();

        Assert.Contains("No place called", game.Submit("/goto atlantis").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Craft_gives_an_item_without_materials()
    {
        var game = DebugGame();

        game.Submit("/craft torch");

        Assert.Contains("torch", game.Submit("inventory").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Undo_returns_to_the_snapshot()
    {
        var game = DebugGame();
        game.Submit("/snapshot");
        game.Submit("/goto mill");
        Assert.Equal("brackenford:mill", game.CurrentPlace?.Key);

        game.Submit("/undo");

        Assert.Equal("brackenford:road", game.CurrentPlace?.Key);
    }

    [Fact]
    public void Undo_without_a_snapshot_says_so()
    {
        var game = DebugGame();

        Assert.Contains("no snapshot", game.Submit("/undo").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Returning_to_a_place_says_so()
    {
        var game = Sample.NewGame();
        game.Begin();

        game.Submit("n");
        var back = game.Submit("s").Text;

        Assert.Contains("You return to", back, StringComparison.Ordinal);
    }
}
