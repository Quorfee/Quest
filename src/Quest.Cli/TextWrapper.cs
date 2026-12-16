using System.Text;

namespace Quest.Cli;

/// <summary>Word-wraps prose to a width, keeping paragraph breaks and never splitting a word that fits.</summary>
internal static class TextWrapper
{
    public static IEnumerable<string> Wrap(string text, int width)
    {
        width = Math.Max(20, width);
        foreach (var paragraph in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (paragraph.Length == 0)
            {
                yield return string.Empty;
                continue;
            }

            var line = new StringBuilder();
            foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.Length > 0 && line.Length + 1 + word.Length > width)
                {
                    yield return line.ToString();
                    line.Clear();
                }

                // A word longer than the line is broken rather than overflowing.
                var rest = word;
                while (rest.Length > width)
                {
                    if (line.Length > 0)
                    {
                        yield return line.ToString();
                        line.Clear();
                    }

                    yield return rest[..width];
                    rest = rest[width..];
                }

                if (line.Length > 0)
                {
                    line.Append(' ');
                }

                line.Append(rest);
            }

            yield return line.ToString();
        }
    }
}
