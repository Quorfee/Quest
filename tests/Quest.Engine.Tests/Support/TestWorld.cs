using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Time;

namespace Quest.Engine.Tests.Support;

/// <summary>A bare world with the core stats, for unit tests that don't need a pack.</summary>
internal sealed class TestWorld
{
    public TestWorld()
    {
        Events = new EventBus();
        World = new WorldState(Events, new GameClock(Events, GameTime.At(1, 8)));
        Catalogue = new StatCatalogue(CoreStatDefinitions());
        Ledger = new Ledger.Ledger(World, Catalogue);
        Handlers = new HandlerRegistry();
        Stats = new StatService(World, Catalogue, Handlers);
    }

    public EventBus Events { get; }

    public WorldState World { get; }

    public StatCatalogue Catalogue { get; }

    public Ledger.Ledger Ledger { get; }

    public HandlerRegistry Handlers { get; }

    public StatService Stats { get; }

    public Entity Spawn(string name = "you", EntityKind kind = EntityKind.Player) =>
        Ledger.Spawn(kind, name, EntityId.None, Cause.Of("test"));

    public static IEnumerable<StatDefinition> CoreStatDefinitions()
    {
        foreach (var id in CoreStats.All)
        {
            var (group, kind, def, min, max) = id.Name switch
            {
                "hunger" or "thirst" or "fatigue" => (StatGroup.Temporal, StatKind.Meter, 0.0, 0.0, 100.0),
                "health" or "warmth" => (StatGroup.Temporal, StatKind.Meter, 100.0, 0.0, 100.0),
                "copper" or "silver" => (StatGroup.Fiscal, StatKind.Coin, 0.0, 0.0, double.MaxValue),
                "respect" or "obligation" => (StatGroup.Fiscal, StatKind.Relationship, 0.0, -100.0, 100.0),
                "intelligence" or "wisdom" => (StatGroup.Mental, StatKind.Attribute, 10.0, 1.0, 30.0),
                _ => (StatGroup.Physical, StatKind.Attribute, 10.0, 1.0, 30.0),
            };
            yield return new StatDefinition { Id = id, Name = id.Name, Group = group, Kind = kind, Default = def, Min = min, Max = max };
        }
    }
}
