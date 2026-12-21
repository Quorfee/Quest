using Quest.Engine.Core;
using Quest.Engine.Skills;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Time;
using Quest.Engine.World;

namespace Quest.Engine.Ledger;

/// <summary>
/// One reversible change to the world. Every state change goes through one of these, recorded
/// in the ledger, which is what makes changes explainable, undoable and saveable.
/// </summary>
public interface IChange
{
    void Apply(WorldState world);

    void Revert(WorldState world);
}

/// <summary>A change that concerns one entity, so observers can filter cheaply.</summary>
public interface IEntityChange : IChange
{
    EntityId Target { get; }
}

public sealed class SpawnEntity(Entity entity) : IEntityChange
{
    public Entity Entity { get; } = entity;

    public EntityId Target => Entity.Id;

    public void Apply(WorldState world) => world.Add(Entity);

    public void Revert(WorldState world) => world.Remove(Entity.Id);
}

public sealed class DespawnEntity(EntityId target) : IEntityChange
{
    private Entity? _removed;

    public EntityId Target { get; } = target;

    public void Apply(WorldState world)
    {
        _removed = world[Target];
        world.Remove(Target);
    }

    public void Revert(WorldState world) => world.Add(_removed!);
}

public sealed class MoveEntity(EntityId target, EntityId to) : IEntityChange
{
    public EntityId Target { get; } = target;

    public EntityId To { get; } = to;

    public EntityId From { get; private set; }

    public void Apply(WorldState world)
    {
        var entity = world[Target];
        From = entity.Location;
        entity.Location = To;
    }

    public void Revert(WorldState world) => world[Target].Location = From;
}

/// <summary>Puts an entity at a block position (or takes it out of the block world with null).</summary>
public sealed class SetPosition(EntityId target, BlockPos? position) : IEntityChange
{
    public EntityId Target { get; } = target;

    public BlockPos? Position { get; } = position;

    public BlockPos? Previous { get; private set; }

    public void Apply(WorldState world)
    {
        var entity = world[Target];
        Previous = entity.Position;
        entity.Position = Position;
    }

    public void Revert(WorldState world) => world[Target].Position = Previous;
}

public sealed class SetProperty(EntityId target, Id key, string? value) : IEntityChange
{
    private string? _previous;

    public EntityId Target { get; } = target;

    public Id Key { get; } = key;

    public string? Value { get; } = value;

    public void Apply(WorldState world)
    {
        var properties = world[Target].Properties;
        _previous = properties.GetValueOrDefault(Key);
        Set(properties, Value);
    }

    public void Revert(WorldState world) => Set(world[Target].Properties, _previous);

    private void Set(Dictionary<Id, string> properties, string? value)
    {
        if (value is null)
        {
            properties.Remove(Key);
        }
        else
        {
            properties[Key] = value;
        }
    }
}

public sealed class SetFact(FactKey key, string? value) : IChange
{
    private string? _previous;

    public FactKey Key { get; } = key;

    public string? Value { get; } = value;

    public void Apply(WorldState world)
    {
        _previous = world.Fact(Key);
        world.SetFact(Key, Value);
    }

    public void Revert(WorldState world) => world.SetFact(Key, _previous);
}

public sealed class SetBaseStat(EntityId target, StatKey key, double? value) : IEntityChange
{
    private double? _previous;

    public EntityId Target { get; } = target;

    public StatKey Key { get; } = key;

    public double? Value { get; } = value;

    public void Apply(WorldState world)
    {
        var stats = world[Target].Stats;
        _previous = stats.BaseValues.TryGetValue(Key, out var v) ? v : null;
        stats.SetBase(Key, Value);
    }

    public void Revert(WorldState world) => world[Target].Stats.SetBase(Key, _previous);
}

public sealed class AddModifier(EntityId target, Modifier modifier) : IEntityChange
{
    public EntityId Target { get; } = target;

    public Modifier Modifier { get; } = modifier;

    public void Apply(WorldState world) => world[Target].Stats.AddModifier(Modifier);

    public void Revert(WorldState world) => world[Target].Stats.RemoveModifier(Modifier.Id);
}

/// <summary>Removes a modifier (it expired or was cured), moving it to the world's history.</summary>
public sealed class RemoveModifier(EntityId target, long modifierId) : IEntityChange
{
    private Modifier? _removed;
    private int _index = -1;

    public EntityId Target { get; } = target;

    public long ModifierId { get; } = modifierId;

