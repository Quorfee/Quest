using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Tests.Support;
using Quest.Engine.World;

namespace Quest.Engine.Tests.Runtime;

public sealed class NpcGenerationTests : IDisposable
{
    private static readonly Lazy<GameContent> Isle = new(() => PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "isle"));
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "quest-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static GameSession NewIsle(int seed = 1, string? saves = null)
    {
        var game = new GameSession(Isle.Value, seed, saves);
        game.Begin();
        return game;
    }

    private static List<Entity> Folk(GameSession game) =>
        [.. game.World.Entities.Where(e => e.Kind == EntityKind.Npc).OrderBy(e => e.Id.Value)];

    [Fact]
    public void Authored_people_are_specific_or_quest_vital_by_their_roles()
    {
        var game = Sample.NewGame();
        var brannagh = game.World.Entities.Single(e => e.Name == "Brannagh");
        var oswy = game.World.Entities.Single(e => e.Name == "Oswy");

        Assert.Equal(PeopleService.Tiers.Vital, game.People.TierOf(brannagh));
        Assert.Equal(PeopleService.Tiers.Specific, game.People.TierOf(oswy));
        Assert.Equal(brannagh, game.People.RoleHolder("brooch-owner"));
    }

    [Fact]
    public void Everyone_has_an_age_within_their_species_lifespan_and_a_regard_for_the_player()
    {
        var game = NewIsle();
        foreach (var npc in Folk(game))
        {
            var species = game.People.SpeciesOf(npc)!;
            Assert.InRange(game.People.AgeOf(npc)!.Value, species.Adult, species.Lifespan);
            Assert.InRange(game.People.RegardFor(npc, game.Player), -100, 100);
        }
    }

    [Fact]
    public void Arriving_in_a_settlement_makes_its_households_one_to_a_house()
    {
        var game = NewIsle();
        var town = game.Overland.SettlementAt(game.Player.Position!.Value)!;
        var folk = Folk(game);
        var houses = game.Overland.Island!.HousesOf(town);

        Assert.NotEmpty(folk);
        Assert.Contains(town.Name, game.People.Populated);
        Assert.All(folk, npc =>
        {
            Assert.Equal(PeopleService.Tiers.Template, game.People.TierOf(npc));
            Assert.Contains(houses, h => h.Inside == game.People.HomeOf(npc));
            Assert.NotNull(game.People.OccupationOf(npc));
        });
        Assert.Equal(folk.Count, folk.Select(f => f.Name).Distinct().Count());

        // The town's fixed trades are filled before anyone else's.
        Assert.Contains(folk, f => game.People.OccupationOf(f)!.Id == Id.Of("base", "innkeeper"));
        Assert.Contains(folk, f => game.People.OccupationOf(f)!.Id == Id.Of("base", "smith"));
    }

    [Fact]
    public void A_settlement_is_peopled_once_and_the_same_way_for_the_same_seed()
    {
        var one = NewIsle(seed: 3);
        var two = NewIsle(seed: 3);
        var town = one.Overland.SettlementAt(one.Player.Position!.Value)!;

        Assert.Empty(one.People.Populate(town, Cause.Of("test")));
        Assert.Equal(Folk(one).Select(f => f.Name), Folk(two).Select(f => f.Name));
        Assert.Equal(Folk(one).Select(f => f.Property(PeopleService.HistoryProp)), Folk(two).Select(f => f.Property(PeopleService.HistoryProp)));
    }

    [Fact]
    public void Townsfolk_have_skills_from_their_species_culture_and_trade()
    {
        var game = NewIsle();
        var smith = Folk(game).First(f => game.People.OccupationOf(f)!.Id == Id.Of("base", "smith"));

        Assert.True(game.Skills.Level(smith.Id, Id.Of("base", "smithing")) >= 3);
        Assert.True(game.Skills.Level(smith.Id, Id.Of("base", "persuasion")) >= 0);
    }

    [Fact]
    public void People_old_enough_lived_through_world_events_and_can_tell_of_them()
    {
        var game = NewIsle();
        var elder = Folk(game).First(f => game.People.AgeOf(f) >= 40);

        Assert.Contains(game.People.EventsOf(elder), e => e.Id == Id.Of("isle", "hungry-winter"));
        var told = game.Conversation.Find(elder, "the hungry winter");
        Assert.NotNull(told);
        Assert.Contains("seed corn", told.Says, StringComparison.Ordinal);

        var young = Folk(game).Where(f => game.People.AgeOf(f) < 29);
        Assert.All(young, y => Assert.DoesNotContain(game.People.EventsOf(y), e => e.Id == Id.Of("isle", "hungry-winter")));
    }

    [Fact]
    public void Wildlife_turns_up_by_habitat_and_keeps_out_of_town()
    {
        var game = NewIsle();
        Assert.All(game.World.Entities.Where(e => e.Kind == EntityKind.Creature),
            c => Assert.Contains("settlement", game.People.CreatureOf(c)!.Habitats));

        // The first open country nearby with something living in it.
        var cause = Cause.Of("test");
        var wild = game.Places.Places
            .Where(p => p.Kind == PlaceKind.Outdoor && p.Cells.Count > 0 && !game.People.HabitatOf(p).Contains("settlement"))
            .Select(p => (Place: p, Made: game.People.Stock(p, cause)))
            .First(x => x.Made.Count > 0);
        var habitat = game.People.HabitatOf(wild.Place);
        Assert.All(wild.Made, c =>
        {
            Assert.Contains(game.People.CreatureOf(c)!.Habitats, habitat.Contains);
            Assert.Equal(wild.Place, game.PlaceOf(c));
        });

        // Visiting again soon finds the same creatures, not more of them.
        Assert.Empty(game.People.Stock(wild.Place, cause));
    }

    [Fact]
    public void An_emptied_habitat_fills_again_after_a_few_days()
    {
        var game = NewIsle();
        var cause = Cause.Of("test");
        var wild = game.Places.Places
            .Where(p => p.Kind == PlaceKind.Outdoor && p.Cells.Count > 0 && !game.People.HabitatOf(p).Contains("settlement"))
            .Select(p => (Place: p, Made: game.People.Stock(p, cause)))
            .First(x => x.Made.Count > 0);
        foreach (var creature in wild.Made)
        {
            game.Ledger.SetFlag(creature.Id, Props.Dead, true, cause);
        }

        Assert.Empty(game.People.Stock(wild.Place, cause));
        game.Ledger.Advance(TimeSpan.FromDays(PeopleService.RestockDays), cause);
        var restocked = Enumerable.Range(0, 6).Select(_ =>
        {
            game.Ledger.Advance(TimeSpan.FromDays(PeopleService.RestockDays), cause);
            return game.People.Stock(wild.Place, cause);
        }).FirstOrDefault(m => m.Count > 0);
        Assert.NotNull(restocked);
    }

    [Fact]
    public void Townsfolk_can_be_talked_to_by_name_after_a_restore()
    {
        var game = NewIsle(saves: _directory);
        game.Submit("save");
        var someone = Folk(game).First();

        var fresh = new GameSession(Isle.Value, 1, _directory);
        fresh.Begin();
        fresh.Submit("restore");
        fresh.Ledger.SetPosition(fresh.Player.Id, someone.Position, Cause.Of("test"));

        Assert.DoesNotContain("don't know the word", fresh.Submit($"examine {someone.Name}").Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Packs_are_checked_for_residents_naming_unknown_occupations()
    {
        var pack = new InMemoryPackSource("bad", new Dictionary<string, string>
        {
            ["pack.yaml"] = "id: bad\nname: bad\nversion: 1.0.0\ndepends: { base: \">=1.0.0\" }\n",
            ["people.yaml"] = "residents: [{ id: folk, cultures: { nobody: 1 }, others: { base:juggler: 1 } }]",
        });
        var error = Assert.Throws<PackLoadException>(() => PackLoader.Load([.. DirectoryPackSource.FindAll(Repo.Packs), pack], "bad"));

        Assert.Contains("juggler", error.Message, StringComparison.Ordinal);
        Assert.Contains("nobody", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_crowd_names_who_matters_and_sums_up_the_rest()
    {
        var game = Sample.NewGame();
        game.Begin();
        var cause = Cause.Of("test");
        var template = game.Content.Npcs[Id.Of("brackenford", "oswy")];
        var crowd = Enumerable.Range(0, 8)
            .Select(i => game.People.Generate(template with { Name = $"Folk{i}", Id = Id.Of("brackenford", $"folk-{i}") }, cause, new Random(i), PeopleService.Tiers.Template))
            .ToList();
        var oswy = game.World.Entities.Single(e => e.Name == "Oswy");

        game.People.LearnName(oswy, PeopleService.Learned.Asked, cause);

        var lines = game.People.Presences([oswy, .. crowd]);

        Assert.Contains(lines, l => l.StartsWith("Oswy the miller is here", StringComparison.Ordinal));
        Assert.Equal("Five other people are about here, among them millers.", lines[^1]);
        Assert.Equal(5, lines.Count);
    }
}
