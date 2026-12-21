using Quest.Engine.Mapping;
using Quest.Engine.Runtime;

namespace Quest.Cli;

/// <summary>
/// Writes game output to a terminal in a 1980s style: wrapped text, place names in capitals and
/// bold, a little colour for errors and notices. Plain mode drops every escape code. Maps are drawn
/// in box-drawing characters, plain ASCII, or said in words, as <paramref name="mapStyle"/> says.
/// </summary>
internal sealed class Renderer(TextWriter output, bool plain, Func<int> width, string mapStyle = "box")
{
    private const string Reset = "\u001b[0m";

    public void Write(GameOutput result)
    {
        foreach (var block in result.Blocks.Where(b => b.Text.Length > 0))
        {
            Write(block);
        }
    }

    public void Write(OutputBlock block)
    {
        if (block.Kind == OutputKind.Map && block.Map is { } map && mapStyle != "text")
        {
            WriteMap(map);
            return;
        }

        var text = block.Kind switch
        {
            OutputKind.Title => block.Text.ToUpperInvariant(),
            _ => block.Text,
        };
        var style = plain ? string.Empty : Style(block.Kind);
        output.WriteLine();
        foreach (var line in TextWrapper.Wrap(text, width() - 1))
        {
            output.WriteLine(style.Length > 0 && line.Length > 0 ? style + line + Reset : line);
        }
    }

    public void Prompt() => output.Write(plain ? "\n> " : "\n\u001b[1m>\u001b[0m ");

    private void WriteMap(GameMap map)
    {
        var picture = MapArt.Draw(map, mapStyle == "ascii" ? MapCharset.Ascii : MapCharset.Unicode, width() - 1, 22);
        output.WriteLine();
        var rows = Enumerable.Range(0, picture.Height).Where(y => picture.Row(y).Length > 0).ToList();
        for (var y = rows.FirstOrDefault(); rows.Count > 0 && y <= rows[^1]; y++)
        {
            output.WriteLine(plain ? picture.Row(y) : Colour(picture, y));
        }

        foreach (var line in picture.Legend)
        {
            output.WriteLine();
            foreach (var wrapped in TextWrapper.Wrap(line, width() - 1))
            {
                output.WriteLine(plain ? wrapped : "\u001b[2m" + wrapped + Reset);
            }
        }
    }

    /// <summary>One map row with ANSI colour, changing colour only where the tone changes.</summary>
    private static string Colour(MapPicture picture, int y)
    {
        var row = picture.Row(y);
        var text = new System.Text.StringBuilder();
        MapTone? current = null;
        for (var x = 0; x < row.Length; x++)
        {
            var tone = picture.ToneAt(x, y);
            if (tone != current)
            {
                text.Append(Reset).Append(Tone(tone));
                current = tone;
            }

            text.Append(row[x]);
        }

        return text.Append(Reset).ToString();
    }

    private static string Tone(MapTone tone) => tone switch
    {
        MapTone.Here => "\u001b[1;33m",
        MapTone.Faint => "\u001b[2m",
        MapTone.Label => "\u001b[1m",
        MapTone.Sea => "\u001b[34m",
        MapTone.Water => "\u001b[36m",
        MapTone.Coast => "\u001b[33m",
        MapTone.Grass => "\u001b[32m",
        MapTone.Forest => "\u001b[1;32m",
        MapTone.Heath => "\u001b[35m",
        MapTone.Moor => "\u001b[2;35m",
        MapTone.Hills => "\u001b[33m",
        MapTone.Mountains => "\u001b[1;37m",
        MapTone.Road => "\u001b[1;33m",
        MapTone.Settlement => "\u001b[1;37m",
        _ => string.Empty,
    };

    private static string Style(OutputKind kind) => kind switch
    {
        OutputKind.Title => "\u001b[1;33m",
        OutputKind.Heading => "\u001b[1;36m",
        OutputKind.Error => "\u001b[31m",
        OutputKind.Question => "\u001b[33m",
        OutputKind.Notice => "\u001b[2;3m",
        OutputKind.Score => "\u001b[32m",
        _ => string.Empty,
    };
}