    public Modifier? Removed => _removed;

    public void Apply(WorldState world)
    {
        var stats = world[Target].Stats;
        _removed = stats.Modifiers.FirstOrDefault(m => m.Id == ModifierId);
        _index = stats.RemoveModifier(ModifierId);
        if (_removed is not null)
        {
            world.History.Add(new HistoricModifier(Target, _removed, world.Clock.Now));
        }
    }

    public void Revert(WorldState world)
    {
        if (_removed is not null && _index >= 0)
        {
            world[Target].Stats.InsertModifier(_index, _removed);
            world.History.RemoveAt(world.History.Count - 1);
        }
    }
}

/// <summary>
/// The snapshot step: folds permanent additions into base values so a stat stays cheap to read,
/// moving the folded entries to history.
/// </summary>
public sealed class CompactStats(EntityId target, StatCatalogue catalogue) : IEntityChange
{
    /// <summary>
    /// Permanent additions fold into the base value; ones that came from a thing (a worn cloak, an
    /// enchanted ring) stay separate so taking the thing off can remove them.
    /// </summary>
    public static bool Foldable(Modifier modifier) =>
        modifier.Op == ModifierOp.Add && modifier.Duration.Kind == DurationKind.Permanent && modifier.Source.IsNone;

    private readonly List<(int Index, Modifier Modifier)> _folded = [];
    private readonly Dictionary<StatKey, double?> _previousBase = [];
    private int _historyAdded;

    public EntityId Target { get; } = target;

    public void Apply(WorldState world)
    {
        var stats = world[Target].Stats;
        var foldable = stats.Modifiers
            .Select((m, i) => (Index: i, Modifier: m))
            .Where(x => Foldable(x.Modifier))
            .ToList();
        foreach (var (_, modifier) in foldable)
        {
            if (!_previousBase.ContainsKey(modifier.Key))
            {
                _previousBase[modifier.Key] = stats.BaseValues.TryGetValue(modifier.Key, out var b) ? b : null;
            }

            var definition = catalogue[modifier.Key.Stat];
            stats.SetBase(modifier.Key, definition.Clamp(stats.BaseOf(modifier.Key, definition) + modifier.Amount));
        }

        for (var i = foldable.Count - 1; i >= 0; i--)
        {
            stats.RemoveModifier(foldable[i].Modifier.Id);
        }

        _folded.AddRange(foldable);
        foreach (var (_, modifier) in foldable)
        {
            world.History.Add(new HistoricModifier(Target, modifier, world.Clock.Now));
        }

        _historyAdded = foldable.Count;
    }

    public void Revert(WorldState world)
    {
        var stats = world[Target].Stats;
        foreach (var (index, modifier) in _folded)
        {
            stats.InsertModifier(index, modifier);
        }

        foreach (var (key, value) in _previousBase)
        {
            stats.SetBase(key, value);
        }

        world.History.RemoveRange(world.History.Count - _historyAdded, _historyAdded);
        _folded.Clear();
        _previousBase.Clear();
    }
}

public sealed class AdvanceClock(GameTime to) : IChange
{
    public GameTime To { get; } = to;

    public GameTime From { get; private set; }

    public void Apply(WorldState world)
    {
        From = world.Clock.Now;
        world.Clock.SetNow(To);
    }

    public void Revert(WorldState world) => world.Clock.SetNow(From);
}

public sealed class SetTier(TravelTier tier) : IChange
{
    private TravelTier _previous;

    public TravelTier Tier { get; } = tier;

    public void Apply(WorldState world)
    {
        _previous = world.Clock.Tier;
        world.Clock.Tier = Tier;
    }

    public void Revert(WorldState world) => world.Clock.Tier = _previous;
}

public sealed class GainSkillXp(EntityId target, Id skill, double amount) : IEntityChange
{
    public EntityId Target { get; } = target;

    public Id Skill { get; } = skill;

    public double Amount { get; } = amount;

    public void Apply(WorldState world)
    {
        var xp = world[Target].SkillXp;
        xp[Skill] = xp.GetValueOrDefault(Skill) + Amount;
    }

    public void Revert(WorldState world)
    {
        var xp = world[Target].SkillXp;
        var value = xp.GetValueOrDefault(Skill) - Amount;
        if (value <= SkillMath.Epsilon)
        {
            xp.Remove(Skill);
        }
        else
        {
            xp[Skill] = value;
        }
    }
}
