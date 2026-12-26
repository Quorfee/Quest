using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>
/// Template NPCs and creatures, made as needed: the households of a generated settlement when the
/// player first comes there, and wildlife where its habitat is. Both are rolled from the seed and
/// the place, so the same island has the same people whichever way the player goes.
/// </summary>
public sealed partial class PeopleService
{
    internal static readonly Id PopulatedFact = Id.Of("base", "populated");
    internal static readonly Id StockedFact = Id.Of("base", "stocked");
    internal static readonly Id HabitatProp = Id.Of("base", "habitat-of");

    /// <summary>Days before an emptied habitat has new creatures in it.</summary>
    public const int RestockDays = 3;

    /// <summary>Settlements whose people have been made, by name.</summary>
    public IReadOnlySet<string> Populated =>
        (Game.World.Fact(new FactKey(PopulatedFact, EntityId.None))?.Split('|') ?? []).ToHashSet(StringComparer.Ordinal);

    /// <summary>The residents template that best fits a settlement: the one matching most of its tags.</summary>
    public ResidentsDefinition? ResidentsFor(IReadOnlyCollection<string> tags) =>
        Game.Content.Residents.Values
            .Select(r => (Residents: r, Score: r.Where.Count == 0 ? 0 : r.Where.Count(tags.Contains)))
            .Where(x => x.Residents.Where.Count == 0 || x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Residents.Id)
            .Select(x => x.Residents)
            .FirstOrDefault();

    /// <summary>
    /// Makes the people of a generated settlement, a household to each house, unless that was done
    /// already. Returns the people made.
    /// </summary>
    public IReadOnlyList<Entity> Populate(Settlement settlement, Cause cause)
    {
        var done = Populated;
        if (done.Contains(settlement.Name) || Game.Overland.Island is not { } island)
        {
            return [];
        }

        Game.Ledger.SetFact(new FactKey(PopulatedFact, EntityId.None), string.Join('|', done.Append(settlement.Name).Order(StringComparer.Ordinal)), cause);
        var kind = settlement.Kind.ToString().ToLowerInvariant();
        string[] tags = [kind, settlement.Reason.ToString().ToLowerInvariant(), "settlement"];
        if (ResidentsFor(tags) is not { } residents)
        {
            return [];
        }

        var random = Seeded(Game.Seed, "residents:" + settlement.Name);
        var houses = island.HousesOf(settlement);
        var fixedJobs = residents.Fixed
            .OrderBy(f => f.Key, StringComparer.Ordinal)
            .SelectMany(f => Enumerable.Repeat(f.Key, f.Value))
            .ToQueue();
        var (fewest, most) = Range(residents.Household);
        var names = Game.World.Entities.Where(e => e.Kind == EntityKind.Npc).Select(e => e.Name).ToHashSet(StringComparer.Ordinal);
        var made = new List<Entity>();
        // Houses the author has put people in are theirs alone.
        var lived = Game.World.Entities
            .Where(e => e.Kind == EntityKind.Npc && e.Property(HouseholdProp) == $"{settlement.Name}#authored")
            .Select(HomeOf)
            .ToHashSet();
        for (var h = 0; h < houses.Count; h++)
        {
            var house = houses[h];
            if (lived.Contains(house.Inside))
            {
                continue;
            }

            var size = random.Next(fewest, most + 1);
            var species = Weighted(residents.Species, random) ?? "human";
            var culture = Weighted(residents.Cultures, random);
            if (culture is null)
            {
                break;
            }

            string? trade = null;
            string? premises = null;
            for (var m = 0; m < size; m++)
            {
                // The first of a household takes a job the place still needs; the rest mostly follow the family trade.
                var occupation = m == 0
                    ? (fixedJobs.Count > 0 ? fixedJobs.Dequeue() : Weighted(residents.Others, random))
                    : (random.NextDouble() < 0.5 && trade is not null ? trade : Weighted(residents.Others, random));
                if (occupation is null)
                {
                    break;
                }

                trade ??= occupation;
                var pack = residents.Id.Namespace;
                if (Game.Content.Get<OccupationDefinition>(Id.Qualify(occupation, pack)).Premises is not null)
                {
                    // One trade to a building: a weaver's daughter at the smithy is a smith.
                    occupation = premises ??= occupation;
                }

                var pronoun = random.NextDouble() switch { < 0.46 => "he", < 0.92 => "she", _ => "they" };
                var cultureDefinition = Game.Content.Get<CultureDefinition>(Id.Qualify(culture, pack));
                string? name = null;
                for (var attempt = 0; attempt < 6 && (name is null || names.Contains(name)); attempt++)
                {
                    name = MakeName(cultureDefinition, random);
                }

                names.Add(name!);
                var definition = new NpcDefinition
                {
                    Id = Id.Of(pack, $"resident-{made.Count}"),
                    Name = name,
                    Species = Id.Qualify(species, pack),
                    Culture = cultureDefinition.Id,
                    Occupation = Id.Qualify(occupation, pack),
                    Place = default,
                    Pronoun = pronoun,
                };
                var npc = Generate(definition, cause, random, Tiers.Template);
                Game.Ledger.SetProperty(npc.Id, HomeProp, FormatPos(house.Inside), cause);
                var work = Game.Content.Get<OccupationDefinition>(definition.Occupation);
                Game.Ledger.SetProperty(npc.Id, WorkProp, FormatPos(WorkSite(island, settlement, house, work, (int)npc.Id.Value)), cause);
                OpenPremises(house, work, cause);
                Game.Ledger.SetProperty(npc.Id, HouseholdProp, $"{settlement.Name}#{h.ToString(CultureInfo.InvariantCulture)}", cause);

                Game.Ledger.SetPosition(npc.Id, house.Inside, cause);
                made.Add(npc);
            }
        }

        var taken = new HashSet<string>(StringComparer.Ordinal);
        foreach (var npc in made)
        {
            GiveLooks(npc, taken, cause);
        }

        // They are already about their day when the player comes upon them.
        var dangerous = DangerousPlaces();
        foreach (var npc in made)
        {
            Rested(npc, cause);
            TakeUp(npc, Decide(npc, dangerous), cause);
        }

        Cluster(made, settlement.Name, cause);
        return made;
    }

