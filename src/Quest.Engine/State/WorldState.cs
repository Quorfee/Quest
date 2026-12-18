using Quest.Engine.Core;
using Quest.Engine.Stats;
using Quest.Engine.Time;
using Quest.Engine.World;

namespace Quest.Engine.State;

/// <summary>Who or what a fact is about, and what it says about them.</summary>
public readonly record struct FactKey(Id Fact, EntityId Subject, EntityId Other = default)
{
    public override string ToString() => Other.IsNone ? $"{Fact}({Subject})" : $"{Fact}({Subject}, {Other})";
}

/// <summary>A modifier that is no longer active, and when it ended.</summary>
public sealed record HistoricModifier(EntityId Target, Modifier Modifier, GameTime Ended);

/// <summary>
/// Everything that can change in a running game. Reading is open to all; writing happens only
/// through <see cref="Ledger.Ledger"/> entries, which keeps every change explainable and undoable.
/// </summary>
public sealed class WorldState
{
    private readonly Dictionary<EntityId, Entity> _entities = [];
    private readonly Dictionary<FactKey, string> _facts = [];

    public WorldState(EventBus events, GameClock clock)
    {
        Events = events;
        Clock = clock;
    }

    public EventBus Events { get; }

    public GameClock Clock { get; }

    /// <summary>The block grid, the simulation's truth layer.</summary>
    public VoxelWorld? Blocks { get; init; }

    public IReadOnlyCollection<Entity> Entities => _entities.Values;

    public IReadOnlyDictionary<FactKey, string> Facts => _facts;

    /// <summary>Expired and folded modifiers, kept for the narrator and the save file.</summary>
    public List<HistoricModifier> History { get; } = [];

    internal long NextEntityId { get; set; } = 1;

    public Entity this[EntityId id] =>
        _entities.TryGetValue(id, out var entity) ? entity : throw new KeyNotFoundException($"No entity {id}.");

    public Entity? Find(EntityId id) => _entities.GetValueOrDefault(id);

    public IEnumerable<Entity> ContentsOf(EntityId container) => _entities.Values.Where(e => e.Location == container);

    public string? Fact(FactKey key) => _facts.GetValueOrDefault(key);

    public bool HasFact(FactKey key) => _facts.ContainsKey(key);

    internal EntityId AllocateId() => new(NextEntityId++);

    internal void Add(Entity entity)
    {
        if (!_entities.TryAdd(entity.Id, entity))
        {
            throw new InvalidOperationException($"Entity {entity.Id} already exists.");
        }

        NextEntityId = Math.Max(NextEntityId, entity.Id.Value + 1);
    }

    internal void Remove(EntityId id) => _entities.Remove(id);

    /// <summary>Forgets every entity and fact, before a saved game is loaded.</summary>
    internal void Clear()
    {
        _entities.Clear();
        _facts.Clear();
        History.Clear();
        NextEntityId = 1;
    }

    internal void SetFact(FactKey key, string? value)
    {
        if (value is null)
        {
            _facts.Remove(key);
        }
        else
        {
            _facts[key] = value;
        }
    }
}
