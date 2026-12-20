using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.Skills;
using Quest.Engine.State;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class SkillTreeTests
{
    private static readonly Cause Test = Cause.Of("test");
    private static readonly Id Melee = Id.Of("base", "melee");
    private static readonly Id Sneaking = Id.Of("base", "sneaking");

    private static GameSession NewGame()
    {
        var game = Sample.NewGame();
        game.Begin();
        return game;
    }

    private static void Train(GameSession game, Entity who, Id skill, int level) =>
        game.Ledger.GainXp(who.Id, skill, SkillMath.XpForLevel(level) - who.Skills.GetValueOrDefault(skill), Test);

    [Fact]
    public void Every_base_skill_sits_in_a_tree_and_perks_build_on_perks_that_exist()
    {
        var skills = BasePack.Content.Skills.Values.ToList();

        Assert.All(skills, s => Assert.NotEqual("general", s.Tree));
        Assert.Contains(skills, s => s.Id.Name == "sneaking" && s.Tree == "thief");
        Assert.Contains(skills, s => s.Id.Name == "spellcraft" && s.Tree == "mage");
        var perks = skills.SelectMany(s => s.Perks).Select(p => p.Id).ToHashSet();
        Assert.All(skills.SelectMany(s => s.Perks).SelectMany(p => p.Requires), r => Assert.Contains(r, perks));
    }

    [Fact]
    public void Five_levels_in_a_skill_earn_a_perk_to_choose()
    {
        var game = NewGame();
        Assert.Equal(0, game.Perks.Unspent(game.Player.Id));

        Train(game, game.Player, Melee, 10);

        Assert.Equal(2, game.Perks.Unspent(game.Player.Id));
        var available = game.Perks.Available(game.Player.Id).Select(x => x.Perk.Id.Name).ToList();
        Assert.Contains("brawler", available);
        Assert.Contains("sure-strike", available);
        Assert.DoesNotContain("heavy-blows", available);
    }

    [Fact]
    public void Learning_a_perk_spends_it_and_its_bonus_counts_from_then_on()
    {
        var game = NewGame();
        Train(game, game.Player, Melee, 10);

        var text = game.Submit("learn sure strike").Text;

        Assert.Contains("You have sure strike.", text, StringComparison.Ordinal);
        Assert.True(game.Perks.Has(game.Player.Id, Id.Of("base", "sure-strike")));
        Assert.Equal(1, game.Perks.Bonus(game.Player.Id, "melee-hit"));
        Assert.Equal(1, game.Perks.Unspent(game.Player.Id));

        game.Submit("undo");
        Assert.False(game.Perks.Has(game.Player.Id, Id.Of("base", "sure-strike")));
    }

    [Fact]
    public void Perks_further_up_a_tree_need_the_ones_before_them_and_the_attribute()
    {
        var game = NewGame();
        Train(game, game.Player, Melee, 20);

        Assert.Contains("builds on sure strike", game.Submit("learn heavy blows").Text, StringComparison.Ordinal);
        game.Submit("learn sure strike");
        Assert.Contains("needs Strength of at least 12", game.Submit("learn heavy blows").Text, StringComparison.Ordinal);

        game.Ledger.Adjust(game.Player.Id, Id.Of("base", "strength"), 2, Test);
        Assert.Contains("You have heavy blows.", game.Submit("learn heavy blows").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_perk_with_stats_changes_them_for_good()
    {
        var game = NewGame();
        var strength = game.Stats.Value(game.Player.Id, Id.Of("base", "strength"));
        Train(game, game.Player, Id.Of("base", "digging"), 5);

        game.Submit("learn stout arms");

        Assert.Equal(strength + 1, game.Stats.Value(game.Player.Id, Id.Of("base", "strength")));
    }

    [Fact]
    public void Without_levels_to_spend_the_player_is_told_how_perks_are_earned()
    {
        var game = NewGame();

        Assert.Contains("needs close combat 5", game.Submit("learn brawler").Text, StringComparison.Ordinal);
        Assert.Contains("no perk called", game.Submit("learn juggling").Text, StringComparison.Ordinal);
        Assert.Contains("Every five levels", game.Submit("perks").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Everyone_else_simply_has_the_perks_their_levels_reach()
    {
        var game = NewGame();
        var npc = game.World.Entities.First(e => e.Kind == EntityKind.Npc);
        Train(game, npc, Sneaking, 20);

        Assert.True(game.Perks.Has(npc.Id, Id.Of("base", "soft-step")));
        Assert.True(game.Perks.Has(npc.Id, Id.Of("base", "backstab")));
        Assert.Equal(2, game.Perks.Bonus(npc.Id, "sneak"));
    }

    [Fact]
    public void Skills_are_listed_by_tree_with_their_caps_and_improvements_are_announced()
    {
        var game = NewGame();
        Train(game, game.Player, Melee, 4);

        game.Skills.Practise(game.Player.Id, Melee, 100);
        var text = game.Submit("wait").Text;
        Assert.Contains("[Your close combat has improved to", text, StringComparison.Ordinal);
        Assert.Contains("PERKS", text, StringComparison.Ordinal);

        var skills = game.Submit("skills").Text;
        Assert.Contains("Warrior: close combat", skills, StringComparison.Ordinal);
        Assert.Contains("(of 70)", skills, StringComparison.Ordinal);
    }

    [Fact]
    public void Packs_are_told_when_a_perk_builds_on_one_that_does_not_exist()
    {
        var files = new Dictionary<string, string>
        {
            ["pack.yaml"] = "id: bad\nname: Bad\nversion: 1.0.0\ndepends: { base: \">=1.0.0\" }\n",
            ["skills.yaml"] = "skills:\n  - { id: juggling, name: juggling, perks: [{ id: three-balls, name: three balls, requires: [four-balls] }] }\n",
        };
        IPackSource[] sources = [.. DirectoryPackSource.FindAll(Repo.Packs), new InMemoryPackSource("bad", files)];

        var error = Assert.Throws<PackLoadException>(() => PackLoader.Load(sources, "bad"));

        Assert.Contains(error.Errors, e => e.Contains("requires perk 'bad:four-balls'", StringComparison.Ordinal));
    }
}
