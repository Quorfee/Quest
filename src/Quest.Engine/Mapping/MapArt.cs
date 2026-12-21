using System.Text;
using Quest.Engine.Parsing;
using Quest.Engine.World;

namespace Quest.Engine.Mapping;

/// <summary>Which characters a character map may use.</summary>
public enum MapCharset
{
    /// <summary>Box-drawing lines and a few symbols.</summary>
    Unicode,

    /// <summary>Plain ASCII, for terminals that can't show anything else.</summary>
    Ascii,
}

/// <summary>What a character on a map is, so a front end can colour it.</summary>
public enum MapTone
{
    Plain,
    Here,
    Faint,
    Label,
    Sea,
    Water,
    Coast,
    Grass,
    Forest,
    Heath,
    Moor,
    Hills,
    Mountains,
    Road,
    Settlement,
}

/// <summary>A drawn map: rows of characters, each with a tone.</summary>
public sealed class MapPicture
{
    private readonly char[,] _chars;
    private readonly MapTone[,] _tones;

    public MapPicture(int width, int height)
    {
        Width = width;
        Height = height;
        _chars = new char[height, width];
        _tones = new MapTone[height, width];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                _chars[y, x] = ' ';
            }
        }
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Lines of explanation to print under the map.</summary>
    public List<string> Legend { get; } = [];

    public char this[int x, int y] => _chars[y, x];

    public MapTone ToneAt(int x, int y) => _tones[y, x];

    public bool IsBlank(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && _chars[y, x] == ' ';

    public void Put(int x, int y, char ch, MapTone tone = MapTone.Plain)
    {
        if (x >= 0 && y >= 0 && x < Width && y < Height)
        {
            _chars[y, x] = ch;
            _tones[y, x] = tone;
        }
    }

    public void Write(int x, int y, string text, MapTone tone = MapTone.Plain)
    {
        for (var i = 0; i < text.Length; i++)
        {
            Put(x + i, y, text[i], tone);
        }
    }

    /// <summary>One row, trailing spaces trimmed.</summary>
    public string Row(int y)
    {
        var text = new StringBuilder(Width);
        for (var x = 0; x < Width; x++)
        {
            text.Append(_chars[y, x]);
        }

        return text.ToString().TrimEnd();
    }

    /// <summary>The map and its legend as plain text.</summary>
    public override string ToString() =>
        string.Join('\n', Enumerable.Range(0, Height).Select(Row).Concat(Legend.Count > 0 ? [string.Empty, .. Legend] : []));
}

/// <summary>
/// Draws a <see cref="GameMap"/> as characters: the local map as boxes joined by lines, the island
/// as a grid of terrain glyphs with settlements named. Used by the command line, and by any front
/// end that wants a quick text map.
/// </summary>
public static class MapArt
{
    public const int MaxLabel = 16;

    public static MapPicture Draw(GameMap map, MapCharset charset, int width, int height = 24) =>
        map.Scale == MapScale.Overland && map.Overland is { } overland ? Overland(overland, charset, width, height)
        : map.Local is { } local ? Local(local, charset, width, height)
        : new MapPicture(0, 0);

    // ---- The local map ----------------------------------------------------------------------------

    private sealed record Lines(char H, char V, char TL, char TR, char BL, char BR);

