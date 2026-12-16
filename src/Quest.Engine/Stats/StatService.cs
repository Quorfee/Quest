using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;

namespace Quest.Engine.Stats;

/// <summary>Reads current stat values, evaluating conditional modifiers through named condition handlers.</summary>
public sealed class StatService(WorldState world, StatCatalogue catalogue, HandlerRegistry handlers)
{
    public StatCatalogue Catalogue { get; } = catalogue;

    public double Value(EntityId entity, StatKey key) =>
        world[entity].Stats.ValueOf(key, Catalogue[key.Stat], m => IsActive(entity, m));

    public double Value(EntityId entity, Id stat, EntityId towards) => Value(entity, new StatKey(stat, towards));

    /// <summary>The attribute modifier used by dice rolls and learning: 0 at the default, ±1 per 2 points.</summary>
    public int Bonus(EntityId entity, Id stat)
    {
        var definition = Catalogue[stat];
        return (int)Math.Floor((Value(entity, stat) - definition.Default) / 2);
    }

    /// <summary>The active modifiers on a stat that pull it below or above its base, newest first, for narration.</summary>
    public IEnumerable<Modifier> Explain(EntityId entity, StatKey key) =>
        world[entity].Stats.ModifiersOf(key).Where(m => IsActive(entity, m));

    private bool IsActive(EntityId entity, Modifier modifier) =>
        modifier.Duration.Kind != DurationKind.Conditional
        || handlers.Resolve<IConditionHandler>(modifier.Duration.Condition).IsMet(world, entity);
}
