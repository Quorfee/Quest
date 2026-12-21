using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class EquipmentTests
{
    private static readonly Cause Test = Cause.Of("test");
    private static readonly Id Agility = Id.Of("base", "agility");
    private static readonly Id Warmth = Id.Of("base", "warmth");

    private static GameSession NewGame()
    {
        var game = Sample.NewGame();
        game.Begin();
        return game;
    }

    private static Entity Give(GameSession game, string item) =>
        game.Items.Spawn(Id.Of("base", item), Test, game.Player.Id);

    [Fact]
    public void Armour_worn_in_different_slots_adds_up_and_is_listed()
    {
        var game = NewGame();
        Give(game, "leather-cap");
        Give(game, "mail-shirt");

        game.Play("wear cap", "wear mail");
        var text = game.Submit("equipment").Text;

        Assert.Contains("a leather cap (head) and a mail shirt (body)", text, StringComparison.Ordinal);
        Assert.Contains("turns about 30%", text, StringComparison.Ordinal);
        Assert.InRange(game.Equipment.Protection(game.Player), 0.32, 0.34);
    }

    [Fact]
    public void One_thing_per_slot()
    {
        var game = NewGame();
        Give(game, "jerkin");
        Give(game, "mail-shirt");
        game.Submit("wear jerkin");

        Assert.Contains("already wearing the leather jerkin there", game.Submit("wear mail").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Armour_turns_part_of_a_blow_and_wears_as_it_does()
    {
        var game = NewGame();
        var mail = Give(game, "mail-shirt");
        game.Submit("wear mail");
        var durability = game.Stats.Value(mail.Id, CoreStats.Durability);

        var (through, _) = game.Equipment.Absorb(game.Player, 20, Test);

        Assert.Equal(14, through);
        Assert.True(game.Stats.Value(mail.Id, CoreStats.Durability) < durability);
        Assert.True(game.Player.Skills.ContainsKey(Id.Of("base", "armour")));
    }

    [Fact]
    public void Wielding_puts_away_what_was_held_and_two_handed_weapons_need_both_hands()
    {
        var game = NewGame();
        Give(game, "sword");
        Give(game, "spear");
        var shield = Give(game, "shield");
        game.Play("wield sword", "wear shield");

        var text = game.Submit("wield spear").Text;

        Assert.Contains("You put away the iron sword and take the spear in hand.", text, StringComparison.Ordinal);
        Assert.False(shield.Flag(Props.Worn));
        Assert.Contains("You need both hands for the spear.", game.Submit("wear shield").Text, StringComparison.Ordinal);
        Assert.Contains("You put away the spear.", game.Submit("sheathe").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_weapon_named_you_fight_with_what_you_wield_or_your_best()
    {
        var game = NewGame();
        var knife = Give(game, "knife");
        var sword = Give(game, "sword");

        Assert.Equal(sword, game.Equipment.Weapon(game.Player));
        game.Submit("wield knife");
        Assert.Equal(knife, game.Equipment.Weapon(game.Player));
    }

    [Fact]
    public void Enchanting_strengthens_a_property_the_thing_already_has_and_uses_up_the_stone()
    {
        var game = NewGame();
        var knife = Give(game, "knife");
        var garnet = Give(game, "garnet");
        var sharpness = game.Stats.Value(knife.Id, Id.Of("base", "sharpness"));

        var text = game.Submit("enchant knife with garnet").Text;

        Assert.Contains("crumbles to grey grit", text, StringComparison.Ordinal);
        Assert.Contains("The knife is keen now.", text, StringComparison.Ordinal);
        Assert.Equal(sharpness + 10, game.Stats.Value(knife.Id, Id.Of("base", "sharpness")));
        Assert.Null(game.World.Find(garnet.Id));
        Assert.Contains("It is enchanted: keen.", game.Submit("examine knife").Text, StringComparison.Ordinal);
        Give(game, "garnet");
        Assert.Contains("already holds an enchantment", game.Submit("enchant knife with garnet").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Magic_never_makes_a_property_from_nothing()
    {
        var game = NewGame();
        Give(game, "club");
        Give(game, "garnet");

        Assert.Contains("has no sharpness to strengthen", game.Submit("enchant club with garnet").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_enchanted_ring_gives_its_wearer_agility_only_while_it_is_worn()
    {
        var game = NewGame();
        var ring = Give(game, "ring");
        Give(game, "moonstone");
        var agility = game.Stats.Value(game.Player.Id, Agility);

        game.Submit("enchant ring with moonstone");
        game.Submit("wear ring");
        Assert.Equal(agility + 1, game.Stats.Value(game.Player.Id, Agility));

        // Worn bonuses survive the ledger's snapshots, so taking the ring off still removes them.
        game.Ledger.Compact();
        game.Submit("drop ring");
        Assert.Equal(agility, game.Stats.Value(game.Player.Id, Agility));
        Assert.False(ring.Flag(Props.Worn));
    }

    [Fact]
    public void Dropping_a_worn_cloak_takes_its_warmth_with_it()
    {
        var game = NewGame();
        Give(game, "cloak");
        game.Ledger.Adjust(game.Player.Id, Warmth, -50, Test);
        var cold = game.Stats.Value(game.Player.Id, Warmth);

        game.Submit("wear cloak");
        Assert.Equal(cold + 15, game.Stats.Value(game.Player.Id, Warmth), 1);
        game.Submit("drop cloak");

        Assert.Equal(cold, game.Stats.Value(game.Player.Id, Warmth), 1);
    }

    [Fact]
    public void Metal_is_mended_with_smithing()
    {
        var game = NewGame();
        var sword = Give(game, "sword");
        Give(game, "iron-bar");
        game.Items.Wear(sword, 200, Test);

        Assert.Contains("You mend the iron sword", game.Submit("repair sword").Text, StringComparison.Ordinal);
        Assert.True(game.Player.Skills.ContainsKey(Id.Of("base", "smithing")));
    }
}
