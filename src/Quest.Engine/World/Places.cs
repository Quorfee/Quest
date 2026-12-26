using Quest.Engine.Core;
using Quest.Engine.Parsing;
using Quest.Engine.Time;

namespace Quest.Engine.World;

/// <summary>What kind of place something is.</summary>
public enum PlaceKind
{
    /// <summary>Open ground under the sky.</summary>
    Outdoor,

    /// <summary>A roofed space with built walls or roof.</summary>
    Room,

    /// <summary>A long, narrow covered passage.</summary>
    Tunnel,

    /// <summary>A covered space under natural rock or earth.</summary>
    Cave,

    /// <summary>A group of rooms under one roof. Has no cells of its own.</summary>
    Building,

    /// <summary>A named region such as a village. Has no cells of its own.</summary>
    Region,
}

/// <summary>
/// An authored area from a pack: a named place with prose, laid over the block world by bounds.
/// Recognised rooms and caves inside it take its name; outdoor ground inside it belongs to it.
/// </summary>
public sealed record AreaDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    public required BlockBounds Bounds { get; init; }

    public PlaceKind Kind { get; init; } = PlaceKind.Outdoor;

    public TravelTier Tier { get; init; } = TravelTier.Room;

    /// <summary>Time to cross it on foot.</summary>
    public TimeSpan Crossing { get; init; } = TimeSpan.FromMinutes(1);

    public string? Description { get; init; }

    public IReadOnlyList<string> Nouns { get; init; } = [];

    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>Seen from far away: a tower, a hill, the mill wheel.</summary>
    public bool Landmark { get; init; }

    /// <summary>The authored area this one sits inside, such as the village around the green.</summary>
    public Id Parent { get; init; }

    /// <summary>
    /// Splits a big outdoor area (a town) into this many quarters a side, each its own place: the
    /// middle is the area itself and the rest are its sides, so no place has more ways out than a
    /// compass has points.
    /// </summary>
    public int Quarters { get; init; } = 1;
}

/// <summary>
/// The part of a quartered town that an outdoor place covers: one of its sides, or its middle when
/// <paramref name="Side"/> is null.
/// </summary>
public sealed record TownPart(AreaDefinition Town, Direction? Side)
{
    /// <summary>"the north side of Oakhithe", or just "Oakhithe" for the middle.</summary>
    public string Name => Side is { } side ? $"the {side.Name()} side of {Town.Name}" : Town.Name;
}

/// <summary>An opening between two places: a door, a gap, a path, a tunnel mouth.</summary>
public enum PortalKind
{
    Path,
    Door,
    Opening,
    TunnelMouth,
}

/// <summary>What stops you leaving an outdoor place in a direction that has no exit.</summary>
public enum BarrierKind
{
    /// <summary>Walls and buildings: anything people built.</summary>
    Built,

    /// <summary>A river or pond too deep to wade.</summary>
    Water,

    /// <summary>Natural ground or rock rising too steeply to climb.</summary>
    Steep,

    /// <summary>Trunks and foliage growing too thickly to pass.</summary>
    Trees,

    /// <summary>Ground falling away too sharply to climb down.</summary>
    Drop,

    /// <summary>The edge of the world.</summary>
    Edge,
}

/// <summary>A way from one place to the next.</summary>
public sealed record Portal(Place From, Place To, PortalKind Kind, Direction Direction, BlockPos Cell, TimeSpan Time)
{
    /// <summary>The cell you arrive at in <see cref="To"/>.</summary>
    public BlockPos Arrival { get; init; } = Cell;

    public override string ToString() => $"{From.Name} -{Direction.Name()}-> {To.Name} ({Kind})";
}

/// <summary>
/// A place in the derived layer: a set of standing cells recognised from the blocks, possibly named
/// by an authored area, joined to other places by portals.
/// </summary>
public sealed class Place
{
    private readonly List<Portal> _portals = [];

    internal Place(string key, string name, PlaceKind kind, HashSet<BlockPos> cells)
    {
        Key = key;
        Name = name;
        Kind = kind;
        Cells = cells;
        if (cells.Count > 0)
        {
            Bounds = BlockBounds.Of(cells);
            Anchor = NearestTo(cells, Bounds.Centre);
        }
    }

    /// <summary>Stable identity: the authored area id, or an id given when first recognised.</summary>
    public string Key { get; }

    public string Name { get; internal set; }

    public PlaceKind Kind { get; internal set; }

    public Place? Parent { get; internal set; }

    public AreaDefinition? Area { get; internal set; }

    /// <summary>Which part of a quartered town this is, or null for anywhere else.</summary>
    public TownPart? TownPart { get; internal init; }

    /// <summary>Cells you can stand in: open at foot and head height, with a floor below.</summary>
    public IReadOnlySet<BlockPos> Cells { get; }

    public BlockBounds Bounds { get; }

    /// <summary>A standing cell near the middle, where you arrive by default.</summary>
    public BlockPos Anchor { get; }

    public IReadOnlyList<Portal> Portals => _portals;

    /// <summary>
    /// For outdoor places, what blocks each compass direction that has no exit, so a description
    /// can say why you can't go that way. A direction with nothing worth saying is left out.
    /// </summary>
    public IReadOnlyDictionary<Direction, BarrierKind> Barriers { get; internal set; } = new Dictionary<Direction, BarrierKind>();

    public bool IsCovered => Kind is PlaceKind.Room or PlaceKind.Tunnel or PlaceKind.Cave;

    public TravelTier Tier => Area?.Tier ?? TravelTier.Room;

    public TimeSpan Crossing => Area?.Crossing ?? (Kind == PlaceKind.Outdoor && Area is null ? TimeSpan.FromMinutes(10) : TimeSpan.FromMinutes(1));

    /// <summary>The outermost place this one belongs to.</summary>
    public Place Root => Parent?.Root ?? this;

    public Portal? Exit(Direction direction) => _portals.FirstOrDefault(p => p.Direction == direction);

    public bool Contains(BlockPos cell) => Cells.Contains(cell);

    public override string ToString() => $"{Name} [{Key}]";

    internal void AddPortal(Portal portal) => _portals.Add(portal);

    internal void ClearPortals() => _portals.Clear();

    internal static BlockPos NearestTo(IEnumerable<BlockPos> cells, BlockPos target) =>
        cells.OrderBy(c => c.DistanceTo(target)).ThenBy(c => c.X).ThenBy(c => c.Y).ThenBy(c => c.Z).First();
}
