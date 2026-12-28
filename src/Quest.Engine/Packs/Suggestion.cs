using System.Text.RegularExpressions;
using Quest.Engine.Core;

namespace Quest.Engine.Packs;

/// <summary>"Did you mean" for the names pack authors mistype or forget to qualify.</summary>
internal static partial class Suggestion
{
    /// <summary>A sentence to add to an error (with its leading space), or nothing if no name is close.</summary>
    public static string For(string wanted, IEnumerable<string> known) =>
        Closest(wanted, known) is { } close ? $" Did you mean '{close}'?" : string.Empty;

    /// <summary>As <see cref="For(string, IEnumerable{string})"/> for ids, where the usual slip is leaving off the pack.</summary>
    public static string For(Id wanted, IEnumerable<Id> known)
    {
        var all = known.Where(k => !k.IsEmpty).Order().ToList();
        var elsewhere = all.FirstOrDefault(k => k.Name == wanted.Name);
        if (!elsewhere.IsEmpty)
        {
            return $" Did you mean '{elsewhere}'?";
        }

        var close = Closest(wanted.Name, all.OrderBy(k => k.Namespace == wanted.Namespace ? 0 : 1).Select(k => k.Name));
        return close is null ? string.Empty : $" Did you mean '{all.OrderBy(k => k.Namespace == wanted.Namespace ? 0 : 1).First(k => k.Name == close)}'?";
    }

    /// <summary>Says which field is missing or isn't one, in the pack's own spelling, from YamlDotNet's message.</summary>
    public static string? FieldProblem(string message)
    {
        if (MissingRequired().Match(message) is { Success: true } required)
        {
            return $"it needs {required.Groups["fields"].Value}.";
        }

        var match = MissingProperty().Match(message);
        if (!match.Success || typeof(Suggestion).Assembly.GetType(match.Groups["type"].Value) is not { } type)
        {
            return null;
        }

        var fields = type.GetProperties().Where(p => p.CanWrite).Select(p => Namespacing.Hyphenated(p.Name)).Order(StringComparer.Ordinal).ToList();
        var field = match.Groups["field"].Value;
        var hint = For(field, fields);
        return $"there is no field '{field}'.{(hint.Length > 0 ? hint : $" The fields are: {string.Join(", ", fields)}.")}";
    }

    private static string? Closest(string wanted, IEnumerable<string> known)
    {
        // One slip in a short word, two or three in a long one: more than that is a different word.
        var allowed = Math.Clamp(wanted.Length / 3, 1, 3);
        return known
            .Select(k => (Name: k, Distance: Distance(wanted, k)))
            .Where(k => k.Distance <= allowed)
            .OrderBy(k => k.Distance)
            .Select(k => k.Name)
            .FirstOrDefault();
    }

    /// <summary>How many letters to add, drop, change or swap with the next to turn one word into the other.</summary>
    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++)
        {
            for (var j = 0; j <= b.Length; j++)
            {
                if (i == 0 || j == 0)
                {
                    d[i, j] = i + j;
                    continue;
                }

                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
                }
            }
        }

        return d[a.Length, b.Length];
    }

    [GeneratedRegex("Missing properties, (?<fields>.+) in source yaml")]
    private static partial Regex MissingRequired();

    [GeneratedRegex("Property '(?<field>[^']+)' not found on type '(?<type>[^']+)'")]
    private static partial Regex MissingProperty();
}
