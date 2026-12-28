using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Runtime.Verbs;
using Quest.Engine.State;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>The engine's own handlers. They register through the same registry packs refer to.</summary>
public static class BuiltIns
{
    public static IReadOnlyList<IEngineModule> Modules { get; } =
    [
        new CoreVerbs(),
        new MovementVerbs(),
        new ItemVerbs(),
        new WorldVerbs(),
        new PeopleVerbs(),
        new MarketVerbs(),
        new StandingVerbs(),
        new MapVerbs(),
        new PictureVerbs(),
        new CreditVerbs(),
        new SkillVerbs(),
        new EquipmentVerbs(),
        new CombatVerbs(),
        new StealthVerbs(),
        new KnowledgeVerbs(),
        new MagicVerbs(),
        new SaveVerbs(),
        new BehavioursModule(),
        new CombatModule(),
        new SystemsModule(),
    ];

    internal static Id Base(string name) => Id.Of("base", name);
}

internal sealed class SystemsModule : IEngineModule
{
    public void Register(HandlerRegistry registry)
    {
        registry.Register<ITurnSystem>(BuiltIns.Base("weather"), new WeatherSystem());
        registry.Register<ITurnSystem>(BuiltIns.Base("shelter"), new ShelterSystem());
        registry.Register<ITurnSystem>(BuiltIns.Base("light-fuel"), new LightFuelSystem());
        registry.Register<ITurnSystem>(BuiltIns.Base("needs"), new NeedsSystem());
        registry.Register<ITurnSystem>(BuiltIns.Base("quests"), new QuestSystem());
        registry.Register<ITurnSystem>(BuiltIns.Base("radiant"), new RadiantSystem());
        registry.Register<ITurnSystem>(BuiltIns.Base("lock-up"), new LockUpSystem());
        registry.Register<ITurnSystem>(BuiltIns.Base("law"), new LawSystem());
        registry.Register<ITurnSystem>(BuiltIns.Base("npc-life"), new NpcLifeSystem());
        registry.Register<ITurnSystem>(BuiltIns.Base("npc-names"), new AcquaintanceSystem());
        registry.Register<IConditionHandler>(BuiltIns.Base("outdoors"), new OutdoorsCondition());
    }
}

/// <summary>True while the entity is out under the sky.</summary>
internal sealed class OutdoorsCondition : IConditionHandler
{
    public bool IsMet(WorldState world, EntityId subject) =>
        world.Find(subject)?.Position is { } p && world.Blocks is { } blocks
        && !Enumerable.Range(2, 7).Any(dz => blocks.IsSolid(p.Offset(0, 0, dz)));
}
