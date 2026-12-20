using Quest.Engine.Core;

namespace Quest.Engine.Stats;

/// <summary>The five families of stat from the plan.</summary>
public enum StatGroup
{
    Physical,
    Mental,
    Spiritual,
    Temporal,
    Fiscal,

    /// <summary>Stats of things rather than beings: durability, sharpness, hardness.</summary>
    Item,
}

/// <summary>How a stat behaves over time.</summary>
public enum StatKind
{
    /// <summary>Slow attribute that changes over weeks of play (Strength, Wisdom).</summary>
    Attribute,

    /// <summary>Fast meter that changes minute to minute (Hunger, Health).</summary>
    Meter,

    /// <summary>Coins carried, with weight.</summary>
    Coin,

    /// <summary>Held between two specific entities (Obligation, Respect).</summary>
    Relationship,

    /// <summary>A property of an item that wears or improves (durability, sharpness).</summary>
    Quality,
}

/// <summary>A stat a pack defines. The engine treats every stat the same way.</summary>
public sealed record StatDefinition : Content.IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    public StatGroup Group { get; init; }

    public StatKind Kind { get; init; }

    public double Default { get; init; }

    public double Min { get; init; } = double.MinValue;

    public double Max { get; init; } = double.MaxValue;

    /// <summary>Weight of one unit, for coins.</summary>
    public double WeightEach { get; init; }

    /// <summary>What one coin is worth in the smallest coin, so change can be made.</summary>
    public double Worth { get; init; }


    public bool IsPairwise => Kind == StatKind.Relationship;

    public double Clamp(double value) => Math.Clamp(value, Min, Max);
}

/// <summary>Stat ids that engine built-ins rely on. The base pack defines them.</summary>
public static class CoreStats
{
    public static readonly Id Strength = Id.Of("base", "strength");
    public static readonly Id Stamina = Id.Of("base", "stamina");
    public static readonly Id Dexterity = Id.Of("base", "dexterity");
    public static readonly Id Resilience = Id.Of("base", "resilience");
    public static readonly Id Agility = Id.Of("base", "agility");
    public static readonly Id Intelligence = Id.Of("base", "intelligence");
    public static readonly Id Wisdom = Id.Of("base", "wisdom");
    public static readonly Id Hunger = Id.Of("base", "hunger");
    public static readonly Id Thirst = Id.Of("base", "thirst");
    public static readonly Id Fatigue = Id.Of("base", "fatigue");
    public static readonly Id Health = Id.Of("base", "health");
    public static readonly Id Warmth = Id.Of("base", "warmth");
    public static readonly Id Copper = Id.Of("base", "copper");
    public static readonly Id Silver = Id.Of("base", "silver");
    public static readonly Id Respect = Id.Of("base", "respect");
    public static readonly Id Durability = Id.Of("base", "durability");
    public static readonly Id Obligation = Id.Of("base", "obligation");

    /// <summary>Money owed, in the smallest coin: a creditor's Owed towards a debtor is what the debtor owes them.</summary>
    public static readonly Id Owed = Id.Of("base", "owed");

    /// <summary>Every id above, so a loader can check the base pack defines them.</summary>
    public static IReadOnlyList<Id> All { get; } =
    [
        Strength, Stamina, Dexterity, Resilience, Agility, Intelligence, Wisdom,
        Hunger, Thirst, Fatigue, Health, Warmth, Copper, Silver, Respect, Obligation, Durability,
    ];
}

/// <summary>All stats known to a game, from every loaded pack.</summary>
public sealed class StatCatalogue
{
    private readonly Dictionary<Id, StatDefinition> _stats;

    public StatCatalogue(IEnumerable<StatDefinition> stats)
    {
        _stats = [];
        foreach (var stat in stats)
        {
            if (!_stats.TryAdd(stat.Id, stat))
            {
                throw new ArgumentException($"Stat '{stat.Id}' is defined twice.", nameof(stats));
            }
        }
    }

    public IEnumerable<StatDefinition> All => _stats.Values;

    public StatDefinition this[Id id] =>
        _stats.TryGetValue(id, out var stat) ? stat : throw new KeyNotFoundException($"Unknown stat '{id}'.");

    public bool Contains(Id id) => _stats.ContainsKey(id);
}
