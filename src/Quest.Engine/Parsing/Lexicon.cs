using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Packs;

namespace Quest.Engine.Parsing;

/// <summary>The words the parser knows, built from pack data so packs can add verbs and words.</summary>
public sealed class Lexicon
{
    public static readonly Id FillerList = Id.Of("base", "filler");
    public static readonly Id ArticleList = Id.Of("base", "articles");
    public static readonly Id AllList = Id.Of("base", "all");
    public static readonly Id ExceptList = Id.Of("base", "except");

    private static readonly string[] DefaultPrepositions =
    [
        "in", "into", "inside", "on", "onto", "upon", "under", "beneath", "with", "using", "to", "from", "about",
        "at", "through", "behind", "over", "across", "towards", "toward", "off", "out of", "for", "by",
    ];

    private readonly Dictionary<string, VerbDefinition> _verbPhrases = new(StringComparer.Ordinal);
    private readonly HashSet<string> _knownWords = new(StringComparer.Ordinal);

    public Lexicon(
        IEnumerable<VerbDefinition> verbs,
        IEnumerable<string> filler,
        IEnumerable<string> articles,
        IEnumerable<string> allWords,
        IEnumerable<string> exceptWords)
    {
        foreach (var verb in verbs)
        {
            foreach (var phrase in verb.Words)
            {
                _verbPhrases[Normalise(phrase)] = verb;
            }
        }

        Filler = [.. filler.Select(Tokens).Where(t => t.Length > 0).OrderByDescending(t => t.Length)];
        Articles = new HashSet<string>(articles, StringComparer.Ordinal);
        AllWords = new HashSet<string>(allWords, StringComparer.Ordinal);
        Except = [.. exceptWords.Select(Tokens).OrderByDescending(t => t.Length)];
        Prepositions = [.. DefaultPrepositions.Select(Tokens).OrderByDescending(t => t.Length)];
        LongestVerbPhrase = _verbPhrases.Keys.Select(k => k.Split(' ').Length).DefaultIfEmpty(1).Max();
    }

    public IReadOnlyList<string[]> Filler { get; }

    public IReadOnlySet<string> Articles { get; }

    public IReadOnlySet<string> AllWords { get; }

    public IReadOnlyList<string[]> Except { get; }

    public IReadOnlyList<string[]> Prepositions { get; }

    public int LongestVerbPhrase { get; }

    public IEnumerable<VerbDefinition> Verbs => _verbPhrases.Values.Distinct();

    public static Lexicon From(GameContent content) =>
        new(
            content.Verbs.Values,
            content.Words(FillerList),
            content.Words(ArticleList),
            content.Words(AllList),
            content.Words(ExceptList));

    public bool TryVerb(string phrase, out VerbDefinition verb) => _verbPhrases.TryGetValue(phrase, out verb!);

    public bool IsVerbStart(IReadOnlyList<string> tokens, int index) =>
        MatchVerb(tokens, index, out _, out _) || Directions.TryParse(tokens[index], out _);

    /// <summary>Longest verb phrase starting at <paramref name="index"/>.</summary>
    public bool MatchVerb(IReadOnlyList<string> tokens, int index, out VerbDefinition verb, out int length)
    {
        for (length = Math.Min(LongestVerbPhrase, tokens.Count - index); length > 0; length--)
        {
            if (_verbPhrases.TryGetValue(string.Join(' ', tokens.Skip(index).Take(length)), out verb!))
            {
                return true;
            }
        }

        verb = null!;
        return false;
    }

    /// <summary>Teaches the lexicon nouns and adjectives that exist in the world (items, people, places).</summary>
    public void Learn(IEnumerable<string> words)
    {
        foreach (var word in words)
        {
            foreach (var token in Tokens(word))
            {
                _knownWords.Add(token);
            }
        }
    }

    public bool Knows(string word) =>
        _knownWords.Contains(word) || _verbPhrases.ContainsKey(word) || Articles.Contains(word)
        || AllWords.Contains(word) || Directions.TryParse(word, out _) || Prepositions.Any(p => p.Length == 1 && p[0] == word)
        || Pronouns.IsPronoun(word);

    public static string Normalise(string text) => string.Join(' ', Tokens(text));

    public static string[] Tokens(string text) =>
        text.ToLowerInvariant().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
}

public static class Pronouns
{
    public static bool IsPronoun(string word) => word is "it" or "them" or "him" or "her" or "they" or "those";

    public static bool IsAnimate(string word) => word is "him" or "her";

    public static bool IsPlural(string word) => word is "them" or "they" or "those";
}
