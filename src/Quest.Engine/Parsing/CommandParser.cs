using Quest.Engine.Content;

namespace Quest.Engine.Parsing;

/// <summary>Builds a <see cref="CommandFrame"/> from one command's tokens.</summary>
public sealed class CommandParser(Lexicon lexicon)
{
    private static readonly string[][] SlotPatterns =
    [
        ["in", "my", "left", "hand"], ["in", "my", "right", "hand"],
        ["with", "my", "left", "hand"], ["with", "my", "right", "hand"],
        ["in", "my", "armoured", "left", "hand"], ["in", "my", "armoured", "right", "hand"],
        ["in", "my", "hand"], ["in", "my", "hands"], ["from", "my", "pack"], ["from", "my", "inventory"],
    ];

    private static readonly string[] ExampleVerbs = ["look", "examine", "take", "go", "inventory"];

    public ParseResult Parse(IReadOnlyList<string> tokens)
    {
        if (tokens.Count == 0)
        {
            return ParseResult.Fail("I beg your pardon?");
        }

        var text = string.Join(' ', tokens);
        VerbDefinition verb;
        string verbWord;
        List<string> rest;

        if (tokens.Count > 2 && tokens[^1] is "up" or "down" or "out" or "on" or "off"
            && lexicon.TryVerb($"{tokens[0]} {tokens[^1]}", out var split))
        {
            // Split phrasal verbs: "pick the lamp up", "put the torch out".
            verb = split;
            verbWord = $"{tokens[0]} {tokens[^1]}";
            rest = [.. tokens.Skip(1).Take(tokens.Count - 2)];
        }
        else if (lexicon.MatchVerb(tokens, 0, out var matched, out var length))
        {
            verb = matched;
            verbWord = string.Join(' ', tokens.Take(length));
            rest = [.. tokens.Skip(length)];
        }
        else if (Directions.TryParse(tokens[0], out var bare) && tokens.Count == 1)
        {
            return lexicon.TryVerb("go", out var go)
                ? ParseResult.Ok(new CommandFrame(go.Id, tokens[0]) { Direction = bare, Text = text })
                : ParseResult.Fail("You can't go anywhere in this story.");
        }
        else
        {
            return ParseResult.Fail(UnknownVerb(tokens[0]));
        }

        var hints = ExtractSlotHints(rest);
        var frame = new CommandFrame(verb.Id, verbWord) { Text = text, Hints = hints };

        // Verbs that take free text ("save my game") keep the words as they are.
        if (verb.Takes == ObjectRule.Topic)
        {
            return ParseResult.Ok(frame with { Topic = rest.Count > 0 ? string.Join(' ', rest) : null });
        }

        // "about ..." is a free-text topic, whatever the verb.
        var about = rest.IndexOf("about");
        if (about >= 0)
        {
            var topic = rest.Skip(about + 1).Where(w => !lexicon.Articles.Contains(w)).ToList();
            frame = frame with { Topic = topic.Count > 0 ? string.Join(' ', topic) : null };
            rest = rest.Take(about).ToList();
        }

        // "ask her name", "ask the smith's name", "ask the smith for their name".
        else if (verb.Id.Name == "ask" && rest.Count > 1 && rest[^1] == "name")
        {
            rest.RemoveAt(rest.Count - 1);
            if (rest.Count > 1 && Possessives.ContainsKey(rest[^1]))
            {
                rest.RemoveAt(rest.Count - 1);
            }

            if (rest.Count > 1 && rest[^1] == "for")
            {
                rest.RemoveAt(rest.Count - 1);
            }

            rest[^1] = Possessives.GetValueOrDefault(rest[^1])
                ?? (rest[^1].EndsWith("'s", StringComparison.Ordinal) || rest[^1].EndsWith("’s", StringComparison.Ordinal) ? rest[^1][..^2] : rest[^1]);
            frame = frame with { Topic = "name" };
        }

        if (TakeDirection(rest, verb) is { } direction)
        {
            frame = frame with { Direction = direction };
        }

        var segments = SplitPrepositions(rest);
        NounPhrase? obj = null;
        var prepositions = new List<PrepositionPhrase>();
        foreach (var (preposition, words) in segments)
        {
            if (words.Count == 0)
            {
                if (preposition is not null && verb.Takes != ObjectRule.Direction)
                {
                    return ParseResult.Fail($"{Capitalise(verbWord)} {preposition} what?");
                }

                continue;
            }

            var phrase = ParseNounPhrase(words, out var unknown);
            if (unknown is not null)
            {
                return ParseResult.Fail($"I don't know the word \"{unknown}\".");
            }

            if (preposition is null)
            {
                obj = phrase;
            }
            else
            {
                prepositions.Add(new PrepositionPhrase(preposition, phrase));
            }
        }

        frame = frame with { DirectObject = obj, Prepositions = prepositions };
        if (hints.Count > 0 && frame.DirectObject is { IsSingle: true } single)
        {
            frame = frame with { DirectObject = single with { Items = [single.Items[0] with { SlotHint = hints[0] }] } };
        }

        return Check(frame, verb);
    }

    private static readonly Dictionary<string, string> Possessives = new(StringComparer.Ordinal)
    {
        ["his"] = "him",
        ["her"] = "her",
        ["their"] = "them",
        ["its"] = "it",
    };

