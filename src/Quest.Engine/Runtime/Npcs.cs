using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>NPC generation from layers (species, culture, occupation, leanings, skills, history) and creatures.</summary>
public sealed partial class PeopleService
{
    internal static readonly Id NpcDefinitionProp = Id.Of("base", "npc");
    internal static readonly Id CreatureProp = Id.Of("base", "creature");
    internal static readonly Id LeaningsProp = Id.Of("base", "leanings");
    internal static readonly Id HistoryProp = Id.Of("base", "history");
    internal static readonly Id PronounProp = Id.Of("base", "pronoun");

    /// <summary>The four leaning axes; each NPC sits towards one end of each.</summary>
    public static readonly (string High, string Low)[] LeaningAxes =
    [
        ("brave", "timid"), ("generous", "greedy"), ("pious", "sceptical"), ("chatty", "terse"),
    ];

    internal static readonly Id SpeciesProp = Id.Of("base", "species");
    internal static readonly Id CultureProp = Id.Of("base", "culture");
    internal static readonly Id OccupationProp = Id.Of("base", "occupation");
    internal static readonly Id TierProp = Id.Of("base", "tier");
    internal static readonly Id RolesProp = Id.Of("base", "roles");
    internal static readonly Id AgeProp = Id.Of("base", "age");
    internal static readonly Id EventsProp = Id.Of("base", "events");
    internal static readonly Id HomeProp = Id.Of("base", "home");
    internal static readonly Id WorkProp = Id.Of("base", "work");
    internal static readonly Id HouseholdProp = Id.Of("base", "household");

    /// <summary>How warmly one being feels about another (a person, a place, later a faction).</summary>
    public static readonly Id Regard = Id.Of("base", "regard");

    /// <summary>The three NPC tiers.</summary>
    public static class Tiers
    {
        /// <summary>An individual a pack wrote, with a name and history.</summary>
        public const string Specific = "specific";

        /// <summary>Made as needed from templates: townsfolk, herds, packs, bandits.</summary>
        public const string Template = "template";

        /// <summary>Fills a role in a quest.</summary>
        public const string Vital = "vital";
    }

    public NpcDefinition? DefinitionOf(Entity npc) =>
        npc.Property(NpcDefinitionProp) is { } id ? Game.Content.Npcs.GetValueOrDefault(Id.Parse(id)) : null;

    public OccupationDefinition? OccupationOf(Entity npc) => Layer<OccupationDefinition>(npc, OccupationProp);

    public CultureDefinition? CultureOf(Entity npc) => Layer<CultureDefinition>(npc, CultureProp);

    public SpeciesDefinition? SpeciesOf(Entity npc) => Layer<SpeciesDefinition>(npc, SpeciesProp);

    public string TierOf(Entity npc) => npc.Property(TierProp) ?? Tiers.Specific;

    public IReadOnlyList<string> RolesOf(Entity npc) => npc.Property(RolesProp)?.Split(',') ?? [];

    /// <summary>The living person filling a quest role, if anyone does.</summary>
    public Entity? RoleHolder(string role) =>
        Game.World.Entities.Where(e => e.Kind == EntityKind.Npc && !e.Flag(Props.Dead) && RolesOf(e).Contains(role)).MinBy(e => e.Id.Value);

    public int? AgeOf(Entity npc) => int.TryParse(npc.Property(AgeProp), out var age) ? age : null;

    /// <summary>World events they lived through and can talk about.</summary>
    public IReadOnlyList<WorldEventDefinition> EventsOf(Entity npc) =>
        [.. (npc.Property(EventsProp)?.Split(',') ?? []).Select(id => Game.Content.Events.GetValueOrDefault(Id.Parse(id))).OfType<WorldEventDefinition>()];

    /// <summary>Where they live, if they have a home.</summary>
    public BlockPos? HomeOf(Entity npc) => npc.Property(HomeProp) is { } home ? ParsePos(home) : null;

    /// <summary>Where they work, if they have a workplace.</summary>
    public BlockPos? WorkOf(Entity npc) => npc.Property(WorkProp) is { } work ? ParsePos(work) : null;

    /// <summary>How they feel about someone or something, -100 to 100.</summary>
    /// <summary>How warmly they feel about someone; towards the player, coloured by their faction's and faith's standing.</summary>
    public double RegardFor(Entity npc, Entity other)
    {
        var own = Game.Stats.Value(npc.Id, new StatKey(Regard, other.Id));
        return other.Kind == EntityKind.Player && npc.Kind == EntityKind.Npc ? Math.Clamp(own + Game.Factions.Colour(npc), -100, 100) : own;
    }

