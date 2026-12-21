using Quest.Engine.Core;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>PICTURES ON or OFF: whether the front ends show a picture of each place.</summary>
internal sealed class PictureVerbs : IEngineModule
{
    public void Register(HandlerRegistry registry) =>
        registry.Register<IVerbHandler>(BuiltIns.Base("pictures"), new Verb(Pictures));

    private static void Pictures(ActionContext c)
    {
        var words = (c.Frame.Topic ?? string.Empty).ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var pictures = c.Game.Pictures;
        pictures.Enabled = words.Contains("off") || words.Contains("no") ? false
            : words.Contains("on") || words.Contains("yes") ? true
            : !pictures.Enabled;
        c.Say(pictures.Enabled ? "Pictures on: each place you come to is shown as well as told." : "Pictures off: words only.");
    }
}
