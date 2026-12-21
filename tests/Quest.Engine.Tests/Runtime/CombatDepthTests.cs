using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class CombatDepthTests
{
    private static readonly Cause Test = Cause.Of("test");

    private static GameSession NewGame(string? combat = null)
    {
        var game = new GameSession(Sample.Content, 1, combat: combat);
        game.Begin();
        return game;
    }

    private static Entity Spawn(GameSession game, string creature) =>
        game.People.SpawnCreature(Id.Parse(creature), game.Player.Position!.Value, Test);

    private static Entity Give(GameSession game, string item) =>
        game.Items.Spawn(Id.Of("base", item), Test, game.Player.Id);

    private static Entity Foe(GameSession game)
    {
        var npc = game.World.Entities.First(e => e.Kind == EntityKind.Npc && !e.Flag(Props.Dead));
        game.Ledger.SetPosition(npc.Id, game.Player.Position, Test);
        game.Ledger.SetFlag(npc.Id, PeopleService.Asleep, false, Test);
        game.Ledger.SetFlag(npc.Id, Props.Hostile, true, Test);
        return npc;
    }

    [Fact]
    public void The_story_can_be_played_with_the_hit_parry_avoid_rules_and_the_choice_is_kept()
    {
        var game = NewGame("hit-parry-avoid");

        Assert.IsType<HitParryAvoidCombat>(CombatSystem.Handler(game));
        Assert.IsType<DiceRollCombat>(CombatSystem.Handler(NewGame()));
        Assert.Throws<ArgumentException>(() => new GameSession(Sample.Content, 1, combat: "fisticuffs"));
    }

    [Fact]
    public void With_the_dice_alone_there_is_no_parrying()
    {
        var game = NewGame();
        Spawn(game, "brackenford:wolf");

        Assert.Contains("settled by the dice", game.Submit("parry").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Parrying_needs_a_weapon_or_shield_and_turns_blows_aside()
    {
        var game = NewGame("hit-parry-avoid");
        Spawn(game, "brackenford:wolf");
        Assert.Contains("You'd need a weapon in hand", game.Submit("parry").Text, StringComparison.Ordinal);

        Give(game, "sword");
        game.Submit("wield sword");
        game.Ledger.Adjust(game.Player.Id, Id.Of("base", "strength"), 20, Test);
        var turned = 0;
        for (var i = 0; i < 12 && !game.Over; i++)
        {
            game.Ledger.SetBase(game.Player.Id, CoreStats.Health, 100, Test);
            var text = game.Submit("parry").Text;
            turned += text.Contains("You turn the grey wolf's attack aside with the iron sword.", StringComparison.Ordinal) ? 1 : 0;
        }

        Assert.True(turned > 0);
        Assert.Null(game.Player.Property(CombatSystem.Stance));
    }

    [Fact]
    public void Avoiding_leaps_clear_of_blows()
    {
        var game = NewGame("hit-parry-avoid");
        Spawn(game, "brackenford:wolf");
        game.Ledger.Adjust(game.Player.Id, Id.Of("base", "agility"), 20, Test);
        var clear = 0;
        for (var i = 0; i < 12 && !game.Over; i++)
        {
            game.Ledger.SetBase(game.Player.Id, CoreStats.Health, 100, Test);
            clear += game.Submit("avoid").Text.Contains("You leap clear", StringComparison.Ordinal) ? 1 : 0;
        }

        Assert.True(clear > 0);
    }

    [Fact]
    public void Blunt_weapons_come_through_armour_better_than_edges()
    {
        var game = NewGame();
        Give(game, "mail-shirt");
        game.Submit("wear mail");

        var slash = game.Equipment.Absorb(game.Player, 30, Test, "slash").Damage;
        var blunt = game.Equipment.Absorb(game.Player, 30, Test, "blunt").Damage;

        Assert.True(blunt > slash);
    }

    [Fact]
    public void Timid_creatures_run_when_attacked()
    {
        var game = NewGame();
        var rabbit = Spawn(game, "base:rabbit");
        game.Ledger.SetBase(rabbit.Id, CoreStats.Health, 90, Test);

        var text = game.Submit("hit rabbit").Text;

        Assert.Contains("The rabbit turns tail and flees", text, StringComparison.Ordinal);
        Assert.False(rabbit.Flag(Props.Hostile));
        Assert.NotEqual(game.CurrentPlace, game.PlaceOf(rabbit));
    }

    [Fact]
    public void Wary_creatures_fight_back_until_badly_hurt_and_then_run()
    {
        var game = NewGame();
        var boar = Spawn(game, "base:wild-boar");
        game.Ledger.SetFlag(boar.Id, Props.Hostile, true, Test);
        Assert.False(Morale.ShouldFlee(game, boar));

        game.Ledger.SetBase(boar.Id, CoreStats.Health, 6, Test);

        Assert.True(Morale.ShouldFlee(game, boar));
        Assert.Contains("turns tail and flees", game.Submit("wait").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_relentless_creature_never_runs()
    {
        var game = NewGame();
        var wolf = Spawn(game, "brackenford:wolf");

        game.Ledger.SetBase(wolf.Id, CoreStats.Health, 1, Test);

        Assert.False(Morale.ShouldFlee(game, wolf));
    }

    [Fact]
    public void Attack_one_of_a_pack_and_the_rest_turn_on_you()
    {
        var game = NewGame();
        var first = Spawn(game, "brackenford:wolf");
        var second = Spawn(game, "brackenford:wolf");
        game.Ledger.SetFlag(first.Id, Props.Hostile, false, Test);
        game.Ledger.SetFlag(second.Id, Props.Hostile, false, Test);

        game.Submit("hit first wolf");

        Assert.True(second.Flag(Props.Hostile) || first.Flag(Props.Hostile) && second.Flag(Props.Hostile));
    }

    [Fact]
    public void Fleeing_breaks_away_through_a_way_out()
    {
        var game = NewGame();
        Spawn(game, "brackenford:wolf");
        var here = game.CurrentPlace;
        game.Ledger.Adjust(game.Player.Id, Id.Of("base", "agility"), 20, Test);

        var text = game.Submit("flee").Text;

        Assert.Contains("You break away and run", text, StringComparison.Ordinal);
        Assert.NotEqual(here, game.CurrentPlace);
        Assert.Contains("nothing here to run from", game.Submit("flee").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Beaten_people_yield_and_can_be_spared_or_not()
    {
        var game = NewGame();
        var foe = Foe(game);
        game.Ledger.SetBase(foe.Id, CoreStats.Health, 21, Test);
        game.Ledger.Adjust(game.Player.Id, Id.Of("base", "dexterity"), 20, Test);
        game.Ledger.Adjust(game.Player.Id, Id.Of("base", "strength"), 2, Test);

        string text;
        var tries = 0;
        do
        {
            text = game.Submit($"hit {foe.Name.ToLowerInvariant()}").Text;
        }
        while (!foe.Flag(Morale.Yielded) && !foe.Flag(Props.Dead) && ++tries < 20);

        Assert.True(foe.Flag(Morale.Yielded), text);
        Assert.Contains("I yield", text, StringComparison.Ordinal);
        Assert.False(foe.Flag(Props.Hostile));

        Assert.Contains("I won't forget this", game.Submit("spare").Text, StringComparison.Ordinal);
        Assert.True(game.Gossip.Knows(foe, "mercy", foe));
    }

    [Fact]
    public void Surrendering_to_people_costs_half_your_purse_but_beasts_do_not_understand()
    {
        var game = NewGame();
        var foe = Foe(game);
        game.Purse.Give(game.Player, 20, Test);

        var text = game.Submit("surrender").Text;

        Assert.Contains("for my trouble", text, StringComparison.Ordinal);
        Assert.False(foe.Flag(Props.Hostile));
        Assert.Equal(10, game.Purse.Total(game.Player));

        Spawn(game, "brackenford:wolf");
        Assert.Contains("doesn't know what surrender is", game.Submit("surrender").Text, StringComparison.Ordinal);
    }
}