    private T? Layer<T>(Entity npc, Id prop)
        where T : class, IDefinition =>
        npc.Property(prop) is { } id && Id.TryParse(id, out var key) ? Game.Content.Of<T>().GetValueOrDefault(key) : null;

    public CreatureDefinition? CreatureOf(Entity creature) =>
        creature.Property(CreatureProp) is { } id ? Game.Content.Creatures.GetValueOrDefault(Id.Parse(id)) : null;

    /// <summary>Leanings as words, e.g. ["brave", "greedy", "pious", "chatty"].</summary>
    public IReadOnlyList<string> Leanings(Entity npc) => npc.Property(LeaningsProp)?.Split(',') ?? [];

    public bool Leans(Entity npc, string leaning) => Leanings(npc).Contains(leaning);

    partial void PopulateCore(Cause cause)
    {
        var cast = new List<Entity>();
        foreach (var definition in Game.Content.Npcs.Values.OrderBy(n => n.Id))
        {
            cast.Add(Generate(definition, cause));
        }

        // The authored cast's own bonds, then the rest of their social web.
        foreach (var npc in cast)
        {
            var definition = DefinitionOf(npc)!;
            foreach (var (other, bond) in definition.Bonds.OrderBy(b => b.Key, StringComparer.Ordinal))
            {
                var id = Id.Qualify(other, definition.Id.Namespace).ToString();
                if (cast.FirstOrDefault(c => c.Property(NpcDefinitionProp) == id) is { } them && BondBetween(npc, them) is null)
                {
                    Bind(npc, them, bond, cause);
                }
            }
        }

        Cluster(cast, "cast", cause);

        // On an island they are met when their place is.
        foreach (var creature in Game.Content.Creatures.Values.Where(_ => !Game.Layout.Streamed).OrderBy(c => c.Id))
        {
            foreach (var place in creature.Places)
            {
                if (Game.Places.Find(place.ToString()) is { Cells.Count: > 0 } at)
                {
                    SpawnCreature(creature.Id, at.Anchor, cause);
                }
            }
        }
    }

    /// <summary>Builds an authored NPC from its layers. Fixed parts come from the definition; the rest is rolled from the seed.</summary>
    public Entity Generate(NpcDefinition definition, Cause cause) =>
        Generate(definition, cause, Game.Random, definition.Roles.Count > 0 ? Tiers.Vital : Tiers.Specific);