    public static MapPicture Local(LocalMap map, MapCharset charset, int width, int height = 24)
    {
        var unicode = charset == MapCharset.Unicode;
        var single = unicode ? new Lines('─', '│', '┌', '┐', '└', '┘') : new Lines('-', '|', '+', '+', '+', '+');
        var twin = unicode ? new Lines('═', '║', '╔', '╗', '╚', '╝') : new Lines('=', '#', '#', '#', '#', '#');
        var dashed = unicode ? new Lines('┄', '┆', '┌', '┐', '└', '┘') : new Lines('.', ':', '.', '.', '\'', '\'');
        char rise = unicode ? '╱' : '/', fall = unicode ? '╲' : '\\', cross = unicode ? '╳' : 'X';

        // Names up to MaxLabel wide, wrapped onto a second line in every box if any needs it.
        var inner = Math.Clamp(map.Rooms.Max(r => Name(r).Length), 3, MaxLabel);
        var labels = map.Rooms.ToDictionary(r => r.Key, r => Wrap(Name(r), inner));
        var boxW = inner + 2;
        var boxH = labels.Values.Max(l => l.Count) + 2;
        const int GapX = 3, GapY = 1;
        var pitchX = boxW + GapX;
        var pitchY = boxH + GapY;

        // Fit the grid to the space, centred on the player where it has to be cut.
        var here = map.Here;
        var (minX, maxX) = Fit(map.Rooms.Min(r => r.X), map.Rooms.Max(r => r.X), here.X, Math.Max(1, (width - 2 + GapX) / pitchX));
        var (minY, maxY) = Fit(map.Rooms.Min(r => r.Y), map.Rooms.Max(r => r.Y), here.Y, Math.Max(1, (height - 2 + GapY) / pitchY));
        var cols = maxX - minX + 1;
        var rows = maxY - minY + 1;
        var picture = new MapPicture((cols * pitchX) - GapX + 2, (rows * pitchY) - GapY + 2);
        bool Shown(MapRoom r) => r.X >= minX && r.X <= maxX && r.Y >= minY && r.Y <= maxY;
        int Left(MapRoom r) => 1 + ((r.X - minX) * pitchX);
        int Top(MapRoom r) => 1 + ((maxY - r.Y) * pitchY);

        foreach (var room in map.Rooms.Where(Shown))
        {
            var (l, t) = (Left(room), Top(room));
            var lines = room.Here ? twin : room.Visited ? single : dashed;
            var tone = room.Here ? MapTone.Here : room.Visited ? MapTone.Plain : MapTone.Faint;
            picture.Put(l, t, lines.TL, tone);
            picture.Put(l + boxW - 1, t, lines.TR, tone);
            picture.Put(l, t + boxH - 1, lines.BL, tone);
            picture.Put(l + boxW - 1, t + boxH - 1, lines.BR, tone);
            for (var i = 1; i < boxW - 1; i++)
            {
                picture.Put(l + i, t, lines.H, tone);
                picture.Put(l + i, t + boxH - 1, lines.H, tone);
            }

            for (var i = 0; i < boxH - 2; i++)
            {
                picture.Put(l, t + 1 + i, lines.V, tone);
                picture.Put(l + boxW - 1, t + 1 + i, lines.V, tone);
            }

            var label = labels[room.Key];
            for (var i = 0; i < label.Count; i++)
            {
                picture.Write(l + 1 + ((inner - label[i].Length) / 2), t + 1 + i, label[i], room.Here ? MapTone.Here : room.Visited ? MapTone.Label : MapTone.Faint);
            }
            if (room.Up)
            {
                picture.Put(l + 1, t, unicode ? '↑' : '^', tone);
            }

            if (room.Down)
            {
                picture.Put(l + 1, t + boxH - 1, unicode ? '↓' : 'v', tone);
            }
        }

        void Diagonal(int x, int y, char ch)
        {
            var existing = picture.IsBlank(x, y) ? ' ' : picture[x, y];
            picture.Put(x, y, existing == ' ' || existing == ch ? ch : cross);
        }

        // Links between neighbouring boxes, drawn from the box to the west or south.
        foreach (var link in map.Links)
        {
            var (a, b) = (map.Find(link.From)!, map.Find(link.To)!);
            if (!Shown(a) || !Shown(b))
            {
                continue;
            }

            var (from, direction) = (int)link.Direction is >= 1 and <= 4 ? (a, link.Direction) : (b, link.Direction.Opposite());
            var (l, t) = (Left(from), Top(from));
            var r = l + boxW - 1;
            switch (direction)
            {
                case Direction.East:
                    for (var i = 1; i <= GapX; i++)
                    {
                        picture.Put(r + i, t + 1, single.H);
                    }

                    break;
                case Direction.South:
                    picture.Put(l + (boxW / 2), t + boxH, single.V);
                    break;
                case Direction.NorthEast:
                    Diagonal(r + 2, t - 1, rise);
                    break;
                case Direction.SouthEast:
                    Diagonal(r + 2, t + boxH, fall);
                    break;
            }
        }

        // Ways out that lead somewhere not drawn next door: a short line going nowhere.
        foreach (var room in map.Rooms.Where(r => Shown(r) && r.Visited))
        {
            var (l, t) = (Left(room), Top(room));
            var r = l + boxW - 1;
            foreach (var d in room.Stubs)
            {
                var (x, y, ch) = d switch
                {
                    Direction.North => (l + (boxW / 2), t - 1, single.V),
                    Direction.South => (l + (boxW / 2), t + boxH, single.V),
                    Direction.East => (r + 1, t + 1, single.H),
                    Direction.West => (l - 1, t + 1, single.H),
                    Direction.NorthEast => (r + 1, t - 1, rise),
                    Direction.SouthWest => (l - 1, t + boxH, rise),
                    Direction.NorthWest => (l - 1, t - 1, fall),
                    _ => (r + 1, t + boxH, fall),
                };
                var (dx, dy, _) = d.Step();
                var next = map.At(room.X + dx, room.Y + dy);
                if (picture.IsBlank(x, y) && (next is null || !Shown(next)))
                {
                    picture.Put(x, y, ch);
                }
            }
        }

        picture.Legend.Add($"You are in {here.Name} ({(unicode ? "the double box" : "the box drawn with # and =")}).");
        var hidden = map.Rooms.Count(r => !Shown(r));
        var notes = new List<string>();
        if (map.Rooms.Any(r => !r.Visited && Shown(r)))
        {
            notes.Add(unicode ? "dotted box: not yet visited" : "box of dots: not yet visited");
        }

        if (map.Rooms.Any(r => Shown(r) && (r.Up || r.Down)))
        {
            notes.Add(unicode ? "↑ ↓ ways up and down" : "^ v ways up and down");
        }

        if (map.Rooms.Any(r => Shown(r) && r.Stubs.Any()))
        {
            notes.Add("a loose line: a way to somewhere further off");
        }

        if (hidden > 0)
        {
            notes.Add($"{hidden} more off the edge");
        }

        if (notes.Count > 0)
        {
            picture.Legend.Add("Key: " + string.Join(";  ", notes) + ".");
        }

        return picture;
    }

    /// <summary>A place's name for its box, without a leading "The".</summary>
    private static string Name(MapRoom room) =>
        room.Label.StartsWith("The ", StringComparison.Ordinal) && room.Label.Length > 4 ? room.Label[4..] : room.Label;

    /// <summary>A name in lines of at most <paramref name="width"/>: one if it fits, else two, cut short if need be.</summary>
    private static List<string> Wrap(string name, int width)
    {
        if (name.Length <= width)
        {
            return [name];
        }

        var words = name.Split(' ');
        var first = words[0];
        var i = 1;
        for (; i < words.Length && first.Length + 1 + words[i].Length <= width; i++)
        {
            first += " " + words[i];
        }

        var rest = string.Join(' ', words.Skip(i));
        return [Cut(first, width), Cut(rest, width)];
    }

    private static string Cut(string text, int width) => text.Length <= width ? text : text[..(width - 1)].TrimEnd() + "…";

    /// <summary>A window of at most <paramref name="room"/> slots over [min, max] that holds <paramref name="centre"/>.</summary>
    private static (int Min, int Max) Fit(int min, int max, int centre, int room)
    {
        if (max - min + 1 <= room)
        {
            return (min, max);
        }

        var start = Math.Clamp(centre - (room / 2), min, max - room + 1);
        return (start, start + room - 1);
    }

    // ---- The island -------------------------------------------------------------------------------

    private static (char Glyph, MapTone Tone, string Meaning) Glyph(MapTerrain terrain, bool unicode) => terrain switch
    {
        MapTerrain.Sea => (unicode ? '≈' : '.', MapTone.Sea, "sea"),
        MapTerrain.Lake => (unicode ? '≈' : '~', MapTone.Water, "lake"),
        MapTerrain.Coast => (unicode ? '░' : ',', MapTone.Coast, "coast"),
        MapTerrain.Grass => (unicode ? '·' : '"', MapTone.Grass, "grassland"),
        MapTerrain.Forest => (unicode ? '♣' : '&', MapTone.Forest, "forest"),
        MapTerrain.Heath => (unicode ? '"' : ';', MapTone.Heath, "heath"),
        MapTerrain.Moor => (unicode ? '∴' : 'm', MapTone.Moor, "moor"),
        MapTerrain.Marsh => ('_', MapTone.Water, "marsh"),
        MapTerrain.Hills => (unicode ? '∩' : 'n', MapTone.Hills, "hills"),
        MapTerrain.Mountains => (unicode ? '▲' : '^', MapTone.Mountains, "mountains"),
        MapTerrain.River => (unicode ? '~' : '|', MapTone.Water, "river"),
        MapTerrain.Road => ('+', MapTone.Road, "road"),
        MapTerrain.Bridge => ('=', MapTone.Road, "bridge"),
        MapTerrain.Ford => (':', MapTone.Road, "ford"),
        MapTerrain.Ferry => (unicode ? '⁓' : '~', MapTone.Road, "ferry"),
        _ => (' ', MapTone.Plain, "unexplored"),
    };

    private static char Letter(SettlementKind kind) => kind switch
    {
        SettlementKind.City => 'C',
        SettlementKind.Town => 'T',
        SettlementKind.Village => 'V',
        _ => 'h',
    };

    public static MapPicture Overland(OverlandMap map, MapCharset charset, int width, int height = 24)
    {
        var unicode = charset == MapCharset.Unicode;
        var (minX, minY, maxX, maxY) = map.KnownBounds();
        var cols = Math.Max(8, width - 1);
        var rows = Math.Max(5, height);
        (minX, maxX) = Fit(minX, maxX, map.PlayerX, cols);
        (minY, maxY) = Fit(minY, maxY, map.PlayerY, rows);
        var picture = new MapPicture(maxX - minX + 1, maxY - minY + 1);
        var used = new HashSet<MapTerrain>();
        for (var y = minY; y <= maxY; y++)
        {
            for (var x = minX; x <= maxX; x++)
            {
                var terrain = map.At(x, y);
                var (glyph, tone, _) = Glyph(terrain, unicode);
                picture.Put(x - minX, maxY - y, glyph, tone);
                if (terrain != MapTerrain.Unknown)
                {
                    used.Add(terrain);
                }
            }
        }

        // Settlements as letters, then their names beside them where there's room.
        var shown = map.Settlements.Where(s => s.X >= minX && s.X <= maxX && s.Y >= minY && s.Y <= maxY).ToList();
        foreach (var s in shown)
        {
            picture.Put(s.X - minX, maxY - s.Y, Letter(s.Kind), MapTone.Settlement);
        }

        var (px, py) = (map.PlayerX - minX, maxY - map.PlayerY);
        picture.Put(px, py, '@', MapTone.Here);
        var reserved = new HashSet<(int, int)>(shown.Select(s => (s.X - minX, maxY - s.Y))) { (px, py) };
        foreach (var s in shown.OrderByDescending(s => s.Kind).ThenBy(s => s.Name, StringComparer.Ordinal))
        {
            var (x, y) = (s.X - minX, maxY - s.Y);
            var right = Enumerable.Range(x + 1, s.Name.Length + 1).ToList();
            var left = Enumerable.Range(x - s.Name.Length - 1, s.Name.Length + 1).ToList();
            foreach (var span in new[] { right, left })
            {
                if (span[0] >= 0 && span[^1] < picture.Width && span.All(c => !reserved.Contains((c, y))))
                {
                    var start = span == right ? x + 2 : x - s.Name.Length - 1;
                    picture.Put(span == right ? x + 1 : x - 1, y, ' ');
                    picture.Write(start, y, s.Name, MapTone.Label);
                    reserved.UnionWith(span.Select(c => (c, y)));
                    break;
                }
            }
        }

        picture.Legend.Add($"{Quest.Engine.Runtime.Text.Capitalise(map.Name)}: you are at @, north is up, each character is about {Math.Round(map.CellSize * 1.0936)} yards across.");
        var key = used.Order().Select(t => Glyph(t, unicode)).Select(g => $"{g.Glyph} {g.Meaning}").Distinct().ToList();
        if (shown.Count > 0)
        {
            key.AddRange(shown.Select(s => s.Kind).Distinct().Order().Reverse().Select(k => $"{Letter(k)} {k.ToString().ToLowerInvariant()}"));
        }

        picture.Legend.Add("Key: " + string.Join("  ", key) + "  (blank: not yet explored)");
        return picture;
    }
}
