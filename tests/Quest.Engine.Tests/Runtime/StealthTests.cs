using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class StealthTests
{
    private static readonly Cause Test = Cause.Of("test");

    private static GameSession NewGame()
    {
        var game = Sample.NewGame();
        game.Begin();
        return game;
    }

    private static List<Entity> Folk(GameSession game) =>
        [.. game.World.Entities.Where(e => e.Kind == EntityKind.Npc && !e.Flag(Props.Dead)).OrderBy(e => e.Id.Value)];

    /// <summary>Brings someone to stand beside the player, awake.</summary>
    private static Entity Beside(GameSession game, Entity npc)
    {
        game.Ledger.SetPosition(npc.Id, game.Player.Position, Test);
        game.Ledger.SetFlag(npc.Id, PeopleService.Asleep, false, Test);
        return npc;
    }

    /// <summary>Sends everyone else away, so nobody but those brought back can see.</summary>
    private static void Clear(GameSession game)
    {
        var far = game.Player.Position!.Value.Offset(200, 200, 0);
        foreach (var npc in Folk(game))
        {
            game.Ledger.SetPosition(npc.Id, far, Test);
        }
    }

    private static string Lower(Entity npc) => npc.Name.ToLowerInvariant();

    [Fact]
    public void Sneaking_is_harder_to_notice_and_darkness_helps_but_a_lamp_gives_you_away()
    {
        var game = NewGame();
        var open = game.Stealth.Concealment(game.Player);

        game.Submit("sneak");
        var sneaking = game.Stealth.Concealment(game.Player);
        Assert.True(sneaking > open);

        var lamp = game.Items.Spawn(Id.Of("base", "lamp"), Test, game.Player.Id);
        game.Ledger.SetFlag(lamp.Id, Props.Lit, true, Test);
        Assert.True(game.Stealth.Concealment(game.Player) < sneaking);

        Assert.Contains("You straighten up", game.Submit("stop sneaking").Text, StringComparison.Ordinal);
        Assert.False(game.Stealth.IsSneaking(game.Player));
    }

    [Fact]
    public void An_unseen_blow_lands_hard_and_unaware_foes_do_not_strike()
    {
        var game = NewGame();
        var wolf = game.People.SpawnCreature(Id.Parse("brackenford:wolf"), game.Player.Position!.Value, Test);
        game.Ledger.SetBase(wolf.Id, CoreStats.Health, 100, Test);
        game.Ledger.Adjust(game.Player.Id, Id.Of("base", "agility"), 20, Test);
        game.Ledger.GainXp(game.Player.Id, Id.Of("base", "sneaking"), Quest.Engine.Skills.SkillMath.XpForLevel(40), Test);
        game.Submit("sneak");
        var health = game.Stats.Value(game.Player.Id, CoreStats.Health);

        game.Submit("wait");
        Assert.Equal(health, game.Stats.Value(game.Player.Id, CoreStats.Health));

        var text = game.Submit("hit wolf").Text;
        Assert.Contains("never sees you coming", text, StringComparison.Ordinal);
        Assert.True(wolf.Flag(Stealth.Aware));
    }

    [Fact]
    public void Picking_a_lock_needs_picks_and_opens_it_without_the_key()
    {
        var game = NewGame();
        game.Play("go to the mill", "s");
        var door = game.Doors.All.Single();
        game.Doors.Set(door, open: false, locked: true, Test);
        Assert.Contains("You'd need lockpicks", game.Submit("pick the lock on the door").Text, StringComparison.Ordinal);

        game.Items.Spawn(Id.Of("base", "lockpicks"), Test, game.Player.Id);
        game.Ledger.Adjust(game.Player.Id, Id.Of("base", "dexterity"), 20, Test);
        var text = game.Submit("pick the lock on the door").Text;

        Assert.Contains("gives with a click", text, StringComparison.Ordinal);
        Assert.False(game.Doors.IsLocked(door));
        Assert.True(game.Player.Skills.ContainsKey(Id.Of("base", "lockpicking")));
    }

    [Fact]
    public void A_clean_pickpocket_takes_the_thing_and_marks_it_stolen()
    {
        var game = NewGame();
        Clear(game);
        var mark = Beside(game, Folk(game)[0]);
        var purse = game.Items.Spawn(Id.Of("base", "knife"), Test, mark.Id);
        game.Ledger.Adjust(game.Player.Id, Id.Of("base", "dexterity"), 20, Test);

        var text = game.Submit($"steal knife from {Lower(mark)}").Text;

        Assert.Contains("without their noticing", text, StringComparison.Ordinal);
        Assert.True(game.Items.IsCarriedBy(purse, game.Player));
        Assert.NotNull(purse.Property(Stealth.Stolen));
        Assert.Equal(0, game.Stealth.BountyOf(game.Player));
    }

    [Fact]
    public void A_clumsy_thief_is_caught_and_a_bounty_goes_on_their_head()
    {
        var game = NewGame();
        Clear(game);
        var mark = Beside(game, Folk(game)[0]);
        game.Items.Spawn(Id.Of("base", "knife"), Test, mark.Id);
        game.Ledger.Adjust(game.Player.Id, Id.Of("base", "dexterity"), -20, Test);
        game.Ledger.Adjust(mark.Id, Id.Of("base", "wisdom"), 20, Test);

        var text = game.Submit($"steal knife from {Lower(mark)}").Text;

        Assert.Contains("Thief!", text, StringComparison.Ordinal);
        Assert.True(game.Stealth.BountyOf(game.Player) > 0);
        Assert.True(game.Gossip.Knows(mark, "theft", mark));
    }

    [Fact]
    public void Taking_from_someone_elses_chest_in_front_of_them_is_theft()
    {
        var game = NewGame();
        Clear(game);
        var owner = Beside(game, Folk(game)[0]);
        var chest = game.Items.Spawn(Id.Of("base", "chest"), Test, position: game.Player.Position);
        game.Ledger.SetProperty(chest.Id, Stealth.Owner, owner.Id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), Test);
        game.Ledger.SetFlag(chest.Id, Props.Open, true, Test);
        game.Items.Spawn(Id.Of("base", "lamp"), Test, chest.Id);

        var text = game.Submit("take lamp from chest").Text;

        Assert.Contains("That's mine! Thief!", text, StringComparison.Ordinal);
        Assert.True(game.Stealth.BountyOf(game.Player) >= 70);
    }

    [Fact]
    public void A_guard_arrests_a_wanted_player_who_can_pay_or_go_quietly()
    {
        var game = NewGame();
        Clear(game);
        var guard = Beside(game, Folk(game)[1]);
        game.Ledger.SetProperty(guard.Id, PeopleService.OccupationProp, "base:guard", Test);
        game.Ledger.SetProperty(game.Player.Id, Stealth.Bounty, "30", Test);
        var knife = game.Items.Spawn(Id.Of("base", "knife"), Test, game.Player.Id);
        game.Stealth.MarkStolen(knife, Folk(game)[0], Test);

        var text = game.Submit("wait").Text;
        Assert.Contains("You're wanted", text, StringComparison.Ordinal);

        game.Purse.Give(game.Player, 50, Test);
        var paid = game.Submit("pay fine").Text;
        Assert.Contains("That's an end of it", paid, StringComparison.Ordinal);
        Assert.Contains("a knife back", paid, StringComparison.Ordinal);
        Assert.Equal(0, game.Stealth.BountyOf(game.Player));
        Assert.False(game.Items.IsCarriedBy(knife, game.Player));
        Assert.Equal(20, game.Purse.Total(game.Player));
    }

    [Fact]
    public void Ignoring_the_guard_is_resisting_arrest()
    {
        var game = NewGame();
        Clear(game);
        var guard = Beside(game, Folk(game)[1]);
        game.Ledger.SetProperty(guard.Id, PeopleService.OccupationProp, "base:guard", Test);
        game.Ledger.SetProperty(game.Player.Id, Stealth.Bounty, "30", Test);
        game.Submit("wait");

        var text = game.Submit("wait").Text;

        Assert.Contains("Resisting, are we?", text, StringComparison.Ordinal);
        Assert.True(guard.Flag(Props.Hostile));
        Assert.Equal(50, game.Stealth.BountyOf(game.Player));
    }

    [Fact]
    public void Going_quietly_costs_days_not_coin()
    {
        var game = NewGame();
        Clear(game);
        var guard = Beside(game, Folk(game)[1]);
        game.Ledger.SetProperty(guard.Id, PeopleService.OccupationProp, "base:guard", Test);
        game.Ledger.SetProperty(game.Player.Id, Stealth.Bounty, "120", Test);
        game.Submit("wait");
        var day = game.Clock.Now.Day;

        var text = game.Submit("submit").Text;

        Assert.Contains("lock-up", text, StringComparison.Ordinal);
        Assert.Equal(day + 3, game.Clock.Now.Day);
        Assert.Equal(0, game.Stealth.BountyOf(game.Player));
    }

    [Fact]
    public void Attacking_a_peaceable_person_in_front_of_others_is_assault()
    {
        var game = NewGame();
        Clear(game);
        var victim = Beside(game, Folk(game)[0]);
        Beside(game, Folk(game)[1]);

        game.Submit($"hit {Lower(victim)}");

        Assert.True(victim.Flag(Stealth.Provoked));
        Assert.True(game.Stealth.BountyOf(game.Player) >= Stealth.Fines["assault"]);
    }
}