    /// <summary>Builds an NPC from its layers with the given dice, as one of the three tiers.</summary>
    public Entity Generate(NpcDefinition definition, Cause cause, Random random, string tier)
    {
        var content = Game.Content;
        // Rolls added since Milestone 1 (age, skills, opinions, events) use their own dice, so the
        // story's dice roll as they always did and authored people come out as they were written.
        var extra = Seeded(Game.Seed, $"npc:{definition.Id}:{definition.Name}");
        var species = content.Get<SpeciesDefinition>(definition.Species);
        var culture = content.Get<CultureDefinition>(definition.Culture);
        var occupation = content.Get<OccupationDefinition>(definition.Occupation);
        var ledger = Game.Ledger;

        var name = definition.Name ?? MakeName(culture, random);
        var npc = ledger.Spawn(EntityKind.Npc, name, EntityId.None, cause);
        Learn(name);

        void Set(Id key, string? value) => ledger.SetProperty(npc.Id, key, value, cause);
        if (tier != Tiers.Template)
        {
            Set(NpcDefinitionProp, definition.Id.ToString());
        }

        Set(TierProp, tier);
        Set(SpeciesProp, species.Id.ToString());
        Set(CultureProp, culture.Id.ToString());
        Set(OccupationProp, occupation.Id.ToString());
        if (definition.Roles.Count > 0)
        {
            Set(RolesProp, string.Join(',', definition.Roles));
        }

        Set(Props.Proper, "true");
        Set(TitleProp, occupation.Name);
        Set(PronounProp, definition.Pronoun);
        var person = definition.Pronoun switch { "he" => "man", "she" => "woman", _ => "person" };
        // People answer to their first name as well as their whole one: "ask ceri", "ask ceri talwen".
        var first = name.Split(' ')[0].ToLowerInvariant();
        Set(NounsProp, string.Join(',', new[] { occupation.Name.Split(' ')[^1], person, species.Name, name.ToLowerInvariant(), first }.Distinct()));
        Learn(occupation.Name, person, species.Name, first);
        if (definition.Description is { } description)
        {
            Set(DescriptionProp, description);
        }

        // Age: authored, or rolled across their adult years.
        var age = definition.Age ?? extra.Next(species.Adult + 2, Math.Max(species.Adult + 3, (int)(species.Lifespan * 0.9)));
        Set(AgeProp, age.ToString(CultureInfo.InvariantCulture));
        var ageWord = age < species.Adult + 9 ? "young" : age >= species.Lifespan * 0.7 ? "old" : null;
        if (ageWord is not null)
        {
            Set(AdjectivesProp, ageWord);
            Learn(ageWord);
        }

        // Leanings: authored ones win, the rest are rolled.
        var leanings = LeaningAxes.Select(axis =>
            definition.Leanings.TryGetValue(axis.High, out var high) ? (high >= 0.5 ? axis.High : axis.Low)
            : definition.Leanings.TryGetValue(axis.Low, out var low) ? (low >= 0.5 ? axis.Low : axis.High)
            : random.NextDouble() < 0.5 ? axis.High : axis.Low).ToList();
        Set(LeaningsProp, string.Join(',', leanings));

        // Stats: species, then culture and occupation adjustments, then a little individual variation.
        foreach (var stat in Game.Stats.Catalogue.All.Where(s => s.Kind == StatKind.Attribute))
        {
            var key = stat.Id.Name;
            var value = species.Stats.GetValueOrDefault(key, stat.Default)
                + culture.Stats.GetValueOrDefault(key)
                + occupation.Stats.GetValueOrDefault(key)
                + random.Next(-2, 3);
            ledger.SetBase(npc.Id, stat.Id, stat.Clamp(value), cause);
        }

        GiveSkills(npc, species, culture, occupation, extra, cause);
        GiveOpinions(npc, definition, culture, leanings, extra, cause);
        GiveHistory(npc, definition, culture, age, random, extra, cause);
        Game.Factions.Assign(npc, definition, culture, occupation, extra, cause);

        var doing = definition.Doing.Count > 0 ? definition.Doing : occupation.Doing;
        if (doing.Count > 0)
        {
            Set(Props.Doing, doing[random.Next(doing.Count)]);
        }

        if (!definition.Place.IsEmpty && Game.Places.Find(definition.Place.ToString()) is { Cells.Count: > 0 } work)
        {
            var cells = work.Cells.OrderBy(c => c.Y).ThenBy(c => c.X).ThenBy(c => c.Z).ToList();
            var at = cells[random.Next(cells.Count)];
            ledger.SetPosition(npc.Id, at, cause);
            Set(WorkProp, FormatPos(at));
            var home = !definition.Home.IsEmpty && Game.Places.Find(definition.Home.ToString()) is { Cells.Count: > 0 } house
                ? house.Cells.OrderBy(c => c.Y).ThenBy(c => c.X).ThenBy(c => c.Z).ToList()[extra.Next(house.Cells.Count)]
                : at;
            Set(HomeProp, FormatPos(home));
        }

        if (definition.LivesIn is { } livesIn && SettlementFor(livesIn) is { } settlement && Game.Overland.Island is { } island
            && island.HousesOf(settlement) is { Count: > 0 } houses)
        {
            // A house in a generated settlement, the same one each game with this seed: shared by a
            // household, which gets one near the middle, or else one of their own.
            var house = definition.Household is { } household
                ? HouseholdHouse(settlement, houses, household)
                : houses[extra.Next(houses.Count)];
            ledger.SetPosition(npc.Id, house.Inside, cause);
            Set(HomeProp, FormatPos(house.Inside));
            Set(WorkProp, FormatPos(WorkSite(island, settlement, house, occupation, (int)npc.Id.Value)));
            Set(HouseholdProp, $"{settlement.Name}#authored");
            OpenPremises(house, occupation, cause);
        }

        if (tier != Tiers.Template)
        {
            GiveLooks(npc, new HashSet<string>(StringComparer.Ordinal), cause);
        }

        foreach (var item in occupation.Items.Concat(definition.Items))
        {
            Game.Items.Spawn(item, cause, npc.Id);
        }

        return npc;
    }

