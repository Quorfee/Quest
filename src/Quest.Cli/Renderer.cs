using Quest.Engine.Mapping;
using Quest.Engine.Runtime;

namespace Quest.Cli;

/// <summary>
/// Writes game output to a terminal in a 1980s style: wrapped text, place names in capitals and
/// bold, a little colour for errors and notices. Plain mode drops every escape code. Maps are drawn
/// in box-drawing characters, plain ASCII, or said in words, as <paramref name="mapStyle"/> says.
/// </summary>
internal sealed class Renderer(TextWriter output, bool plain, Func<int> width, string mapStyle = "box", Func<bool>? pictures = null)
{
    private const string Reset = "\u001b[0m";

    private string? _lastPicture;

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

        if (block.Scene is { } scene && !plain && pictures?.Invoke() == true && scene.Key != _lastPicture)
        {
            _lastPicture = scene.Key;
            WritePicture(scene);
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

    /// <summary>
    /// The place's picture in coloured half-blocks: each character is two pixels, the top one in the
    /// foreground colour and the bottom one in the background. Narrow terminals get it scaled down.
    /// </summary>
    private void WritePicture(Engine.Pictures.Scene scene)
    {
        var raster = Engine.Pictures.ScenePainter.Paint(scene);
        var columns = Math.Min(raster.Width, width() - 1);
        var rows = (int)Math.Round(raster.Height * columns / (double)raster.Width / 2) * 2;
        output.WriteLine();
        for (var row = 0; row < rows; row += 2)
        {
            var line = new System.Text.StringBuilder();
            for (var col = 0; col < columns; col++)
            {
                var x = col * raster.Width / columns;
                var top = raster[x, row * raster.Height / rows];
                var bottom = raster[x, (row + 1) * raster.Height / rows];
                line.Append(System.Globalization.CultureInfo.InvariantCulture, $"\u001b[38;2;{(top >> 16) & 0xFF};{(top >> 8) & 0xFF};{top & 0xFF}m\u001b[48;2;{(bottom >> 16) & 0xFF};{(bottom >> 8) & 0xFF};{bottom & 0xFF}m▀");
            }

            output.WriteLine(line.Append(Reset).ToString());
        }
    }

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
