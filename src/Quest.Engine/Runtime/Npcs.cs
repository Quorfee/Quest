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

    public NpcDefinition? DefinitionOf(Entity npc) =>
        npc.Property(NpcDefinitionProp) is { } id ? Game.Content.Npcs.GetValueOrDefault(Id.Parse(id)) : null;

    public CreatureDefinition? CreatureOf(Entity creature) =>
        creature.Property(CreatureProp) is { } id ? Game.Content.Creatures.GetValueOrDefault(Id.Parse(id)) : null;

    /// <summary>Leanings as words, e.g. ["brave", "greedy", "pious", "chatty"].</summary>
    public IReadOnlyList<string> Leanings(Entity npc) => npc.Property(LeaningsProp)?.Split(',') ?? [];

    public bool Leans(Entity npc, string leaning) => Leanings(npc).Contains(leaning);

    partial void PopulateCore(Cause cause)
    {
        foreach (var definition in Game.Content.Npcs.Values.OrderBy(n => n.Id))
        {
            Generate(definition, cause);
        }

        foreach (var creature in Game.Content.Creatures.Values.OrderBy(c => c.Id))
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

    /// <summary>Builds an NPC from its layers. Fixed parts come from the definition; the rest is rolled from the seed.</summary>
    public Entity Generate(NpcDefinition definition, Cause cause)
    {
        var content = Game.Content;
        var species = content.Get<SpeciesDefinition>(definition.Species);
        var culture = content.Get<CultureDefinition>(definition.Culture);
        var occupation = content.Get<OccupationDefinition>(definition.Occupation);
        var random = Game.Random;
        var ledger = Game.Ledger;

        var name = definition.Name ?? MakeName(culture, random);
        var npc = ledger.Spawn(EntityKind.Npc, name, EntityId.None, cause);
        Learn(name);

        void Set(Id key, string? value) => ledger.SetProperty(npc.Id, key, value, cause);
        Set(NpcDefinitionProp, definition.Id.ToString());
        Set(Props.Proper, "true");
        Set(TitleProp, occupation.Name);
        Set(PronounProp, definition.Pronoun);
        var person = definition.Pronoun switch { "he" => "man", "she" => "woman", _ => "person" };
        Set(NounsProp, string.Join(',', new[] { occupation.Name.Split(' ')[^1], person, species.Name, name.ToLowerInvariant() }.Distinct()));
        Learn(occupation.Name, person, species.Name);
        if (definition.Description is { } description)
        {
            Set(DescriptionProp, description);
        }

        // Leanings: authored ones win, the rest are rolled.
        var leanings = LeaningAxes.Select(axis =>
            definition.Leanings.TryGetValue(axis.High, out var high) ? (high >= 0.5 ? axis.High : axis.Low)
            : definition.Leanings.TryGetValue(axis.Low, out var low) ? (low >= 0.5 ? axis.Low : axis.High)
            : random.NextDouble() < 0.5 ? axis.High : axis.Low);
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

        foreach (var (skill, level) in occupation.Skills)
        {
            var id = Id.Qualify(skill, occupation.Id.Namespace);
            if (content.Skills.ContainsKey(id))
            {
                ledger.GainXp(npc.Id, id, Skills.SkillMath.XpForLevel(level), cause);
            }
        }

        var places = content.Places.Values.Where(p => p.Kind == PlaceKind.Outdoor).Select(p => p.Name).ToList();
        if (culture.Histories.Count > 0)
        {
            var history = culture.Histories[random.Next(culture.Histories.Count)]
                .Replace("{place}", places.Count > 0 ? places[random.Next(places.Count)] : "the hills", StringComparison.Ordinal)
                .Replace("{relative}", Relatives[random.Next(Relatives.Length)], StringComparison.Ordinal);
            Set(HistoryProp, history);
        }

        var doing = definition.Doing.Count > 0 ? definition.Doing : occupation.Doing;
        if (doing.Count > 0)
        {
            Set(Props.Doing, doing[random.Next(doing.Count)]);
        }

        if (Game.Places.Find(definition.Place.ToString()) is { Cells.Count: > 0 } home)
        {
            var cells = home.Cells.OrderBy(c => c.Y).ThenBy(c => c.X).ThenBy(c => c.Z).ToList();
            ledger.SetPosition(npc.Id, cells[random.Next(cells.Count)], cause);
        }

        foreach (var item in occupation.Items.Concat(definition.Items))
        {
            Game.Items.Spawn(item, cause, npc.Id);
        }

        return npc;
    }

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

        var middle = culture.NameMiddles.Count > 0 && random.NextDouble() < 0.35 ? culture.NameMiddles[random.Next(culture.NameMiddles.Count)] : string.Empty;
        var name = culture.NameStarts[random.Next(culture.NameStarts.Count)] + middle + culture.NameEnds[random.Next(culture.NameEnds.Count)];
        return Text.Capitalise(name.ToLowerInvariant());
    }
}

/// <summary>Dice in tabletop notation: 1d6, 2d4+1.</summary>
public static class Dice
{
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