    /// <summary>The house an authored household shares: households in name order take the houses nearest the middle.</summary>
    private IslandGenerator.Dwelling HouseholdHouse(Settlement settlement, IReadOnlyList<IslandGenerator.Dwelling> houses, string household)
    {
        var middle = Game.Overland.SettlementAt(Game.Layout.Start) == settlement ? Game.Layout.Start : houses[0].Door;
        var households = Game.Content.Npcs.Values
            .Where(n => n.Household is not null && n.LivesIn is not null && SettlementFor(n.LivesIn) == settlement)
            .Select(n => n.Household!)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();
        var nearest = houses
            .OrderBy(h => Math.Abs(h.Door.X - middle.X) + Math.Abs(h.Door.Y - middle.Y))
            .ThenBy(h => h.Door.X)
            .ThenBy(h => h.Door.Y)
            .ToList();
        return nearest[Math.Min(households.IndexOf(household), nearest.Count - 1)];
    }

    /// <summary>
    /// The generated settlement an authored person lives in: the start, or the nearest one to it of a
    /// kind (town, village...) or reason (harbour, ford...), preferring somewhere other than the start.
    /// </summary>
    public Settlement? SettlementFor(string livesIn)
    {
        if (Game.Overland.Island is not { } island || island.Plan.Settlements.Count == 0)
        {
            return null;
        }

        var start = Game.Overland.SettlementAt(Game.Layout.Start) ?? island.Plan.Settlements.MaxBy(s => s.Kind)!;
        if (livesIn == "start")
        {
            return start;
        }

        var lived = island.Plan.Settlements.Where(s => s == start || island.HousesOf(s).Count > 0).ToList();
        var matches = lived
            .Where(s => string.Equals(s.Kind.ToString(), livesIn, StringComparison.OrdinalIgnoreCase)
                || string.Equals(s.Reason.ToString(), livesIn, StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s == start ? 1 : 0)
            .ThenBy(s => s.Cell.DistanceTo(start.Cell))
            .ThenBy(s => s.Name, StringComparer.Ordinal)
            .ToList();

        // Nothing of that kind with houses on this island: the nearest other settlement stands in for it.
        return matches.FirstOrDefault()
            ?? lived.Where(s => s != start).OrderBy(s => s.Cell.DistanceTo(start.Cell)).ThenBy(s => s.Name, StringComparer.Ordinal).FirstOrDefault()
            ?? start;
    }

    /// <summary>Skill trees: what their species, upbringing and work taught them, and perhaps a pastime.</summary>
    private void GiveSkills(Entity npc, SpeciesDefinition species, CultureDefinition culture, OccupationDefinition occupation, Random random, Cause cause)
    {
        var levels = new Dictionary<Id, int>();
        void Add(IReadOnlyDictionary<string, int> skills, string pack, int floor)
        {
            foreach (var (skill, level) in skills)
            {
                var id = Id.Qualify(skill, pack);
                if (Game.Content.Skills.ContainsKey(id))
                {
                    // Nobody learns a trade quite like anybody else.
                    levels[id] = Math.Max(levels.GetValueOrDefault(id), Math.Max(floor, level + random.Next(-1, 2)));
                }
            }
        }

        Add(species.Skills, species.Id.Namespace, 0);
        Add(culture.Skills, culture.Id.Namespace, 0);
        Add(occupation.Skills, occupation.Id.Namespace, 1);
        if (culture.Pastimes.Count > 0 && random.NextDouble() < 0.6)
        {
            var pastime = Id.Qualify(culture.Pastimes[random.Next(culture.Pastimes.Count)], culture.Id.Namespace);
            if (Game.Content.Skills.ContainsKey(pastime))
            {
                levels[pastime] = Math.Max(levels.GetValueOrDefault(pastime), random.Next(1, 4));
            }
        }

        foreach (var (skill, level) in levels.Where(l => l.Value > 0).OrderBy(l => l.Key))
        {
            Game.Ledger.GainXp(npc.Id, skill, Skills.SkillMath.XpForLevel(level), cause);
        }
    }

    /// <summary>What they think of the player (a stranger, so far) and of places, from culture, leanings and the author.</summary>
    private void GiveOpinions(Entity npc, NpcDefinition definition, CultureDefinition culture, IReadOnlyList<string> leanings, Random random, Cause cause)
    {
        var opinions = new Dictionary<string, double>(culture.Opinions);
        foreach (var (target, value) in definition.Opinions)
        {
            opinions[target] = value;
        }

        var stranger = culture.Regard + leanings.Sum(l => l switch
        {
            "generous" => 8,
            "chatty" => 5,
            "greedy" => -4,
            "terse" => -4,
            "timid" => -6,
            _ => 0,
        }) + random.Next(-8, 9) + opinions.GetValueOrDefault("player");
        if (Game.World.Entities.FirstOrDefault(e => e.Kind == EntityKind.Player) is { } player)
        {
            Game.Ledger.SetBase(npc.Id, new StatKey(Regard, player.Id), Math.Clamp(Math.Round(stranger), -100, 100), cause);
        }

        foreach (var (target, value) in opinions.Where(o => o.Key != "player").OrderBy(o => o.Key, StringComparer.Ordinal))
        {
            var id = Id.Qualify(target, definition.Id.Namespace);
            if (Game.Places.Find(id.ToString()) is { } place && Game.PlaceEntity(place) is { } entity)
            {
                Game.Ledger.SetBase(npc.Id, new StatKey(Regard, entity.Id), Math.Clamp(value, -100, 100), cause);
            }
        }
    }

    /// <summary>A short life story, tied to a world event they lived through when there is one.</summary>
    private void GiveHistory(Entity npc, NpcDefinition definition, CultureDefinition culture, int age, Random random, Random extra, Cause cause)
    {
        var lived = Game.Content.Events.Values
            .Where(e => e.YearsAgo <= age - 5 && (e.Cultures.Count == 0 || e.Cultures.Contains(culture.Id)))
            .OrderBy(e => e.Id)
            .ToList();
        WorldEventDefinition? forced = null;
        if (!definition.Event.IsEmpty && Game.Content.Events.TryGetValue(definition.Event, out forced) && !lived.Contains(forced))
        {
            lived.Add(forced);
        }

        if (lived.Count > 0)
        {
            Game.Ledger.SetProperty(npc.Id, EventsProp, string.Join(',', lived.Select(e => e.Id)), cause);
        }

        var places = Game.Content.Places.Values.Where(p => p.Kind == PlaceKind.Outdoor).Select(p => p.Name).ToList();
        if (places.Count == 0 && Game.Overland.Island is { } island)
        {
            places = [.. island.Plan.Settlements.Select(s => s.Name)];
        }

        var options = lived.Where(e => e.Histories.Count > 0).ToList();
        var tied = forced ?? (options.Count > 0 && extra.NextDouble() < 0.6 ? options[extra.Next(options.Count)] : null);
        var lines = tied is { Histories.Count: > 0 } ? tied.Histories : culture.Histories;
        if (lines.Count == 0)
        {
            return;
        }

        var history = lines[random.Next(lines.Count)]
            .Replace("{event}", tied?.Name ?? "the bad years", StringComparison.Ordinal)
            .Replace("{years}", tied is null ? "some" : Text.Number(tied.YearsAgo), StringComparison.Ordinal)
            .Replace("{place}", places.Count > 0 ? places[random.Next(places.Count)] : "the hills", StringComparison.Ordinal)
            .Replace("{relative}", Relatives[random.Next(Relatives.Length)], StringComparison.Ordinal);
        Game.Ledger.SetProperty(npc.Id, HistoryProp, history, cause);
    }

    internal static BlockPos? ParsePos(string text)
    {
        var parts = text.Split(',');
        return parts.Length == 3
            && int.TryParse(parts[0], CultureInfo.InvariantCulture, out var x)
            && int.TryParse(parts[1], CultureInfo.InvariantCulture, out var y)
            && int.TryParse(parts[2], CultureInfo.InvariantCulture, out var z)
            ? new BlockPos(x, y, z)
            : null;
    }

    internal static string FormatPos(BlockPos p) => FormattableString.Invariant($"{p.X},{p.Y},{p.Z}");

    public Entity SpawnCreature(Id creatureId, BlockPos at, Cause cause)
    {
        var definition = Game.Content.Get<CreatureDefinition>(creatureId);
        var ledger = Game.Ledger;
        var creature = ledger.Spawn(EntityKind.Creature, definition.Name, EntityId.None, cause);
        ledger.SetPosition(creature.Id, at, cause);
        ledger.SetProperty(creature.Id, CreatureProp, definition.Id.ToString(), cause);
        ledger.SetProperty(creature.Id, NounsProp, string.Join(',', definition.Nouns.Append(definition.Name.Split(' ')[^1]).Distinct()), cause);
        ledger.SetProperty(creature.Id, AdjectivesProp, string.Join(',', definition.Adjectives), cause);
        ledger.SetFlag(creature.Id, Props.Hostile, definition.Hostile, cause);
        if (definition.Description is { } description)
        {
            ledger.SetProperty(creature.Id, DescriptionProp, description, cause);
        }

        if (definition.Doing is { } doing)
        {
            ledger.SetProperty(creature.Id, Props.Doing, doing, cause);
        }

        foreach (var (stat, value) in definition.Stats)
        {
            var id = Id.Qualify(stat, "base");
            if (Game.Stats.Catalogue.Contains(id))
            {
                var spread = definition.Vary.GetValueOrDefault(stat);
                var varied = spread > 0
                    ? Game.Stats.Catalogue[id].Clamp(value + Variation.Offset(Game.Seed, creature.Id.Value, stat, spread))
                    : value;
                ledger.SetBase(creature.Id, id, varied, cause);
            }
        }

        Learn([.. definition.Nouns, .. definition.Adjectives, definition.Name]);
        return creature;
    }

    private static readonly string[] Relatives = ["brother", "sister", "father", "mother", "cousin"];

    private void Learn(params string[] words) => Game.Lexicon.Learn(words);

    private static string MakeName(CultureDefinition culture, Random random)
    {
        if (culture.NameStarts.Count == 0 || culture.NameEnds.Count == 0)
        {
            return "Stranger";
        }

        var start = culture.NameStarts[random.Next(culture.NameStarts.Count)].ToLowerInvariant();
        var middle = culture.NameMiddles.Count > 0 && random.NextDouble() < 0.35 ? culture.NameMiddles[random.Next(culture.NameMiddles.Count)].ToLowerInvariant() : string.Empty;
        var end = culture.NameEnds[random.Next(culture.NameEnds.Count)].ToLowerInvariant();

        // Keep names sayable: no middle vowel between vowels, and no letter doubled at a join.
        if (middle.Length > 0 && (IsVowel(start[^1]) || IsVowel(end[0])))
        {
            middle = string.Empty;
        }

        var name = Join(Join(start, middle), end);
        return Text.Capitalise(name);

        static bool IsVowel(char c) => "aeiouy".Contains(c, StringComparison.Ordinal);
        static string Join(string a, string b) =>
            a.Length == 0 || b.Length == 0 ? a + b
            : a[^1] == b[0] || (IsVowel(a[^1]) && IsVowel(b[0]) && a.Length > 1 && IsVowel(a[^2])) ? a + b[1..]
            : a + b;
    }
}

/// <summary>Dice in tabletop notation: 1d6, 2d4+1.</summary>
public static class Dice
{
    /// <summary>The average roll: 1d6 is 3.5, 2d4+1 is 6.</summary>
    public static double Average(string notation)
    {
        var text = notation.Trim().ToLowerInvariant();
        var bonus = 0;
        var plus = text.IndexOfAny(['+', '-']);
        if (plus > 0)
        {
            bonus = int.Parse(text[plus..], CultureInfo.InvariantCulture);
            text = text[..plus];
        }

        var parts = text.Split('d');
        var count = parts[0].Length == 0 ? 1 : int.Parse(parts[0], CultureInfo.InvariantCulture);
        return bonus + (count * (int.Parse(parts[1], CultureInfo.InvariantCulture) + 1) / 2.0);
    }

    public static int Roll(string notation, Random random)
    {
        var text = notation.Trim().ToLowerInvariant();
        var bonus = 0;
        var plus = text.IndexOfAny(['+', '-']);
        if (plus > 0)
        {
            bonus = int.Parse(text[plus..], CultureInfo.InvariantCulture);
            text = text[..plus];
        }

        var parts = text.Split('d');
        var count = parts[0].Length == 0 ? 1 : int.Parse(parts[0], CultureInfo.InvariantCulture);
        var sides = int.Parse(parts[1], CultureInfo.InvariantCulture);
        var total = bonus;
        for (var i = 0; i < count; i++)
        {
            total += random.Next(1, sides + 1);
        }

        return total;
    }
}
