using Quest.Engine.Core;
using Quest.Engine.Stats;
using Quest.Engine.World;

namespace Quest.Engine.State;

/// <summary>The broad kind of an entity. Behaviour comes from templates and handlers, not from the kind.</summary>
public enum EntityKind
{
    Player,
    Npc,
    Creature,
    Item,
    Place,

    /// <summary>A faction or faith, so pairwise stats (standing) can refer to it.</summary>
    Group,
}

/// <summary>
/// One thing in the world. Players, NPCs, creatures, items and places share the same stats,
/// skills and properties. Entities are only changed through ledger entries.
/// </summary>
public sealed class Entity(EntityId id, EntityKind kind, string name)
{
    public EntityId Id { get; } = id;

    public EntityKind Kind { get; } = kind;

    /// <summary>The pack definition this entity was made from, if any (<c>base:lamp</c>).</summary>
    public Id Template { get; init; }

    public string Name { get; internal set; } = name;

    /// <summary>The entity this one is inside or carried by; <see cref="EntityId.None"/> for nowhere.</summary>
    public EntityId Location { get; internal set; }

    /// <summary>Where it stands in the block world, when it is not inside or carried by something.</summary>
    public BlockPos? Position { get; internal set; }

    public StatBlock Stats { get; } = new();

    /// <summary>Experience in each skill, by skill id.</summary>
    internal Dictionary<Id, double> SkillXp { get; } = [];

    /// <summary>Free-form state such as <c>lit</c> or <c>open</c>, keyed by namespaced id.</summary>
    internal Dictionary<Id, string> Properties { get; } = [];

    public IReadOnlyDictionary<Id, double> Skills => SkillXp;

    public string? Property(Id key) => Properties.GetValueOrDefault(key);

    public bool Flag(Id key) => Properties.TryGetValue(key, out var value) && value == "true";

    public override string ToString() => $"{Name} ({Kind} {Id})";
}
