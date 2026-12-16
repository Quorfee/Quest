namespace Quest.Engine.Parsing;

/// <summary>The compass points plus up, down, in and out.</summary>
public enum Direction
{
    North,
    NorthEast,
    East,
    SouthEast,
    South,
    SouthWest,
    West,
    NorthWest,
    Up,
    Down,
    In,
    Out,
}

public static class Directions
{
    private static readonly Dictionary<string, Direction> Words = new(StringComparer.Ordinal)
    {
        ["n"] = Direction.North, ["north"] = Direction.North, ["northward"] = Direction.North, ["northwards"] = Direction.North,
        ["ne"] = Direction.NorthEast, ["northeast"] = Direction.NorthEast, ["north-east"] = Direction.NorthEast,
        ["e"] = Direction.East, ["east"] = Direction.East, ["eastward"] = Direction.East, ["eastwards"] = Direction.East,
        ["se"] = Direction.SouthEast, ["southeast"] = Direction.SouthEast, ["south-east"] = Direction.SouthEast,
        ["s"] = Direction.South, ["south"] = Direction.South, ["southward"] = Direction.South, ["southwards"] = Direction.South,
        ["sw"] = Direction.SouthWest, ["southwest"] = Direction.SouthWest, ["south-west"] = Direction.SouthWest,
        ["w"] = Direction.West, ["west"] = Direction.West, ["westward"] = Direction.West, ["westwards"] = Direction.West,
        ["nw"] = Direction.NorthWest, ["northwest"] = Direction.NorthWest, ["north-west"] = Direction.NorthWest,
        ["u"] = Direction.Up, ["up"] = Direction.Up, ["upward"] = Direction.Up, ["upwards"] = Direction.Up, ["upstairs"] = Direction.Up,
        ["d"] = Direction.Down, ["down"] = Direction.Down, ["downward"] = Direction.Down, ["downwards"] = Direction.Down, ["downstairs"] = Direction.Down,
        ["in"] = Direction.In, ["inside"] = Direction.In,
        ["out"] = Direction.Out, ["outside"] = Direction.Out,
    };

    /// <summary>Words that are directions only when they stand alone ("go in", not "put lamp in chest").</summary>
    public static bool IsWeak(string word) => word is "in" or "inside" or "out" or "outside" or "up" or "down";

    public static bool TryParse(string word, out Direction direction) => Words.TryGetValue(word, out direction);

    public static bool IsCompass(Direction direction) => direction <= Direction.NorthWest;

    public static Direction Opposite(this Direction direction) => direction switch
    {
        Direction.Up => Direction.Down,
        Direction.Down => Direction.Up,
        Direction.In => Direction.Out,
        Direction.Out => Direction.In,
        _ => (Direction)(((int)direction + 4) % 8),
    };

    /// <summary>"north", "north-east", "up".</summary>
    public static string Name(this Direction direction) => direction switch
    {
        Direction.NorthEast => "north-east",
        Direction.SouthEast => "south-east",
        Direction.SouthWest => "south-west",
        Direction.NorthWest => "north-west",
        _ => direction.ToString().ToLowerInvariant(),
    };

    /// <summary>Unit step in block space: X east, Y north, Z up. In and out have no fixed step.</summary>
    public static (int X, int Y, int Z) Step(this Direction direction) => direction switch
    {
        Direction.North => (0, 1, 0),
        Direction.NorthEast => (1, 1, 0),
        Direction.East => (1, 0, 0),
        Direction.SouthEast => (1, -1, 0),
        Direction.South => (0, -1, 0),
        Direction.SouthWest => (-1, -1, 0),
        Direction.West => (-1, 0, 0),
        Direction.NorthWest => (-1, 1, 0),
        Direction.Up => (0, 0, 1),
        Direction.Down => (0, 0, -1),
        _ => (0, 0, 0),
    };

    /// <summary>The compass direction closest to a horizontal offset.</summary>
    public static Direction FromOffset(double dx, double dy)
    {
        var angle = Math.Atan2(dx, dy) * 180 / Math.PI; // 0 = north, clockwise
        var sector = (int)Math.Round(((angle % 360) + 360) % 360 / 45.0) % 8;
        return (Direction)sector;
    }
}
