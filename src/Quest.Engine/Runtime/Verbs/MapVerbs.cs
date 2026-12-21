using Quest.Engine.Core;
using Quest.Engine.Mapping;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>MAP: the places around you, or MAP ISLAND for the whole island as far as you've seen it.</summary>
internal sealed class MapVerbs : IEngineModule
{
    private static readonly string[] IslandWords = ["island", "isle", "overland", "world", "country", "land", "all", "whole"];

    public void Register(HandlerRegistry registry) =>
        registry.Register<IVerbHandler>(BuiltIns.Base("map"), new Verb(Map));

    private static void Map(ActionContext c)
    {
        var topic = c.Frame.Topic ?? string.Empty;
        var wantsIsland = IslandWords.Any(w => topic.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(w, StringComparer.OrdinalIgnoreCase));
        var map = c.Game.Maps.Build(wantsIsland ? MapScale.Overland : MapScale.Local);
        if (wantsIsland && map.Overland is null)
        {
            c.Output.Notice("(There's no island map in this story, so here are the places around you.)");
        }

        if (map.Local is null && map.Scale == MapScale.Local)
        {
            c.Fail("You have no idea where you are.");
            return;
        }

        c.Output.Map(map);
    }
}
