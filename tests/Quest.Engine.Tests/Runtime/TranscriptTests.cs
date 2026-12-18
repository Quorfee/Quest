using System.Globalization;
using System.Text;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

/// <summary>
/// Golden transcripts: each file in Transcripts/ is a whole session, commands and replies. The test
/// replays the commands and expects the same words back. To accept a deliberate change, run the tests
/// with QUEST_ACCEPT_TRANSCRIPTS=1 and review the diff; a mismatch also writes a .actual file to compare.
/// </summary>
public class TranscriptTests
{
    private static readonly string Folder = Path.Combine(Repo.Root, "tests", "Quest.Engine.Tests", "Transcripts");

    public static TheoryData<string> Files() => [.. Directory.GetFiles(Folder, "*.txt").Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Files))]
    public void Replays_exactly(string file)
    {
        var path = Path.Combine(Folder, file);
        var expected = File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);
        var actual = Replay(expected);
        if (actual == expected)
        {
            File.Delete(path + ".actual");
            return;
        }

        if (Environment.GetEnvironmentVariable("QUEST_ACCEPT_TRANSCRIPTS") == "1")
        {
            File.WriteAllText(path, actual);
            return;
        }

        File.WriteAllText(path + ".actual", actual);
        var line = FirstDifference(expected, actual);
        Assert.Fail($"{file} differs from line {line}. Compare it with {file}.actual, and if the change is right run with QUEST_ACCEPT_TRANSCRIPTS=1.");
    }

    /// <summary>Plays the commands in a transcript and writes the session in the same format.</summary>
    internal static string Replay(string transcript)
    {
        var lines = transcript.Split('\n');
        var header = lines.TakeWhile(l => l.StartsWith('#')).ToList();
        string Setting(string key) =>
            header.Select(h => h.TrimStart('#', ' ')).FirstOrDefault(h => h.StartsWith(key + ":", StringComparison.Ordinal))?[(key.Length + 1)..].Trim()
            ?? throw new InvalidDataException($"A transcript needs a '# {key}:' line.");

        var content = PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), Setting("story"));
        var game = new GameSession(content, int.Parse(Setting("seed"), CultureInfo.InvariantCulture));
        var output = new StringBuilder();
        foreach (var h in header)
        {
            output.Append(h).Append('\n');
        }

        output.Append('\n').Append(game.Begin().Text).Append('\n');
        foreach (var command in lines.Where(l => l.StartsWith("> ", StringComparison.Ordinal)).Select(l => l[2..]))
        {
            output.Append("\n> ").Append(command).Append('\n');
            var reply = game.Submit(command).Text;
            if (reply.Length > 0)
            {
                output.Append(reply).Append('\n');
            }
        }

        return output.ToString();
    }

    private static int FirstDifference(string a, string b)
    {
        var left = a.Split('\n');
        var right = b.Split('\n');
        for (var i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            if (left[i] != right[i])
            {
                return i + 1;
            }
        }

        return Math.Min(left.Length, right.Length) + 1;
    }
}
