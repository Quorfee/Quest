using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class ItemModelTests
{
    private static readonly Cause Test = Cause.Of("test");

    private static (GameSession Game, Entity Item) Give(string item)
    {
        var game = Sample.NewGame();
        game.Begin();
        return (game, game.Items.Spawn(Id.Of("base", item), Test, game.Player.Id));
    }

    [Fact]
    public void Items_get_their_stats_with_a_little_variation_that_is_the_same_every_game()
    {
        var (game, knife) = Give("knife");
        var (again, sameKnife) = Give("knife");

        var durability = game.Stats.Value(knife.Id, CoreStats.Durability);
        Assert.InRange(durability, 180, 220);
        Assert.Equal(durability, again.Stats.Value(sameKnife.Id, CoreStats.Durability));
        Assert.InRange(game.Stats.Value(knife.Id, Id.Of("base", "sharpness")), 25, 35);
        Assert.Equal(1, game.Items.Condition(knife));
    }

    [Fact]
    public void Wear_shows_in_names_descriptions_and_performance()
    {
        var (game, knife) = Give("knife");
        var full = game.Stats.Value(knife.Id, CoreStats.Durability);
        game.Items.Wear(knife, full * 0.6 * (1 + (20 / 50.0)), Test);

        Assert.Equal("battered", game.Items.ConditionWord(knife));
        Assert.Equal("a battered knife", game.Items.Indefinite(knife));
        Assert.Contains("battered and won't last", game.Submit("examine knife").Text, StringComparison.Ordinal);
        Assert.True(game.Items.Performance(knife) < 1);
    }

    [Fact]
    public void Broken_tools_no_longer_count_and_repair_restores_them()
    {
        var (game, axe) = Give("hand-axe");
        Assert.True(game.Items.Wear(axe, 10_000, Test));
        Assert.True(game.Items.IsBroken(axe));
        Assert.Contains("You'd need an axe", game.Submit("chop tree").Text, StringComparison.Ordinal);

        Assert.Contains("you'd need some stone", game.Submit("repair axe").Text, StringComparison.Ordinal);
        game.Items.Spawn(Id.Of("base", "stone"), Test, game.Player.Id);
        game.Items.Spawn(Id.Of("base", "stone"), Test, game.Player.Id);
        game.Items.Spawn(Id.Of("base", "stone"), Test, game.Player.Id);
        var text = game.Play("repair axe", "repair axe", "repair axe");

        Assert.False(game.Items.IsBroken(axe));
        Assert.True(game.Items.Condition(axe) > 0.75);
        Assert.Contains("mend the hand axe", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Effect_ranges_grow_with_the_users_attribute_and_shrink_with_wear()
    {
        var (game, knife) = Give("knife");
        var player = game.Player;
        var fresh = Enumerable.Range(0, 200).Average(_ => game.Items.Effect(knife, player, "damage")!.Value);

        game.Ledger.SetBase(player.Id, CoreStats.Strength, 20, Test);
        var strong = Enumerable.Range(0, 200).Average(_ => game.Items.Effect(knife, player, "damage")!.Value);
        game.Items.Wear(knife, 10_000, Test);
        game.Items.Repair(knife, 20, Test);
        var worn = Enumerable.Range(0, 200).Average(_ => game.Items.Effect(knife, player, "damage")!.Value);

        Assert.True(strong > fresh + 2, $"strong {strong} vs fresh {fresh}");
        Assert.True(worn < strong * 0.75, $"worn {worn} vs strong {strong}");
        Assert.Null(game.Items.Effect(knife, player, "warmth"));
    }

    [Fact]
    public void Unique_items_exist_once()
    {
        var game = Sample.NewGame();
        game.Begin();
        var brooch = Id.Parse("brackenford:brooch");
        var first = game.Items.Spawn(brooch, Test, game.Player.Id);
        var second = game.Items.Spawn(brooch, Test, game.Player.Id);

        Assert.Equal(first.Id, second.Id);
        Assert.Single(game.World.Entities, e => e.Template == brooch);
    }
}