    private static ParseResult Check(CommandFrame frame, VerbDefinition verb)
    {
        var verbWord = Capitalise(frame.VerbWord);
        switch (verb.Takes)
        {
            case ObjectRule.Required when frame.DirectObject is null && frame.Topic is null && frame.Prepositions.Count == 0:
                return ParseResult.Fail($"{verbWord} what?");
            case ObjectRule.Direction when frame.Direction is null && frame.DirectObject is null && frame.Prepositions.Count == 0:
                return ParseResult.Fail($"Which way do you want to {frame.VerbWord}?");
            default:
                return ParseResult.Ok(frame);
        }
    }

    private static Direction? TakeDirection(List<string> words, VerbDefinition verb)
    {
        if (words.Count == 0)
        {
            return null;
        }

        // A lone word may be a weak direction ("go in"); otherwise only a strong final one counts.
        var last = words[^1];
        if (Directions.TryParse(last, out var direction)
            && (words.Count == 1 || !Directions.IsWeak(last) || verb.Takes == ObjectRule.Direction))
        {
            words.RemoveAt(words.Count - 1);
            if (words.Count > 0 && words[^1] is "to" or "towards" or "the")
            {
                words.RemoveAt(words.Count - 1);
            }

            return direction;
        }

        // "build a wall north with the logs": a strong direction just before the instrument.
        for (var i = 0; i < words.Count - 1; i++)
        {
            if (words[i + 1] is "with" or "using" && Directions.TryParse(words[i], out var middle) && !Directions.IsWeak(words[i]))
            {
                words.RemoveAt(i);
                if (i > 0 && words[i - 1] is "to" or "towards")
                {
                    words.RemoveAt(i - 1);
                }

                return middle;
            }
        }

        return null;
    }

    private static List<string> ExtractSlotHints(List<string> words)
    {
        var hints = new List<string>();
        foreach (var pattern in SlotPatterns)
        {
            for (var i = 0; i <= words.Count - pattern.Length; i++)
            {
                if (InputNormaliser.Matches(words, i, pattern))
                {
                    hints.Add(string.Join(' ', pattern.Skip(2).Where(w => w != "armoured")));
                    words.RemoveRange(i, pattern.Length);
                    break;
                }
            }
        }

        // "armoured" and other descriptions of yourself are kept as hints too, but never block parsing.
        return hints;
    }

    private List<(string? Preposition, List<string> Words)> SplitPrepositions(List<string> words)
    {
        var segments = new List<(string?, List<string>)> { (null, []) };
        for (var i = 0; i < words.Count;)
        {
            var preposition = lexicon.Prepositions.FirstOrDefault(p => InputNormaliser.Matches(words, i, p));
            if (preposition is not null)
            {
                segments.Add((string.Join(' ', preposition), []));
                i += preposition.Length;
                continue;
            }

            segments[^1].Item2.Add(words[i]);
            i++;
        }

        return segments;
    }

    private NounPhrase ParseNounPhrase(List<string> words, out string? unknown)
    {
        unknown = null;
        var exceptAt = -1;
        var exceptLength = 0;
        for (var i = 0; i < words.Count && exceptAt < 0; i++)
        {
            if (lexicon.Except.FirstOrDefault(e => InputNormaliser.Matches(words, i, e)) is { } except)
            {
                exceptAt = i;
                exceptLength = except.Length;
            }
        }

        var main = exceptAt >= 0 ? words.Take(exceptAt).ToList() : words;
        var all = main.Count > 0 && main.All(w => lexicon.AllWords.Contains(w) || lexicon.Articles.Contains(w) || w is "of" or "the");
        var items = all ? [] : ParseItems(main, ref unknown);
        var excepts = exceptAt >= 0 ? ParseItems(words.Skip(exceptAt + exceptLength).ToList(), ref unknown) : [];
        return new NounPhrase(items, all) { Except = excepts };
    }

    private List<NounItem> ParseItems(List<string> words, ref string? unknown)
    {
        var items = new List<NounItem>();
        var current = new List<string>();

        void End(ref string? unknownWord)
        {
            var meaningful = current.Where(w => !lexicon.Articles.Contains(w) && w != "of").ToList();
            if (meaningful.Count > 0)
            {
                var head = meaningful[^1];
                if (unknownWord is null && !Pronouns.IsPronoun(head) && !lexicon.Knows(head) && !meaningful.Any(lexicon.Knows))
                {
                    unknownWord = head;
                }

                // Adjectives the game doesn't know can't matter, so they are dropped.
                var adjectives = meaningful.Take(meaningful.Count - 1).Where(lexicon.Knows).ToList();
                items.Add(new NounItem(head, adjectives, string.Join(' ', meaningful))
                {
                    Pronoun = Pronouns.IsPronoun(head) ? head : null,
                });
            }

            current.Clear();
        }

        foreach (var word in words)
        {
            if (word is "," or "and")
            {
                End(ref unknown);
            }
            else
            {
                current.Add(word);
            }
        }

        End(ref unknown);
        return items;
    }

    private string UnknownVerb(string word)
    {
        var examples = string.Join(", ", ExampleVerbs.Where(v => lexicon.TryVerb(v, out _)));
        return lexicon.Knows(word)
            ? $"I don't understand that sentence. Try starting with a verb, like {examples}."
            : $"I don't know how to \"{word}\". Try a verb such as {examples}, or type HELP.";
    }

    private static string Capitalise(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