    /// <summary>The cell just outside a house's door.</summary>
    internal static BlockPos OutsideDoor(IslandGenerator.Dwelling house)
    {
        int dx = house.Door.X - house.Inside.X, dy = house.Door.Y - house.Inside.Y;
        return Math.Abs(dx) >= Math.Abs(dy) ? house.Door.Offset(Math.Sign(dx), 0, 0) : house.Door.Offset(0, Math.Sign(dy), 0);
    }

    /// <summary>The words a place offers wildlife: its biome on an island, its tags and its kind.</summary>
    public IReadOnlyCollection<string> HabitatOf(Place place)
    {
        var words = new HashSet<string>(StringComparer.Ordinal) { place.Kind.ToString().ToLowerInvariant() };
        for (var p = place; p is not null; p = p.Parent)
        {
            if (p.Area is { } area)
            {
                words.UnionWith(area.Tags);
                words.Add(area.Id.Name);
            }
        }

        if (Game.Overland.Island is { } island && place.Cells.Count > 0)
        {
            words.Add(island.Plan.BiomeAt(island.CellAt(place.Anchor.X, place.Anchor.Y)).ToString().ToLowerInvariant());
        }

        return words;
    }

    /// <summary>
    /// Puts wildlife into a place on a visit, by habitat: creatures whose habitats it matches turn
    /// up in groups by chance. Once those are gone, more come after <see cref="RestockDays"/> days.
    /// </summary>
    public IReadOnlyList<Entity> Stock(Place place, Cause cause)
    {
        if (place.Cells.Count == 0 || place.Kind is not (PlaceKind.Outdoor or PlaceKind.Cave) || Game.PlaceEntity(place) is not { } marker)
        {
            return [];
        }

        var key = new FactKey(StockedFact, marker.Id);
        var today = Game.Clock.Now.Day;
        if (int.TryParse(Game.World.Fact(key), CultureInfo.InvariantCulture, out var last) &&
            (today - last < RestockDays || Game.World.Entities.Any(e => e.Property(HabitatProp) == place.Key && !e.Flag(Props.Dead))))
        {
            return [];
        }

        Game.Ledger.SetFact(key, today.ToString(CultureInfo.InvariantCulture), cause);
        var habitat = HabitatOf(place);
        var settled = habitat.Contains("settlement");
        var random = Seeded(Game.Seed, $"wildlife:{place.Key}:{today.ToString(CultureInfo.InvariantCulture)}");
        var cells = place.Cells.OrderBy(c => c.X).ThenBy(c => c.Y).ThenBy(c => c.Z).ToList();
        var made = new List<Entity>();
        foreach (var creature in Game.Content.Creatures.Values.Where(c => c.Habitats.Count > 0).OrderBy(c => c.Id))
        {
            if ((settled && !creature.Habitats.Contains("settlement")) || !creature.Habitats.Any(habitat.Contains) || random.NextDouble() >= creature.Chance)
            {
                continue;
            }

            // Night creatures sleep the day away out of sight, and day creatures the night.
            var night = Game.Clock.Daylight.DaylightAt(Game.Clock.Now) < 0.2;
            if ((creature.Active == "night" && !night) || (creature.Active == "day" && night))
            {
                continue;
            }

            var (fewest, most) = Range(creature.Group);
            var count = random.Next(fewest, most + 1);
            var near = cells[random.Next(cells.Count)];
            foreach (var at in cells.OrderBy(c => c.DistanceTo(near)).ThenBy(c => c.X).ThenBy(c => c.Y).Take(count))
            {
                var spawned = SpawnCreature(creature.Id, at, cause);
                Game.Ledger.SetProperty(spawned.Id, HabitatProp, place.Key, cause);
                made.Add(spawned);
            }

            // Where they live, they keep a den: made once, with whatever lies in it.
            if (!creature.Den.IsEmpty && count > 0 && !Game.Items.ItemsIn(place).Any(i => i.Template == creature.Den))
            {
                var den = Game.Items.Spawn(creature.Den, cause, position: near);
                foreach (var loot in creature.DenLoot)
                {
                    Game.Items.Spawn(loot, cause, den.Id);
                }
            }
        }

        return made;
    }

