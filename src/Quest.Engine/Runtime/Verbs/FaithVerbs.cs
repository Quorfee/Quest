using Quest.Engine.Core;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>Praying at shrines and asking where you stand.</summary>
internal sealed class FaithVerbs : IEngineModule
{
    public void Register(HandlerRegistry registry)
    {
        registry.Register<IVerbHandler>(BuiltIns.Base("pray"), new Verb(c => c.Game.Factions.Pray(c)));
        registry.Register<IVerbHandler>(BuiltIns.Base("reputation"), new Verb(c => c.Say(c.Game.Factions.Reputation())));
    }
}
