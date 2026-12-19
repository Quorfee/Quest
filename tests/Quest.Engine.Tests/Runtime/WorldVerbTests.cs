using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Runtime;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class WorldVerbTests
{
    [Fact]
    public void Digging_down_moves_you_into_the_hole_and_keeps_the_spoil()
    {
        var game = Sample.NewGame();
        game.Begin();
        var before = game.Player.Position!.Value;

        var text = game.Submit("dig down").Text;

        Assert.Contains("You keep some ", text, StringComparison.Ordinal);
        Assert.Equal(before.Z - 1, game.Player.Position!.Value.Z);
        Assert.True(game.Blocks.IsOpen(before.Below));
        Assert.NotEmpty(game.Items.Contents(game.Player));
    }

    [Fact]
    public void Stone_needs_a_pick()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Play("go to crow hill", "n", "n");

        var text = game.Submit("dig north").Text;

        Assert.Contains("You'd need a pick", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Building_uses_up_the_blocks_you_carry()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Play("dig down");

        var text = game.Submit("build a wall up").Text;
        Assert.Contains("Which way", text, StringComparison.Ordinal);

        game.Submit("build wall south");
        Assert.DoesNotContain(game.Items.Contents(game.Player), i => i.Template == Id.Of("base", "earth"));
    }

    [Fact]
    public void Felling_a_tree_gives_logs_and_leaves_a_stump_of_nothing()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Play("go to the mill", "take axe", "go to hollin wood");

        var text = game.Submit("chop tree").Text;

        Assert.Contains("comes down with a crash", text, StringComparison.Ordinal);
        Assert.Contains(game.Items.Contents(game.Player), i => i.Template == Id.Of("base", "log"));
    }

    [Fact]
    public void Gathering_is_limited_each_day()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Submit("go to the fields");

        var results = Enumerable.Range(0, 6).Select(_ => game.Submit("gather straw").Text).ToList();

        Assert.Contains("You gather some straw", results[0], StringComparison.Ordinal);
        Assert.Contains("another day", results[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void Making_follows_a_recipe_and_says_what_is_missing()
    {
        var game = Sample.NewGame();
        game.Begin();

        Assert.Contains("you'd need a stick and some straw", game.Submit("make torch").Text, StringComparison.Ordinal);

        game.Play("go to the fields", "gather straw", "go to hollin wood", "gather sticks");
        var text = game.Submit("make a torch").Text;

        Assert.Contains("You make a torch", text, StringComparison.Ordinal);
        Assert.Contains(game.Items.Contents(game.Player), i => i.Template == Id.Of("base", "torch"));
    }

    [Fact]
    public void Variants_answer_to_their_group_noun()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Items.Spawn(Id.Of("base", "bread"), Cause.Of("test"), game.Player.Id);

        var text = game.Submit("eat food").Text;

        Assert.Contains("bread", text, StringComparison.Ordinal);
        Assert.DoesNotContain(game.Items.Contents(game.Player), i => i.Template == Id.Of("base", "bread"));
    }
}
