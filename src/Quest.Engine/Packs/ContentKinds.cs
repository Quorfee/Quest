using Quest.Engine.Content;
using Quest.Engine.Skills;
using Quest.Engine.Stats;

namespace Quest.Engine.Packs;

/// <summary>A kind of thing a pack can define, by its YAML key and its definition type.</summary>
public sealed record ContentKind(string Key, string Singular, Type Type);

/// <summary>Every kind of content packs can hold in V1. Packs are data only, so this list is the engine's.</summary>
public static class ContentKinds
{
    public static IReadOnlyList<ContentKind> All { get; } =
    [
        new("stats", "stat", typeof(StatDefinition)),
        new("skills", "skill", typeof(SkillDefinition)),
        new("materials", "material", typeof(MaterialDefinition)),
        new("items", "item", typeof(ItemDefinition)),
        new("verbs", "verb", typeof(VerbDefinition)),
        new("vocabulary", "words", typeof(VocabularyDefinition)),
        new("recipes", "recipe", typeof(RecipeDefinition)),
        new("places", "place", typeof(PlaceDefinition)),
        new("regions", "region", typeof(RegionDefinition)),
        new("weather", "weather", typeof(WeatherDefinition)),
        new("survival", "survival preset", typeof(SurvivalDefinition)),
        new("calendars", "calendar", typeof(CalendarDefinition)),
        new("islands", "island", typeof(IslandDefinition)),
        new("travel-events", "travel event", typeof(TravelEventDefinition)),
        new("transport", "transport", typeof(TransportDefinition)),
        new("species", "species", typeof(SpeciesDefinition)),
        new("cultures", "culture", typeof(CultureDefinition)),
        new("occupations", "occupation", typeof(OccupationDefinition)),
        new("npcs", "npc", typeof(NpcDefinition)),
        new("events", "event", typeof(WorldEventDefinition)),
        new("residents", "residents", typeof(ResidentsDefinition)),
        new("faiths", "faith", typeof(FaithDefinition)),
        new("factions", "faction", typeof(FactionDefinition)),
        new("creatures", "creature", typeof(CreatureDefinition)),
        new("phrases", "phrase", typeof(PhraseDefinition)),
        new("quests", "quest", typeof(QuestDefinition)),
        new("radiant", "radiant quest", typeof(RadiantDefinition)),
        new("virtues", "virtue", typeof(VirtueDefinition)),
        new("spell-concepts", "spell concept", typeof(SpellConceptDefinition)),
    ];

    public static ContentKind? Find(string key) =>
        All.FirstOrDefault(k => k.Key == key || k.Singular == key);

    public static ContentKind For<T>() => All.Single(k => k.Type == typeof(T));
}
