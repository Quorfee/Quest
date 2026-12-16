using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;

namespace Quest.Engine.Stats;

/// <summary>Which stat, and for pairwise stats, towards whom.</summary>
public readonly record struct StatKey(Id Stat, EntityId Towards = default)
{
    public static implicit operator StatKey(Id stat) => new(stat);

    public override string ToString() => Towards.IsNone ? Stat.ToString() : $"{Stat}->{Towards}";
}

public enum ModifierOp
{
    /// <summary>Adds the amount to the value.</summary>
    Add,

    /// <summary>Scales the value by 1 + amount, after all additions (0.5 = +50%).</summary>
    Scale,
}

/// <summary>
/// An active change to a stat: the lasting part of a ledger entry. A stat's current value is its
/// base plus every active modifier, run through one pipeline for every stat.
/// </summary>
public sealed record Modifier(
    long Id,
    StatKey Key,
    double Amount,
    ModifierOp Op,
    Duration Duration,
    Cause Cause,
    EntityId Source);

/// <summary>Base values plus active modifiers for one entity.</summary>
public sealed class StatBlock
{
    private readonly Dictionary<StatKey, double> _base = [];
    private readonly List<Modifier> _modifiers = [];

    public IReadOnlyDictionary<StatKey, double> BaseValues => _base;

    public IReadOnlyList<Modifier> Modifiers => _modifiers;

    public double BaseOf(StatKey key, StatDefinition definition) => _base.GetValueOrDefault(key, definition.Default);

    /// <summary>
    /// The modifier pipeline: base, plus every active addition, then every active scale, clamped
    /// to the stat's range. <paramref name="isActive"/> decides conditional modifiers.
    /// </summary>
    public double ValueOf(StatKey key, StatDefinition definition, Func<Modifier, bool>? isActive = null)
    {
        var value = BaseOf(key, definition);
        var scale = 1.0;
        foreach (var modifier in _modifiers)
        {
            if (modifier.Key != key || (isActive is not null && !isActive(modifier)))
            {
                continue;
            }

            if (modifier.Op == ModifierOp.Add)
            {
                value += modifier.Amount;
            }
            else
            {
                scale += modifier.Amount;
            }
        }

        return definition.Clamp(value * scale);
    }

    /// <summary>The active modifiers on one stat, newest first: what the narrator explains.</summary>
    public IEnumerable<Modifier> ModifiersOf(StatKey key) => _modifiers.Where(m => m.Key == key).Reverse();

    internal void SetBase(StatKey key, double? value)
    {
        if (value is { } v)
        {
            _base[key] = v;
        }
        else
        {
            _base.Remove(key);
        }
    }

    internal void AddModifier(Modifier modifier) => _modifiers.Add(modifier);

    internal void InsertModifier(int index, Modifier modifier) => _modifiers.Insert(index, modifier);

    internal int RemoveModifier(long id)
    {
        var index = _modifiers.FindIndex(m => m.Id == id);
        if (index >= 0)
        {
            _modifiers.RemoveAt(index);
        }

        return index;
    }
}
