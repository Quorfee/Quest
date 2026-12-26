using Quest.Engine.State;

namespace Quest.Engine.Parsing;

/// <summary>
/// Something the player can refer to right now: an entity, or a feature of the place such as a wall
/// or a tree. The game builds the list from what is visible and reachable.
/// </summary>
public sealed record Referent(string Key, string Name, IReadOnlyList<string> Nouns, IReadOnlyList<string> Adjectives)
{
    public EntityId Entity { get; init; }

    public bool Plural { get; init; }

    public bool Animate { get; init; }

    /// <summary>Its name is a person's own, so it takes no "the".</summary>
    public bool Proper { get; init; }

    /// <summary>"the brass lamp", "Aldric".</summary>
    public string Definite => Proper ? Name : $"the {Name}";

    /// <summary>Where it is held, if held: "left hand", "right hand", "worn".</summary>
    public string? Slot { get; init; }

    /// <summary>Higher wins ties, e.g. things you hold over things on the floor.</summary>
    public int Salience { get; init; }

    public static Referent ForEntity(Entity entity, IReadOnlyList<string> nouns, IReadOnlyList<string> adjectives) =>
        new($"e{entity.Id.Value}", entity.Name, nouns, adjectives) { Entity = entity.Id };

    public bool Matches(NounItem item)
    {
        var nameWords = Name.Split(' ');
        var head = item.Head;
        if (!Nouns.Contains(head) && !nameWords.Contains(head) && !(head.EndsWith('s') && Nouns.Contains(head[..^1])))
        {
            return false;
        }

        return item.Adjectives.All(a => Adjectives.Contains(a) || nameWords.Contains(a) || Nouns.Contains(a));
    }

    public override string ToString() => Name;
}

/// <summary>The outcome of resolving a noun phrase.</summary>
public abstract record Resolution
{
    private Resolution()
    {
    }

    public sealed record Found(IReadOnlyList<Referent> Referents) : Resolution;

    public sealed record Ambiguous(NounItem Item, IReadOnlyList<Referent> Candidates) : Resolution
    {
        public string Question
        {
            get
            {
                var names = Candidates.Select(c => c.Definite).Distinct().ToList();
                var list = names.Count <= 2
                    ? string.Join(" or ", names)
                    : string.Join(", ", names.Take(names.Count - 1)) + " or " + names[^1];
                return $"Which {Item.Head} do you mean, {list}?";
            }
        }
    }

    public sealed record NotFound(string Message) : Resolution;
}

/// <summary>What was mentioned most recently, for "it", "them", "him" and "her".</summary>
public sealed class ParserContext
{
    public IReadOnlyList<Referent> LastMentioned { get; private set; } = [];

    public Referent? LastPerson { get; private set; }

    public void Remember(IReadOnlyList<Referent> referents)
    {
        if (referents.Count == 0)
        {
            return;
        }

        LastMentioned = referents;
        if (referents.LastOrDefault(r => r.Animate) is { } person)
        {
            LastPerson = person;
        }
    }

    public void Forget()
    {
        LastMentioned = [];
        LastPerson = null;
    }
}

/// <summary>
/// Resolves noun phrases against what the player can see and recently mentioned: pronouns, "all"
/// and "all except", adjectives and slot hints. When more than one thing fits it asks rather than guesses.
/// </summary>
public sealed class ReferenceResolver(ParserContext context)
{
    public ParserContext Context { get; } = context;

    /// <param name="phrase">What the player typed.</param>
    /// <param name="scope">Everything that can be referred to now.</param>
    /// <param name="allFilter">Which things "all" means for this verb (take all: things you don't hold).</param>
    public Resolution Resolve(NounPhrase phrase, IReadOnlyList<Referent> scope, Func<Referent, bool>? allFilter = null)
    {
        if (phrase.All)
        {
            var everything = scope.Where(allFilter ?? (_ => true)).ToList();
            foreach (var except in phrase.Except)
            {
                everything.RemoveAll(r => r.Matches(except));
            }

            return new Resolution.Found(everything);
        }

        var found = new List<Referent>();
        foreach (var item in phrase.Items)
        {
            switch (ResolveItem(item, scope))
            {
                case Resolution.Found f:
                    found.AddRange(f.Referents.Where(r => !found.Contains(r)));
                    break;
                case var other:
                    return other;
            }
        }

        return new Resolution.Found(found);
    }

    /// <summary>Folds the answer to a "which do you mean" question into the original noun.</summary>
    public static NounItem Refine(NounItem original, IReadOnlyList<string> answer, Lexicon lexicon)
    {
        var words = answer.Where(w => !lexicon.Articles.Contains(w) && w is not ("one" or "ones")).ToList();
        var adjectives = original.Adjectives.Concat(words.Where(w => w != original.Head)).Distinct().ToList();
        return original with { Adjectives = adjectives, Text = string.Join(' ', adjectives.Append(original.Head)) };
    }

    private Resolution ResolveItem(NounItem item, IReadOnlyList<Referent> scope)
    {
        if (item.Pronoun is { } pronoun)
        {
            return ResolvePronoun(pronoun, scope);
        }

        var candidates = scope.Where(r => r.Matches(item)).ToList();
        if (candidates.Count == 0)
        {
            return new Resolution.NotFound($"You can't see any {item.Text} here.");
        }

        if (candidates.Count == 1)
        {
            return new Resolution.Found(candidates);
        }

        // Narrow down: a slot hint, an exact name, identical things, or one clearly more salient.
        if (item.SlotHint is { } slot && candidates.Where(c => c.Slot == slot).ToList() is [var inHand])
        {
            return new Resolution.Found([inHand]);
        }

        if (candidates.Where(c => string.Equals(c.Name, item.Text, StringComparison.OrdinalIgnoreCase)).ToList() is [var exact])
        {
            return new Resolution.Found([exact]);
        }

        if (candidates.Select(c => c.Name).Distinct().Count() == 1)
        {
            // "logs" means all of them; "log" means one.
            return SaysPlural(item.Head, candidates[0])
                ? new Resolution.Found(candidates)
                : new Resolution.Found([candidates.MaxBy(c => c.Salience)!]);
        }

        var top = candidates.Max(c => c.Salience);
        var best = candidates.Where(c => c.Salience == top).ToList();
        return best.Count == 1 ? new Resolution.Found(best) : new Resolution.Ambiguous(item, candidates);
    }

    /// <summary>The word is a plural of the thing's name: "logs" for a log, "torches" for a torch.</summary>
    private static bool SaysPlural(string head, Referent referent)
    {
        var last = referent.Name.Split(' ')[^1];
        return head != last && (head == last + "s" || head == last + "es" || (last.EndsWith('y') && head == last[..^1] + "ies")
            || (head.EndsWith('s') && referent.Nouns.Contains(head[..^1])));
    }

    private Resolution ResolvePronoun(string pronoun, IReadOnlyList<Referent> scope)
    {
        IReadOnlyList<Referent> meant = Pronouns.IsAnimate(pronoun) && Context.LastPerson is { } person
            ? [person]
            : Context.LastMentioned;
        if (meant.Count == 0)
        {
            return new Resolution.NotFound($"I'm not sure what \"{pronoun}\" refers to.");
        }

        var present = meant.Where(m => scope.Any(s => s.Key == m.Key)).Select(m => scope.First(s => s.Key == m.Key)).ToList();
        return present.Count == 0
            ? new Resolution.NotFound($"You can't see {(meant.Count == 1 ? meant[0].Definite : "them")} here any more.")
            : new Resolution.Found(present);
    }
}
