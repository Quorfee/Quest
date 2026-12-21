using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Skills;
using Quest.Engine.Stats;

namespace Quest.Engine.Packs;

/// <summary>Where a definition came from and who changed it.</summary>
public sealed record Provenance(string DefinedBy, string File, IReadOnlyList<string> ExtendedBy, string? OverriddenBy);

/// <summary>Everything the loaded packs define, merged and typed, plus the packs themselves.</summary>
public sealed class GameContent
{
    private readonly Dictionary<Type, object> _byType = [];
    private readonly Dictionary<Type, object> _groupsByType = [];
    private readonly Dictionary<(Type, Id), Provenance> _provenance = [];
    private readonly Dictionary<(Type, Id), IReadOnlyList<Id>> _lineage = [];

    internal GameContent(IReadOnlyList<PackManifest> packs)
    {
        Packs = packs;
        var settings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pack in packs)
        {
            foreach (var (key, value) in pack.Settings)
            {
                settings[key] = value;
            }
        }

        Settings = settings;
    }

    /// <summary>The packs in load order: dependencies first.</summary>
    public IReadOnlyList<PackManifest> Packs { get; }

    /// <summary>Story settings merged across packs; later packs win.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; }

    public IReadOnlyDictionary<Id, StatDefinition> Stats => Of<StatDefinition>();

    public IReadOnlyDictionary<Id, SkillDefinition> Skills => Of<SkillDefinition>();

    public IReadOnlyDictionary<Id, VirtueDefinition> Virtues => Of<VirtueDefinition>();

    public IReadOnlyDictionary<Id, SpellConceptDefinition> SpellConcepts => Of<SpellConceptDefinition>();

    public IReadOnlyDictionary<Id, MaterialDefinition> Materials => Of<MaterialDefinition>();

    public IReadOnlyDictionary<Id, ItemDefinition> Items => Of<ItemDefinition>();

    public IReadOnlyDictionary<Id, VerbDefinition> Verbs => Of<VerbDefinition>();

    public IReadOnlyDictionary<Id, VocabularyDefinition> Vocabulary => Of<VocabularyDefinition>();

    public IReadOnlyDictionary<Id, RecipeDefinition> Recipes => Of<RecipeDefinition>();

    public IReadOnlyDictionary<Id, PlaceDefinition> Places => Of<PlaceDefinition>();

    public IReadOnlyDictionary<Id, RegionDefinition> Regions => Of<RegionDefinition>();

    public IReadOnlyDictionary<Id, WeatherDefinition> Weather => Of<WeatherDefinition>();

    public IReadOnlyDictionary<Id, SurvivalDefinition> Survival => Of<SurvivalDefinition>();

    public IReadOnlyDictionary<Id, CalendarDefinition> Calendars => Of<CalendarDefinition>();

    public IReadOnlyDictionary<Id, IslandDefinition> Islands => Of<IslandDefinition>();

    public IReadOnlyDictionary<Id, TravelEventDefinition> TravelEvents => Of<TravelEventDefinition>();

    public IReadOnlyDictionary<Id, TransportDefinition> Transport => Of<TransportDefinition>();

    public IReadOnlyDictionary<Id, SpeciesDefinition> Species => Of<SpeciesDefinition>();

    public IReadOnlyDictionary<Id, CultureDefinition> Cultures => Of<CultureDefinition>();

    public IReadOnlyDictionary<Id, OccupationDefinition> Occupations => Of<OccupationDefinition>();

    public IReadOnlyDictionary<Id, NpcDefinition> Npcs => Of<NpcDefinition>();

    public IReadOnlyDictionary<Id, CreatureDefinition> Creatures => Of<CreatureDefinition>();

    public IReadOnlyDictionary<Id, WorldEventDefinition> Events => Of<WorldEventDefinition>();

    public IReadOnlyDictionary<Id, ResidentsDefinition> Residents => Of<ResidentsDefinition>();

    public IReadOnlyDictionary<Id, FaithDefinition> Faiths => Of<FaithDefinition>();

    public IReadOnlyDictionary<Id, RadiantDefinition> Radiant => Of<RadiantDefinition>();

    public IReadOnlyDictionary<Id, FactionDefinition> Factions => Of<FactionDefinition>();

    public IReadOnlyDictionary<Id, PhraseDefinition> Phrases => Of<PhraseDefinition>();

    public IReadOnlyDictionary<Id, QuestDefinition> Quests => Of<QuestDefinition>();

    public IReadOnlyDictionary<Id, T> Of<T>()
        where T : class, IDefinition =>
        _byType.TryGetValue(typeof(T), out var store) ? (Dictionary<Id, T>)store : new Dictionary<Id, T>();

    /// <summary>
    /// Abstract groups of a kind (<c>abstract: true</c>): templates others are <c>like</c>, never
    /// spawned or made directly, so they are kept apart from <see cref="Of{T}"/>.
    /// </summary>
    public IReadOnlyDictionary<Id, T> Groups<T>()
        where T : class, IDefinition =>
        _groupsByType.TryGetValue(typeof(T), out var store) ? (Dictionary<Id, T>)store : new Dictionary<Id, T>();

    /// <summary>What a definition is like, nearest first: brown bear gives [bear, beast].</summary>
    public IReadOnlyList<Id> Lineage<T>(Id id)
        where T : class, IDefinition => _lineage.GetValueOrDefault((typeof(T), id)) ?? [];

    /// <summary>True when <paramref name="id"/> is <paramref name="group"/> or is (at any depth) like it.</summary>
    public bool IsA<T>(Id id, Id group)
        where T : class, IDefinition => id == group || Lineage<T>(id).Contains(group);

    /// <summary>Every concrete definition in a group, or the definition itself when the id is not a group.</summary>
    public IEnumerable<T> Members<T>(Id group)
        where T : class, IDefinition =>
        Of<T>().Values.Where(d => IsA<T>(d.Id, group)).OrderBy(d => d.Id);

    /// <summary>A concrete definition or a group by id, or null.</summary>
    public T? Find<T>(Id id)
        where T : class, IDefinition =>
        Of<T>().GetValueOrDefault(id) ?? Groups<T>().GetValueOrDefault(id);

    public T Get<T>(Id id)
        where T : class, IDefinition =>
        Of<T>().TryGetValue(id, out var definition)
            ? definition
            : throw new KeyNotFoundException($"No {ContentKinds.For<T>().Singular} '{id}' is defined by the loaded packs.");

    public Provenance ProvenanceOf<T>(Id id)
        where T : class, IDefinition => _provenance[(typeof(T), id)];

    public string? Setting(string key) => Settings.GetValueOrDefault(key);

    /// <summary>The words of a vocabulary list, or none if no pack defines it.</summary>
    public IReadOnlyList<string> Words(Id vocabulary) =>
        Vocabulary.TryGetValue(vocabulary, out var list) ? list.Words : [];

    internal void Add(Type type, IDefinition definition, Provenance provenance, bool isAbstract = false, IReadOnlyList<Id>? lineage = null)
    {
        var stores = isAbstract ? _groupsByType : _byType;
        if (!stores.TryGetValue(type, out var store))
        {
            store = Activator.CreateInstance(typeof(Dictionary<,>).MakeGenericType(typeof(Id), type))!;
            stores[type] = store;
        }

        if (lineage is { Count: > 0 })
        {
            _lineage[(type, definition.Id)] = lineage;
        }

        ((System.Collections.IDictionary)store)[definition.Id] = definition;
        _provenance[(type, definition.Id)] = provenance;
    }
}
