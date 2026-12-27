using System.Globalization;
using System.Reflection;
using System.Text;

namespace Quest.Engine.Runtime;

/// <summary>
/// A playtester's notes: "feedback the wolf is too strong" adds the words to a text file on their own
/// device, with where they were in the story and the last few turns, so whoever reads it can see what
/// happened. Nothing is sent anywhere: the player passes the file on, or doesn't.
/// </summary>
public sealed class Feedback(GameSession game)
{
    /// <summary>The usual name for the file.</summary>
    public const string FileName = "quest-feedback.txt";

    /// <summary>What each note in the file begins with.</summary>
    private const string Mark = "=== Note, ";

    private const string Word = "feedback";
    private const int Turns = 10;

    private readonly Queue<(string Line, string Reply)> _turns = new();

    /// <summary>The file notes go in. Front ends set it; without one, notes can't be kept.</summary>
    public string? Path { get; set; }

    /// <summary>How to pass the file on, said once a note is kept, if the front end has more to say than where it is.</summary>
    public string? Next { get; set; }

    /// <summary>How many notes are in a file.</summary>
    public static int Count(string path) =>
        File.Exists(path) ? File.ReadLines(path).Count(l => l.StartsWith(Mark, StringComparison.Ordinal)) : 0;

    /// <summary>Adds a note. Returns null if it was kept, otherwise why it wasn't.</summary>
    public string? Add(string note)
    {
        ArgumentNullException.ThrowIfNull(note);
        if (Path is null)
        {
            return "There's nowhere to keep notes here.";
        }

        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.AppendAllText(Path, Entry(note.Trim()));
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "Your note couldn't be written down: the file won't open.";
        }
    }

    internal void Remember(string line, string reply)
    {
        _turns.Enqueue((line, reply));
        while (_turns.Count > Turns)
        {
            _turns.Dequeue();
        }
    }

    /// <summary>
    /// Takes a line that is a note. Notes are taken whole, before the parser splits a line at its full
    /// stops, and take no game time.
    /// </summary>
    internal bool Take(string line, GameOutput output)
    {
        if (!line.StartsWith(Word, StringComparison.OrdinalIgnoreCase) || (line.Length > Word.Length && char.IsLetterOrDigit(line[Word.Length])))
        {
            return false;
        }

        var note = line[Word.Length..].Trim(' ', ':', ',');
        if (note.Length == 0)
        {
            output.Notice("Say what you think after the word, such as: feedback the wolf is too strong. It's kept on this device with your last few turns, and goes nowhere unless you send it.");
        }
        else if (Add(note) is { } problem)
        {
            output.Error(problem);
        }
        else
        {
            output.Notice($"(Noted, thank you. {Next ?? $"Your notes are in {Path}."})");
        }

        return true;
    }

    private string Entry(string note)
    {
        var version = typeof(Feedback).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"{Mark}{DateTime.Now:yyyy-MM-dd HH:mm}, Quest {version} ===");
        text.AppendLine();
        text.AppendLine(note);
        text.AppendLine();
        text.AppendLine("--- The last few turns ---");
        foreach (var (line, reply) in _turns)
        {
            text.AppendLine();
            text.AppendLine(CultureInfo.InvariantCulture, $"> {line}");
            text.AppendLine(reply);
        }

        text.AppendLine();
        text.AppendLine(game.Debug.Dump());
        text.AppendLine();
        return text.ToString();
    }
}
