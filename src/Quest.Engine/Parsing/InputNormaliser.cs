using System.Text;

namespace Quest.Engine.Parsing;

/// <summary>
/// Turns a typed line into separate commands of clean tokens: lower case, punctuation removed,
/// filler words stripped, and chains ("n, n, take lamp then light it") split apart.
/// </summary>
public sealed class InputNormaliser(Lexicon lexicon)
{
    private const string Break = ".";

    public IReadOnlyList<IReadOnlyList<string>> Split(string line)
    {
        var tokens = StripFiller(Tokenise(line));
        var commands = new List<IReadOnlyList<string>>();
        var current = new List<string>();

        void Flush()
        {
            if (current.Count > 0)
            {
                commands.Add(current);
                current = [];
            }
        }

        for (var i = 0; i < tokens.Count; i++)
        {
            var token = tokens[i];
            if (token is Break or "then")
            {
                Flush();
                continue;
            }

            // "and" or a comma splits commands only when a new verb follows; otherwise it joins nouns.
            if (token is "," or "and" && i + 1 < tokens.Count)
            {
                var next = i + 1;
                while (next < tokens.Count && tokens[next] is "," or "and" or "then")
                {
                    next++;
                }

                if (next < tokens.Count && current.Count > 0 && lexicon.IsVerbStart(tokens, next) && !IsNounContinuation(current, tokens, next))
                {
                    Flush();
                    i = next - 1;
                    continue;
                }
            }

            if (token != "," || current.Count > 0)
            {
                current.Add(token);
            }
        }

        Flush();
        return commands;
    }

    /// <summary>
    /// Lower-cases and splits into words, turning sentence punctuation into breaks and commas into
    /// their own token. Hyphens and apostrophes inside words are kept.
    /// </summary>
    public static List<string> Tokenise(string line)
    {
        var tokens = new List<string>();
        var word = new StringBuilder();

        void End()
        {
            if (word.Length > 0)
            {
                tokens.Add(word.ToString().Trim('\'', '-'));
                if (tokens[^1].Length == 0)
                {
                    tokens.RemoveAt(tokens.Count - 1);
                }

                word.Clear();
            }
        }

        foreach (var c in line.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c) || c is '\'' or '-' or '’')
            {
                word.Append(c == '’' ? '\'' : c);
            }
            else if (c is ',')
            {
                End();
                tokens.Add(",");
            }
            else if (c is '.' or ';' or '!' or '?')
            {
                End();
                tokens.Add(Break);
            }
            else
            {
                End();
            }
        }

        End();
        return tokens;
    }

    private List<string> StripFiller(List<string> tokens)
    {
        var result = new List<string>(tokens.Count);
        for (var i = 0; i < tokens.Count;)
        {
            var filler = lexicon.Filler.FirstOrDefault(f => Matches(tokens, i, f));
            if (filler is not null)
            {
                i += filler.Length;
                continue;
            }

            result.Add(tokens[i]);
            i++;
        }

        return result;
    }

    // "take the lamp and rope": "rope" is not a verb, but "take club and light" is ambiguous; prefer
    // a new command only if the word after the verb isn't a preposition-led continuation of nouns.
    private static bool IsNounContinuation(List<string> current, List<string> tokens, int next) =>
        current.Count == 0 || (tokens[next] is "all" or "everything");

    internal static bool Matches(IReadOnlyList<string> tokens, int index, string[] phrase)
    {
        if (index + phrase.Length > tokens.Count)
        {
            return false;
        }

        for (var j = 0; j < phrase.Length; j++)
        {
            if (tokens[index + j] != phrase[j])
            {
                return false;
            }
        }

        return true;
    }
}
