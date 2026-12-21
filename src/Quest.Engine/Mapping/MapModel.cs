using Quest.Engine.Parsing;
using Quest.Engine.World;

namespace Quest.Engine.Mapping;

/// <summary>
/// What the player knows of the world, laid out for drawing: built once by the engine and drawn
/// differently by each front end (box-drawing art, plain ASCII, a spoken list, Avalonia graphics).
/// </summary>
public sealed record GameMap
{
    /// <summary>The places around the player as a schematic of rooms and ways between them.</summary>
    public LocalMap? Local { get; init; }

    /// <summary>The island as far as the player has explored it, when the story has one.</summary>
    public OverlandMap? Overland { get; init; }

    /// <summary>Which of the two the player asked for.</summary>
    public MapScale Scale { get; init; }
}

public enum MapScale
{
    /// <summary>The places around the player: rooms, lanes, the village green.</summary>
    Local,

    /// <summary>The whole island: terrain, roads and settlements.</summary>
    Overland,
}

/// <summary>A schematic of known places on a grid, the player's place at (0, 0), north up.</summary>
public sealed record LocalMap(IReadOnlyList<MapRoom> Rooms, IReadOnlyList<MapLink> Links)
{
    public MapRoom Here => Rooms.First(r => r.Here);

    public MapRoom? At(int x, int y) => Rooms.FirstOrDefault(r => r.X == x && r.Y == y);

    public MapRoom? Find(string key) => Rooms.FirstOrDefault(r => r.Key == key);
}

/// <summary>
/// A place on the schematic. <see cref="X"/> and <see cref="Y"/> are grid slots (east and north);
/// <see cref="Position"/> is where it really is, for distances. A place the player hasn't been to is
/// shown only where a way out of somewhere they have been leads to it: that is the fog of war.
/// </summary>
public sealed record MapRoom(string Key, string Name, PlaceKind Kind, int X, int Y, BlockPos Position)
{
    public bool Visited { get; init; }

    public bool Here { get; init; }

    /// <summary>Every way out the player knows of, drawn as a link or not.</summary>
    public IReadOnlyList<MapExit> Exits { get; init; } = [];

    public bool Up => Exits.Any(e => e.Direction == Direction.Up);

    public bool Down => Exits.Any(e => e.Direction == Direction.Down);

    /// <summary>Ways out that aren't drawn as a link to a neighbouring box, such as a long lane.</summary>
    public IEnumerable<Direction> Stubs => Exits.Where(e => !e.Drawn && Directions.IsCompass(e.Direction)).Select(e => e.Direction).Distinct();

    /// <summary>"The Village Green". A place not yet visited still has the name its way out is known by.</summary>
    public string Label => Quest.Engine.Runtime.Text.Title(Name);
}

/// <summary>
/// A way out of a place: where it goes (the place's key and name), whether the player has been
/// there, and whether the map draws it as a link to a neighbouring box.
/// </summary>
public sealed record MapExit(Direction Direction, string To, string ToName, bool Drawn)
{
    public bool Visited { get; init; }
}

/// <summary>A way between two neighbouring boxes on the schematic, in the direction from the first.</summary>
public sealed record MapLink(string From, string To, Direction Direction, PortalKind Kind);

/// <summary>What fills one cell of the overland map.</summary>
public enum MapTerrain
{
    Unknown,
    Sea,
    Lake,
    Coast,
    Grass,
    Forest,
    Heath,
    Moor,
    Marsh,
    Hills,
    Mountains,
    River,
    Road,
    Bridge,
    Ford,
    Ferry,
}

/// <summary>A settlement on the overland map, at plan cell (X, Y).</summary>
public sealed record MapSettlement(string Name, SettlementKind Kind, int X, int Y)
{
    /// <summary>The player has been there, rather than only heard of it.</summary>
    public bool Visited { get; init; }
}

/// <summary>
/// The island at one cell per plan cell, (0, 0) south-west, north up. Cells the player hasn't
/// explored are <see cref="MapTerrain.Unknown"/>; settlements they have heard of are shown anyway.
/// </summary>
public sealed record OverlandMap(string Name, int Size, MapTerrain[] Cells, IReadOnlyList<MapSettlement> Settlements, int PlayerX, int PlayerY)
{
    /// <summary>Blocks (metres) along a side of one cell.</summary>
    public int CellSize { get; init; } = 64;

    public MapTerrain At(int x, int y) => x >= 0 && y >= 0 && x < Size && y < Size ? Cells[(y * Size) + x] : MapTerrain.Unknown;

    public MapSettlement? SettlementAt(int x, int y) => Settlements.FirstOrDefault(s => s.X == x && s.Y == y);

    /// <summary>How much of the island's land the player has seen, 0 to 1.</summary>
    public double Explored { get; init; }

    /// <summary>The smallest box holding everything the player knows, with a cell to spare where it fits.</summary>
    public (int MinX, int MinY, int MaxX, int MaxY) KnownBounds()
    {
        int minX = PlayerX, minY = PlayerY, maxX = PlayerX, maxY = PlayerY;
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                if (Cells[(y * Size) + x] != MapTerrain.Unknown)
                {
                    (minX, minY, maxX, maxY) = (Math.Min(minX, x), Math.Min(minY, y), Math.Max(maxX, x), Math.Max(maxY, y));
                }
            }
        }

        foreach (var s in Settlements)
        {
            (minX, minY, maxX, maxY) = (Math.Min(minX, s.X), Math.Min(minY, s.Y), Math.Max(maxX, s.X), Math.Max(maxY, s.Y));
        }

        return (Math.Max(0, minX - 1), Math.Max(0, minY - 1), Math.Min(Size - 1, maxX + 1), Math.Min(Size - 1, maxY + 1));
    }
}
