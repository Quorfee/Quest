using System.Globalization;
using Quest.Engine.Core;
using Quest.Engine.Skills;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>Skills by tree, the perks along them, and choosing one.</summary>
internal sealed class SkillVerbs : IEngineModule
{
    public void Register(HandlerRegistry registry)
    {
        registry.Register<IVerbHandler>(BuiltIns.Base("skills"), new Verb(Skills));
        registry.Register<IVerbHandler>(BuiltIns.Base("perks"), new Verb(Perks));
        registry.Register<IVerbHandler>(BuiltIns.Base("learn"), new Verb(Learn));
    }

    private static void Skills(ActionContext c)
    {
        var game = c.Game;
        var id = c.Actor.Id;
        var trees = game.Content.Skills.Values
            .Select(s => (Skill: s, Level: game.Skills.Level(id, s.Id)))
            .Where(s => s.Level > 0)
            .GroupBy(s => s.Skill.Tree)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToList();
        if (trees.Count == 0)
        {
            c.Say("You haven't practised anything yet. Skills grow as you use them: fight, sneak, dig, build, make, trade.");
            return;
        }

        foreach (var tree in trees)
        {
            var skills = tree.OrderByDescending(s => s.Level).ThenBy(s => s.Skill.Name, StringComparer.Ordinal)
                .Select(s => $"{s.Skill.Name} {N(s.Level)} (of {N(game.Skills.Cap(id, s.Skill.Id))})");
            c.Say($"{Text.Capitalise(tree.Key)}: {Text.List(skills)}.");
        }

        var held = game.Perks.Held(id);
        if (held.Count > 0)
        {
            c.Say($"Perks: {Text.List(held.Select(p => p.Name))}.");
        }

        var unspent = game.Perks.Unspent(id);
        if (unspent > 0)
        {
            c.Output.Notice($"[You have {N(unspent)} perk{(unspent == 1 ? string.Empty : "s")} to choose. Type PERKS.]");
        }
    }

    private static void Perks(ActionContext c)
    {
        var game = c.Game;
        var id = c.Actor.Id;
        var unspent = game.Perks.Unspent(id);
        var available = game.Perks.Available(id);
        c.Say(unspent switch
        {
            0 => "You have no perk to choose just now. Every five levels in a skill earns one.",
            1 => "You have a perk to choose.",
            _ => $"You have {N(unspent)} perks to choose.",
        });

        if (available.Count > 0)
        {
            c.Say("Within reach:");
            foreach (var (perk, skill) in available)
            {
                c.Say($"  {Text.Capitalise(perk.Name)} ({skill.Name} {N(perk.Level)}): {perk.Description}");
            }

            if (unspent > 0)
            {
                c.Output.Notice($"[LEARN {available[0].Perk.Name.ToUpperInvariant()}, for example.]");
            }
        }

        var next = game.Perks.All
            .Where(x => !game.Perks.Has(id, x.Perk.Id) && available.All(a => a.Perk != x.Perk)
                && game.Skills.Level(id, x.Skill.Id) > 0 && x.Perk.Requires.All(r => game.Perks.Has(id, r)))
            .OrderBy(x => x.Perk.Level - game.Skills.Level(id, x.Skill.Id))
            .Take(3)
            .Select(x => $"{x.Perk.Name} at {x.Skill.Name} {N(x.Perk.Level)}")
            .ToList();
        if (next.Count > 0)
        {
            c.Say($"Coming: {Text.List(next)}.");
        }

        var held = game.Perks.Held(id);
        if (held.Count > 0)
        {
            c.Say($"Yours: {Text.List(held.Select(p => p.Name))}.");
        }
    }

    private static void Learn(ActionContext c)
    {
        var game = c.Game;
        var words = c.Frame.Topic ?? c.Frame.DirectObject?.Text;
        if (string.IsNullOrWhiteSpace(words))
        {
            c.Fail("Learn what? PERKS lists the perks within reach.");
            return;
        }

        if (FindPerk(game, words) is not { } perk)
        {
            c.Fail($"There's no perk called \"{words}\". PERKS lists those within reach.");
            return;
        }

        if (game.Perks.WhyNot(c.Actor.Id, perk.Id) is { } why)
        {
            c.Fail(why);
            return;
        }

        game.Perks.Take(c.Actor.Id, perk.Id, c.Cause($"you take the {perk.Name} perk"));
        c.Elapsed = TimeSpan.Zero;
        c.Say($"You have {perk.Name}. {perk.Description}");
    }

    /// <summary>A perk by its name, id, or the words of its name in any order.</summary>
    internal static PerkDefinition? FindPerk(GameSession game, string words)
    {
        var wanted = Normalise(words);
        var all = game.Perks.All.Select(x => x.Perk).ToList();
        return all.FirstOrDefault(p => Normalise(p.Name) == wanted || p.Id.Name == wanted.Replace(' ', '-'))
            ?? all.FirstOrDefault(p => wanted.Split(' ').All(w => Normalise(p.Name).Split(' ').Contains(w)));
    }

    private static string Normalise(string text) =>
        string.Join(' ', text.ToLowerInvariant().Replace('-', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w is not ("the" or "perk")));

    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
}
