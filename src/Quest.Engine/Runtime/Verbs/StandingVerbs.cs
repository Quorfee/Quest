using Quest.Engine.Core;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>Praying at shrines, asking where you stand, and reading your journal.</summary>
internal sealed class StandingVerbs : IEngineModule
{
    public void Register(HandlerRegistry registry)
    {
        registry.Register<IVerbHandler>(BuiltIns.Base("pray"), new Verb(c => c.Game.Factions.Pray(c)));
        registry.Register<IVerbHandler>(BuiltIns.Base("journal"), new Verb(c => c.Say(QuestSystem.Journal(c.Game))));
        registry.Register<IVerbHandler>(BuiltIns.Base("reputation"), new Verb(c => c.Say(c.Game.Factions.Reputation())));
    }
}
