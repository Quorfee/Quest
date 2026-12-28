using Quest.Engine.Core;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>CREDITS: the open source work the game is built on, and with CREDITS IN FULL the words of each licence.</summary>
internal sealed class CreditVerbs : IEngineModule
{
    public void Register(HandlerRegistry registry) =>
        registry.Register<IVerbHandler>(BuiltIns.Base("credits"), new Verb(Credits));

    private static void Credits(ActionContext c)
    {
        using var stream = typeof(CreditVerbs).Assembly.GetManifestResourceStream("licences.txt")!;
        using var reader = new StreamReader(stream);
        var parts = reader.ReadToEnd().ReplaceLineEndings("\n").Split("\n" + new string('=', 80) + "\n");
        var full = (c.Frame.Topic ?? string.Empty).Contains("full", StringComparison.OrdinalIgnoreCase);
        foreach (var part in full ? parts : parts[..1])
        {
            foreach (var paragraph in part.Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                c.Say(paragraph);
            }
        }

        if (!full)
        {
            c.Say("CREDITS IN FULL shows the licences themselves.");
        }
    }
}
