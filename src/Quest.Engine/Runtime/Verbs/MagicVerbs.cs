using Quest.Engine.Core;
using Quest.Engine.Parsing;
using Quest.Engine.State;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>Speaking a spell: CAST KARO VELIN ON THE WOLF, or CAST ... ON THE SWORD FROM THE AXE.</summary>
internal sealed class MagicVerbs : IEngineModule
{
    private static readonly string[] Self = ["me", "myself", "self", "yourself"];

    public void Register(HandlerRegistry registry)
    {
        registry.Register<IVerbHandler>(BuiltIns.Base("cast"), new Verb(Cast));
    }

    private static void Cast(ActionContext c)
    {
        var game = c.Game;
        var words = (c.Frame.Topic ?? string.Empty).ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (words.Count == 0)
        {
            c.Fail("Cast what? Speak the words of power: CAST <words> ON <target>. Your JOURNAL keeps the words you know.");
            return;
        }

        var on = words.FindIndex(w => w is "on" or "at" or "upon" or "into");
        var from = words.FindIndex(w => w is "from");
        var spellEnd = new[] { on, from, words.Count }.Where(i => i >= 0).Min();
        var spellWords = words[..spellEnd];
        var targetWords = on >= 0 ? words[(on + 1)..(from > on ? from : words.Count)] : [];
        var sourceWords = from >= 0 ? words[(from + 1)..(on > from ? on : words.Count)] : [];

        var (spell, problem) = game.Magic.Parse(spellWords);
        if (spell is null)
        {
            c.Fail(problem!);
            return;
        }

        var target = Find(c, targetWords) ?? (c.Failed ? null : c.Actor);
        if (c.Failed || target is null)
        {
            return;
        }

        Entity? source = null;
        if (sourceWords.Count > 0)
        {
            source = Find(c, sourceWords);
            if (source is null)
            {
                return;
            }
        }

        game.Magic.Cast(c, spell, target, source);
    }

    /// <summary>The thing or being named by some words, or the caster for "me".</summary>
    private static Entity? Find(ActionContext c, List<string> words)
    {
        words = [.. words.Where(w => w is not ("the" or "a" or "an"))];
        if (words.Count == 0)
        {
            return null;
        }

        if (words.Count == 1 && Self.Contains(words[0]))
        {
            return c.Actor;
        }

        var phrase = new NounPhrase([new NounItem(words[^1], words[..^1], string.Join(' ', words))]);
        return c.Resolve(phrase) is [var found] ? c.EntityOf(found) : null;
    }
}
