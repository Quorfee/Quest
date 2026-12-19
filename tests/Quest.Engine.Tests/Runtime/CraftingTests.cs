using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class CraftingTests
{
    private static readonly Cause Test = Cause.Of("test");

    private static GameSession NewGame()
    {
        var game = Sample.NewGame();
        game.Begin();
        return game;
    }

    private static void Give(GameSession game, string item, int count = 1)
    {
        for (var i = 0; i < count; i++)
        {
            game.Items.Spawn(Id.Parse(item.Contains(':') ? item : "base:" + item), Test, game.Player.Id);
        }
    }

    [Fact]
    public void Hidden_recipes_stay_unknown_until_a_smith_teaches_them()
    {
        var game = NewGame();
        Assert.DoesNotContain("; knife (", game.Submit("recipes").Text, StringComparison.Ordinal);
        Assert.Contains("don't know how to make", game.Submit("make iron-knife").Text, StringComparison.Ordinal);

        var heard = game.Play("go to the smithy", "ask tamsin about smithing");

        var text = game.Submit("recipes").Text;
        Assert.True(text.Contains("; knife (needs more skill)", StringComparison.Ordinal), heard + text);
        Assert.Contains("knife (needs more skill)", text, StringComparison.Ordinal);
        Assert.Contains("stone axe (needs", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Crafted_tools_inherit_weight_from_their_parts_and_quality_from_skill()
    {
        var game = NewGame();
        Give(game, "stick");
        Give(game, "stone");
        Give(game, "rope");

        var text = game.Submit("make stone axe").Text;

        Assert.Contains("You make a stone axe. It's rough, but it'll do.", text, StringComparison.Ordinal);
        var axe = game.Items.Contents(game.Player).Single(i => i.Template == Id.Parse("base:stone-axe"));
        Assert.Equal((0.1 + 3 + 1) * 0.4, game.Items.Weight(axe), 3);
        Assert.InRange(game.Stats.Value(axe.Id, CoreStats.Durability), 0.8 * 110, 0.8 * 130);
        Assert.Equal(1, game.Items.Condition(axe));
    }

    [Fact]
    public void Recipes_need_their_workstation_at_hand()
    {
        var game = NewGame();
        Give(game, "log");

        Assert.Contains("a fire to work at", game.Submit("make charcoal").Text, StringComparison.Ordinal);

        game.Items.Spawn(Id.Parse("base:forge"), Test, position: game.Player.Position);
        Assert.Contains("You make some charcoal.", game.Submit("make charcoal").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_smithy_is_a_forge_and_an_anvil()
    {
        var game = NewGame();
        Give(game, "log");
        game.Play("go to the smithy");

        Assert.Contains("You make some charcoal.", game.Submit("make charcoal").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Recipes_need_a_minimum_skill()
    {
        var game = NewGame();
        Give(game, "iron-ore", 2);
        Give(game, "charcoal", 2);
        game.Items.Spawn(Id.Parse("base:forge"), Test, position: game.Player.Position);

        Assert.Contains("beyond you for now", game.Submit("make iron bar").Text, StringComparison.Ordinal);

        game.Ledger.GainXp(game.Player.Id, Crafting.Skill, Quest.Engine.Skills.SkillMath.XpForLevel(5), Test);
        Assert.Contains("You make an iron bar.", game.Submit("make iron bar").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Better_tools_are_chosen_and_tiers_gate_what_a_tool_can_do()
    {
        var game = NewGame();
        Give(game, "stone-axe");
        Assert.Null(Crafting.Tool(game, game.Player, "axe", minTier: 2));
        Assert.NotNull(Crafting.Tool(game, game.Player, "axe", minTier: 1));

        Give(game, "hand-axe");
        Assert.Equal(Id.Parse("base:hand-axe"), Crafting.Tool(game, game.Player, "axe")!.Template);
    }

    [Fact]
    public void Sources_run_out_and_regrow_after_a_while()
    {
        var game = NewGame();
        game.Play("go to hollin wood");
        var gathered = 0;
        for (var day = 0; day < 4; day++)
        {
            for (var i = 0; i < 4; i++)
            {
                if (game.Submit("gather sticks").Text.Contains("You gather", StringComparison.Ordinal))
                {
                    gathered += 3;
                }
            }

            game.Ledger.Advance(TimeSpan.FromDays(1), Test);
        }

        Assert.Equal(18, gathered);

        game.Ledger.Advance(TimeSpan.FromDays(14), Test);
        Assert.Contains("You gather three sticks.", game.Submit("gather sticks").Text, StringComparison.Ordinal);
    }
}
