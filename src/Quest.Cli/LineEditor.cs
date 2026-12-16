using System.Text;

namespace Quest.Cli;

/// <summary>
/// Reads a line with editing and history: left and right, Home and End, Backspace and Delete,
/// up and down through earlier commands, Ctrl+U to clear. Falls back to plain ReadLine when input
/// is redirected (scripts, pipes, screen readers that prefer it).
/// </summary>
internal sealed class LineEditor
{
    private readonly List<string> _history = [];

    public IReadOnlyList<string> History => _history;

    public string? ReadLine()
    {
        if (Console.IsInputRedirected || Console.IsOutputRedirected)
        {
            return Remember(Console.ReadLine());
        }

        var buffer = new StringBuilder();
        var cursor = 0;
        var recall = _history.Count;
        var origin = Console.CursorLeft;
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            switch (key.Key)
            {
                case ConsoleKey.Enter:
                    Console.WriteLine();
                    return Remember(buffer.ToString());
                case ConsoleKey.Backspace when cursor > 0:
                    buffer.Remove(--cursor, 1);
                    break;
                case ConsoleKey.Delete when cursor < buffer.Length:
                    buffer.Remove(cursor, 1);
                    break;
                case ConsoleKey.LeftArrow when cursor > 0:
                    cursor--;
                    break;
                case ConsoleKey.RightArrow when cursor < buffer.Length:
                    cursor++;
                    break;
                case ConsoleKey.Home:
                    cursor = 0;
                    break;
                case ConsoleKey.End:
                    cursor = buffer.Length;
                    break;
                case ConsoleKey.UpArrow when recall > 0:
                    Replace(buffer, _history[--recall], ref cursor);
                    break;
                case ConsoleKey.DownArrow when recall < _history.Count:
                    recall++;
                    Replace(buffer, recall < _history.Count ? _history[recall] : string.Empty, ref cursor);
                    break;
                case ConsoleKey.U when key.Modifiers.HasFlag(ConsoleModifiers.Control):
                    Replace(buffer, string.Empty, ref cursor);
                    break;
                case ConsoleKey.D when key.Modifiers.HasFlag(ConsoleModifiers.Control) && buffer.Length == 0:
                    Console.WriteLine();
                    return null;
                default:
                    if (!char.IsControl(key.KeyChar))
                    {
                        buffer.Insert(cursor++, key.KeyChar);
                    }

                    break;
            }

            Redraw(buffer, cursor, origin);
        }
    }

    private static void Replace(StringBuilder buffer, string text, ref int cursor)
    {
        buffer.Clear().Append(text);
        cursor = buffer.Length;
    }

    private static void Redraw(StringBuilder buffer, int cursor, int origin)
    {
        var width = Math.Max(1, Console.BufferWidth - origin - 1);
        var start = Math.Max(0, cursor - width);
        var visible = buffer.ToString(start, Math.Min(width, buffer.Length - start));
        Console.CursorLeft = origin;
        Console.Write(visible.PadRight(width));
        Console.CursorLeft = origin + (cursor - start);
    }

    private string? Remember(string? line)
    {
        if (!string.IsNullOrWhiteSpace(line) && (_history.Count == 0 || _history[^1] != line))
        {
            _history.Add(line);
        }

        return line;
    }
}
