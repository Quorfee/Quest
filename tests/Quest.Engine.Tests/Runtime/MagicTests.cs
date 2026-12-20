using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class MagicTests
{
    private static readonly Cause Test = Cause.Of("test");

    private static GameSession NewGame()
    {
        var game = Sample.NewGame();
        game.Begin();

        // A practised caster with a steady mind, so the working takes.
        game.Ledger.Adjust(game.Player.Id, Id.Of("base", "focus"), 20, Test);
        return game;
    }

    private static string W(GameSession game, string concept) => game.Knowledge.WordFor(Id.Of("base", concept));

    private static string Spell(GameSession game, params string[] concepts) => string.Join(' ', concepts.Select(c => W(game, c)));

    [Fact]
    public void Words_that_are_not_the_language_do_nothing_and_cost_nothing()
    {
        var game = NewGame();
        var fatigue = game.Stats.Value(game.Player.Id, CoreStats.Fatigue);

        Assert.Contains("no word of power", game.Submit("cast abracadabra").Text, StringComparison.Ordinal);
        Assert.Contains("needs a working", game.Submit($"cast {W(game, "heat")}").Text, StringComparison.Ordinal);
        Assert.Equal(fatigue, game.Stats.Value(game.Player.Id, CoreStats.Fatigue));
    }

    [Fact]
    public void Warming_yourself_draws_heat_from_the_surroundings_and_tires_you()
    {
        var game = NewGame();
        game.Ledger.Adjust(game.Player.Id, CoreStats.Warmth, -60, Test);
        var warmth = game.Stats.Value(game.Player.Id, CoreStats.Warmth);
        var fatigue = game.Stats.Value(game.Player.Id, CoreStats.Fatigue);

        var text = game.Submit($"cast {Spell(game, "enhance", "heat")} on me").Text;

        Assert.Contains("Warmth floods you.", text, StringComparison.Ordinal);
        Assert.Contains("Frost creeps across", text, StringComparison.Ordinal);
        Assert.True(game.Stats.Value(game.Player.Id, CoreStats.Warmth) > warmth);
        Assert.True(game.Stats.Value(game.Player.Id, CoreStats.Fatigue) > fatigue);
        Assert.Contains($"{W(game, "heat")} (heat)", game.Submit("journal").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Healing_takes_life_from_a_living_thing_with_one_cause_for_both()
    {
        var game = NewGame();
        game.Ledger.Adjust(game.Player.Id, CoreStats.Health, -50, Test);
        var rabbit = game.People.SpawnCreature(Id.Of("base", "rabbit"), game.Player.Position!.Value, Test);
        game.Ledger.SetBase(rabbit.Id, CoreStats.Health, 90, Test);
        var health = game.Stats.Value(game.Player.Id, CoreStats.Health);
        var before = game.Ledger.Sequence;

        var text = game.Submit($"cast {Spell(game, "enhance", "life")} on me").Text;

        Assert.Contains("Life surges into you.", text, StringComparison.Ordinal);
        Assert.Contains("The rabbit sickens", text, StringComparison.Ordinal);
        Assert.True(game.Stats.Value(game.Player.Id, CoreStats.Health) > health);
        Assert.True(game.Stats.Value(rabbit.Id, CoreStats.Health) < 90);
        var mine = rabbit.Stats.Modifiers.Last(m => m.Key.Stat == CoreStats.Health).Cause;
        var theirs = game.Player.Stats.Modifiers.Last(m => m.Key.Stat == CoreStats.Health).Cause;
        Assert.Same(mine, theirs);
    }

    [Fact]
    public void With_nothing_alive_nearby_healing_yourself_comes_to_nothing()
    {
        var game = NewGame();
        game.Ledger.Adjust(game.Player.Id, CoreStats.Health, -50, Test);
        var health = game.Stats.Value(game.Player.Id, CoreStats.Health);

        var text = game.Submit($"cast {Spell(game, "enhance", "life")} on me").Text;

        Assert.Contains("comes to nothing", text, StringComparison.Ordinal);
        Assert.Equal(health, game.Stats.Value(game.Player.Id, CoreStats.Health), 3);
    }

    [Fact]
    public void A_killing_spell_returns_the_life_to_the_caster()
    {
        var game = NewGame();
        game.Ledger.Adjust(game.Player.Id, CoreStats.Health, -50, Test);
        var wolf = game.People.SpawnCreature(Id.Parse("brackenford:wolf"), game.Player.Position!.Value, Test);
        var health = game.Stats.Value(game.Player.Id, CoreStats.Health);

        game.Submit($"cast {Spell(game, "weaken", "life", "much")} on wolf");

        Assert.True(game.Stats.Value(wolf.Id, CoreStats.Health) < 30);
        Assert.True(game.Stats.Value(game.Player.Id, CoreStats.Health) > health);
    }

    [Fact]
    public void Magic_strengthens_an_edge_a_blade_already_has_drawing_it_from_another()
    {
        var game = NewGame();
        var sword = game.Items.Spawn(Id.Of("base", "sword"), Test, game.Player.Id);
        var knife = game.Items.Spawn(Id.Of("base", "knife"), Test, game.Player.Id);
        var club = game.Items.Spawn(Id.Of("base", "club"), Test, game.Player.Id);
        var sharp = game.Stats.Value(sword.Id, Id.Of("base", "sharpness"));
        var knifeSharp = game.Stats.Value(knife.Id, Id.Of("base", "sharpness"));

        Assert.Contains("has no edge to work on", game.Submit($"cast {Spell(game, "enhance", "edge")} on club").Text, StringComparison.Ordinal);
        game.Submit($"cast {Spell(game, "enhance", "edge")} on sword");

        Assert.True(game.Stats.Value(sword.Id, Id.Of("base", "sharpness")) > sharp);
        Assert.True(game.Stats.Value(knife.Id, Id.Of("base", "sharpness")) < knifeSharp);
        Assert.NotNull(game.World.Find(club.Id));
    }

    [Fact]
    public void Greater_and_lasting_workings_cost_more()
    {
        var game = NewGame();
        var heat = game.Content.SpellConcepts[Id.Of("base", "heat")];
        var enhance = game.Content.SpellConcepts[Id.Of("base", "enhance")];
        var strengthen = game.Content.SpellConcepts[Id.Of("base", "strengthen")];
        var much = game.Content.SpellConcepts[Id.Of("base", "much")];

        var plain = game.Magic.Cost(game.Player, new Spell(enhance, heat, null));

        Assert.True(game.Magic.Cost(game.Player, new Spell(enhance, heat, much)) > plain);
        Assert.True(game.Magic.Cost(game.Player, new Spell(strengthen, heat, null)) > plain);
    }

    [Fact]
    public void Too_tired_to_cast()
    {
        var game = NewGame();
        game.Ledger.Adjust(game.Player.Id, CoreStats.Fatigue, 95, Test);

        Assert.Contains("too spent", game.Submit($"cast {Spell(game, "enhance", "heat")}").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Mimic_borrows_a_property_for_a_while_from_what_has_more()
    {
        var game = NewGame();
        var knife = game.Items.Spawn(Id.Of("base", "knife"), Test, game.Player.Id);
        var flint = game.Items.Spawn(Id.Of("base", "flint-knife"), Test, game.Player.Id);
        var before = game.Stats.Value(knife.Id, Id.Of("base", "sharpness"));

        var text = game.Submit($"cast {Spell(game, "mimic", "edge")} on knife from flint knife").Text;

        Assert.Contains("gleams keener", text, StringComparison.Ordinal);
        Assert.True(game.Stats.Value(knife.Id, Id.Of("base", "sharpness")) > before);
    }
}
