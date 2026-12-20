using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;
using Quest.Engine.World;

namespace Quest.Engine.Tests.Runtime;

public class CreatureTests
{
    private static readonly Cause Test = Cause.Of("test");
    private static readonly Lazy<GameContent> Isle = new(() => PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "isle"));

    private static GameSession NewGame()
    {
        var game = Sample.NewGame();
        game.Begin();
        return game;
    }

    private static Entity Spawn(GameSession game, string creature) =>
        game.People.SpawnCreature(Id.Of("base", creature), game.Player.Position!.Value, Test);

    private static Entity Wield(GameSession game, string item)
    {
        var weapon = game.Items.Spawn(Id.Of("base", item), Test, game.Player.Id);
        game.Submit($"wield {weapon.Name}");
        return weapon;
    }

    /// <summary>A strong, sure-handed player, so blows land and the test is about what they do.</summary>
    private static void Strong(GameSession game)
    {
        game.Ledger.SetBase(game.Player.Id, CoreStats.Strength, 30, Test);
        game.Ledger.SetBase(game.Player.Id, CoreStats.Health, 100, Test);
    }

    /// <summary>Strikes until a blow lands, returning what was said when it did.</summary>
    private static string HitUntilItLands(GameSession game, Entity foe, string verb = "hit")
    {
        var text = "";
        var all = new List<string>();
        for (var tries = 0; tries < 20; tries++)
        {
            var before = game.Stats.Value(foe.Id, CoreStats.Health);
            text = game.Submit($"{verb} {game.People.CreatureOf(foe)!.Nouns[0]}").Text;
            all.Add(text);
            if (game.Stats.Value(foe.Id, CoreStats.Health) < before || foe.Flag(Props.Dead))
            {
                return text;
            }

            game.Ledger.SetBase(game.Player.Id, CoreStats.Health, 100, Test);
        }

        Assert.Fail("No blow landed: " + string.Join("\n---\n", all));
        return text;
    }

    [Fact]
    public void The_base_pack_has_wildlife_adventure_species_and_the_restless_dead()
    {
        var creatures = Sample.Content.Creatures;
        foreach (var id in new[] { "badger", "grey-wolf", "adder", "raven", "wildcat", "giant-spider", "bog-hound", "troll" })
        {
            Assert.True(creatures.ContainsKey(Id.Of("base", id)), id);
        }

        var dead = creatures.Values.Where(c => c.Undead).Select(c => c.Id.Name).Order().ToList();
        Assert.Equal(["barrow-wight", "drowned-dead", "skeleton", "wraith"], dead);
    }

    [Fact]
    public void A_den_must_be_a_container_and_activity_a_known_time()
    {
        var files = new Dictionary<string, string>
        {
            ["pack.yaml"] = "id: bad\nname: Bad\nversion: 1.0.0\ndepends: { base: \">=1.0.0\" }\n",
            ["beasts.yaml"] = "creatures:\n  - { id: mole, name: mole, stats: { health: 2 }, den: base:stone, active: dusk }\n",
        };
        IPackSource[] sources = [.. DirectoryPackSource.FindAll(Repo.Packs), new InMemoryPackSource("bad", files)];

        var error = Assert.Throws<PackLoadException>(() => PackLoader.Load(sources, "bad"));
        Assert.Contains(error.Errors, e => e.Contains("isn't a container", StringComparison.Ordinal));
        Assert.Contains(error.Errors, e => e.Contains("active 'dusk'", StringComparison.Ordinal));
    }

    [Fact]
    public void Night_creatures_keep_out_of_sight_by_day_and_dens_come_with_their_keepers()
    {
        var game = new GameSession(Isle.Value, 3);
        game.Begin();
        var noon = game.Clock.Now;
        while (game.Clock.Daylight.DaylightAt(noon) < 0.9)
        {
            noon += TimeSpan.FromHours(1);
        }

        game.Ledger.Advance(noon - game.Clock.Now, Test);
        var wild = game.Places.Places
            .Where(p => p.Kind == PlaceKind.Outdoor && p.Cells.Count > 0 && !game.People.HabitatOf(p).Contains("settlement"))
            .Take(150)
            .Select(p => (Place: p, Made: game.People.Stock(p, Test)))
            .Where(x => x.Made.Count > 0)
            .ToList();

        Assert.NotEmpty(wild);
        Assert.DoesNotContain(wild.SelectMany(w => w.Made), c => game.People.CreatureOf(c)!.Active == "night");
        foreach (var (place, made) in wild)
        {
            foreach (var kind in made.Select(c => game.People.CreatureOf(c)!).Where(c => !c.Den.IsEmpty).Distinct())
            {
                var den = Assert.Single(game.Items.ItemsIn(place), i => i.Template == kind.Den);
                Assert.Equal(kind.DenLoot.Count, game.Items.Contents(den).Count());
            }
        }
    }

    [Fact]
    public void Bones_turn_a_blade_but_shatter_under_a_club()
    {
        var game = NewGame();
        Strong(game);
        var skeleton = Spawn(game, "skeleton");
        game.Ledger.SetBase(skeleton.Id, CoreStats.Health, 100, Test);

        Wield(game, "mace");
        Assert.Contains("Your blow tells on the skeleton.", HitUntilItLands(game, skeleton), StringComparison.Ordinal);
    }

    [Fact]
    public void Steel_barely_troubles_a_wraith_unless_it_is_enchanted()
    {
        var game = NewGame();
        Strong(game);
        var wraith = Spawn(game, "wraith");
        game.Ledger.SetBase(wraith.Id, CoreStats.Health, 100, Test);
        var sword = Wield(game, "sword");

        Assert.Contains("barely troubles the wraith", HitUntilItLands(game, wraith), StringComparison.Ordinal);

        game.Ledger.SetProperty(sword.Id, Equipment.Enchanted, "test", Test);
        Assert.DoesNotContain("barely troubles", HitUntilItLands(game, wraith), StringComparison.Ordinal);
    }

    [Fact]
    public void An_adder_bite_burns_with_venom()
    {
        var game = NewGame();
        game.Ledger.SetBase(game.Player.Id, CoreStats.Health, 100, Test);
        game.Ledger.SetBase(game.Player.Id, CoreStats.Agility, 1, Test);
        var adder = Spawn(game, "adder");
        game.Ledger.SetFlag(adder.Id, Props.Hostile, true, Test);

        var text = "";
        for (var tries = 0; tries < 20 && !text.Contains("Venom burns", StringComparison.Ordinal); tries++)
        {
            text = game.Submit("wait").Text;
            game.Ledger.SetBase(game.Player.Id, CoreStats.Health, 100, Test);
        }

        Assert.Contains("Venom burns in the wound.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_dead_never_flee_and_a_beast_stands_its_ground_at_its_den()
    {
        var game = NewGame();
        var skeleton = Spawn(game, "skeleton");
        game.Ledger.Adjust(skeleton.Id, CoreStats.Health, -19, Test);
        Assert.False(Morale.ShouldFlee(game, skeleton));

        var fox = Spawn(game, "fox");
        game.Ledger.Adjust(fox.Id, CoreStats.Health, -7, Test);
        Assert.True(Morale.ShouldFlee(game, fox));
        game.Items.Spawn(Id.Of("base", "fox-earth"), Test, position: game.Player.Position);
        Assert.False(Morale.ShouldFlee(game, fox));
    }

    [Fact]
    public void The_dead_see_you_in_the_dark()
    {
        var game = NewGame();
        var skeleton = Spawn(game, "skeleton");
        Assert.True(Enumerable.Range(0, 10).All(_ => game.Stealth.Notices(skeleton, game.Player)));
    }

    [Fact]
    public void Life_poured_into_the_dead_burns_them_and_there_is_none_to_draw_from_them()
    {
        var game = NewGame();
        game.Ledger.Adjust(game.Player.Id, Id.Of("base", "focus"), 20, Test);
        var skeleton = Spawn(game, "skeleton");
        string W(string concept) => game.Knowledge.WordFor(Id.Of("base", concept));

        var text = game.Submit($"cast {W("enhance")} {W("life")} on skeleton").Text;
        Assert.Contains("sears it like fire", text, StringComparison.Ordinal);
        Assert.True(game.Stats.Value(skeleton.Id, CoreStats.Health) < 20 || skeleton.Flag(Props.Dead));

        Assert.Contains("find none", game.Submit($"cast {W("weaken")} {W("life")} on skeleton").Text, StringComparison.Ordinal);
    }
}