    /// <summary>Puts names back in the parser's vocabulary after a restore, for people made as the player went.</summary>
    internal void Relearn()
    {
        BringUpToDate();
        foreach (var being in Game.World.Entities.Where(e => e.Kind is EntityKind.Npc or EntityKind.Creature))
        {
            Learn([being.Name, .. Nouns(being), .. Adjectives(being), .. being.Property(TitleProp) is { } t ? [t] : Array.Empty<string>()]);
        }
    }

    /// <summary>Dice that come out the same for the same seed and key on every run and machine.</summary>
    internal static Random Seeded(int seed, string key)
    {
        var hash = 2166136261u ^ (uint)seed;
        foreach (var ch in key)
        {
            hash = (hash ^ ch) * 16777619u;
        }

        return new Random((int)(hash & 0x7fffffff));
    }

    /// <summary>"2-5" as (2, 5); "3" as (3, 3).</summary>
    internal static (int Fewest, int Most) Range(string text)
    {
        var parts = text.Split('-', StringSplitOptions.TrimEntries);
        var low = int.TryParse(parts[0], CultureInfo.InvariantCulture, out var a) ? a : 1;
        var high = parts.Length > 1 && int.TryParse(parts[1], CultureInfo.InvariantCulture, out var b) ? b : low;
        return (Math.Max(0, Math.Min(low, high)), Math.Max(low, high));
    }

    private static string? Weighted(IReadOnlyDictionary<string, double> weights, Random random)
    {
        var total = weights.Values.Where(w => w > 0).Sum();
        if (total <= 0)
        {
            return null;
        }

        var roll = random.NextDouble() * total;
        foreach (var (key, weight) in weights.Where(w => w.Value > 0).OrderBy(w => w.Key, StringComparer.Ordinal))
        {
            roll -= weight;
            if (roll < 0)
            {
                return key;
            }
        }

        return weights.Where(w => w.Value > 0).OrderBy(w => w.Key, StringComparer.Ordinal).Last().Key;
    }
}

internal static class QueueExtensions
{
    public static Queue<T> ToQueue<T>(this IEnumerable<T> items) => new(items);
}
