using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Parsing;

namespace Quest.Engine.World;

/// <summary>
/// Generates an authored region block by block: turf over earth over stone, hills that rise a block
/// a step so they can be climbed, a meandering river with a bridge or ford, roads, buildings with
/// doors and rooms, scattered woods and caves cut into hills. Deterministic for a seed.
/// </summary>
public sealed class RegionGenerator : IWorldLayout
{
    public const int Ground = 0;
    private const int Bottom = -8;
    private const int Top = 23;

    private readonly RegionDefinition _region;
    private readonly int _seed;
    private readonly int[,] _height;
    private readonly Dictionary<(int X, int Y), Id> _surface = [];
    private readonly Dictionary<BlockPos, Id> _stamps = [];
    private readonly HashSet<(int X, int Y)> _water = [];
    private readonly HashSet<(int X, int Y)> _builtColumns = [];
    private readonly int[,] _riverBed;

    public RegionGenerator(RegionDefinition region, int seed)
    {
        _region = region;
        _seed = seed;
        Bounds = new BlockBounds(new BlockPos(0, 0, Bottom), new BlockPos(region.Width - 1, region.Depth - 1, Top));
        _height = new int[region.Width, region.Depth];
        _riverBed = new int[region.Width, region.Depth];
        Plan();
    }

    public BlockBounds Bounds { get; }

    /// <summary>A region is small enough to hold whole; its places come from the story's pack.</summary>
    public bool Streamed => false;

    public IReadOnlyList<AreaDefinition> Areas => [];

    public (int Low, int High) GroundRange(int x0, int y0, int x1, int y1) => (Bounds.Min.Z, Bounds.Max.Z);

    /// <summary>Each building's front doorway: the standing cell in the gap in its wall.</summary>
    public IReadOnlyList<(BuildingDefinition Building, BlockPos Cell)> Doorways => _doorways;

    private readonly List<(BuildingDefinition Building, BlockPos Cell)> _doorways = [];

    /// <summary>The standing cell at the region's start point.</summary>
    public BlockPos Start
    {
        get
        {
            var (x, y) = _region.Start is { } s ? ParsePoint(s) : (_region.Width / 2, _region.Depth / 2);
            return StandingAt(x, y);
        }
    }

    /// <summary>The cell you would stand in on top of the column at x, y (ignoring buildings and trees).</summary>
    public BlockPos StandingAt(int x, int y) => new(x, y, HeightAt(x, y) + 1);

    public int HeightAt(int x, int y) =>
        x >= 0 && y >= 0 && x < _region.Width && y < _region.Depth ? _height[x, y] : Ground;

    public void Generate(Chunk chunk, MaterialPalette palette)
    {
        var origin = chunk.Position.Origin;
        ushort M(Id id) => palette.Contains(id) ? palette.IndexOf(id) : (ushort)0;
        var bedrock = M(Id.Of("base", "bedrock"));
        var stone = M(Id.Of("base", "stone"));
        var earth = M(Id.Of("base", "earth"));
        var grass = M(Id.Of("base", "grass"));
        var water = M(Id.Of("base", "water"));
        var sand = M(Id.Of("base", "sand"));

        for (var lx = 0; lx < ChunkPos.Size; lx++)
        {
            for (var ly = 0; ly < ChunkPos.Size; ly++)
            {
                int x = origin.X + lx, y = origin.Y + ly;
                var inside = x >= 0 && y >= 0 && x < _region.Width && y < _region.Depth;
                var height = inside ? _height[x, y] : Ground;
                var isWater = inside && _water.Contains((x, y));
                var bed = isWater ? _riverBed[x, y] : height;
                var surface = inside && _surface.TryGetValue((x, y), out var s) ? M(s) : (ushort?)null;
                var hillRock = inside && height > Ground + 2;

                for (var lz = 0; lz < ChunkPos.Size; lz++)
                {
                    var z = origin.Z + lz;
                    ushort block;
                    if (z <= Bottom)
                    {
                        block = bedrock;
                    }
                    else if (isWater)
                    {
                        block = z <= bed ? (z == bed ? sand : (z < bed - 2 ? stone : earth)) : z <= Ground ? water : (ushort)0;
                    }
                    else if (z > height)
                    {
                        block = 0;
                    }
                    else if (z == height)
                    {
                        block = surface ?? (hillRock ? stone : grass);
                    }
                    else
                    {
                        block = z >= height - 2 && !hillRock ? earth : stone;
                    }

                    chunk.Set(lx, ly, lz, block);
                }
            }
        }

        foreach (var (pos, material) in _stamps)
        {
            if (pos.Chunk == chunk.Position)
            {
                var (lx, ly, lz) = pos.Local;
                chunk.Set(lx, ly, lz, M(material));
            }
        }
    }

    private void Plan()
    {
        for (var x = 0; x < _region.Width; x++)
        {
            for (var y = 0; y < _region.Depth; y++)
            {
                _height[x, y] = Ground;
            }
        }

        foreach (var hill in _region.Hills)
        {
            RaiseHill(hill);
        }

        if (_region.River is { } river)
        {
            CutRiver(river);
        }

        foreach (var road in _region.Roads)
        {
            LayRoad(road);
        }

        foreach (var building in _region.Buildings)
        {
            Raise(building);
        }

        foreach (var wood in _region.Woods)
        {
            Plant(wood);
        }

        foreach (var hill in _region.Hills.Where(h => h.Cave is not null))
        {
            CarveCave(hill);
        }
    }

    private void RaiseHill(HillDefinition hill)
    {
        var (x0, y0, x1, y1) = ParseRect(hill.At);
        for (var x = x0; x <= x1; x++)
        {
            for (var y = y0; y <= y1; y++)
            {
                // One block per step from the edge, so the slopes can be walked.
                var edge = Math.Min(Math.Min(x - x0, x1 - x), Math.Min(y - y0, y1 - y)) + 1;
                var h = Ground + Math.Min(hill.Height, edge);
                if (InRegion(x, y) && h > _height[x, y])
                {
                    _height[x, y] = h;
                    if (h > Ground + 2)
                    {
                        _surface[(x, y)] = hill.Material;
                    }
                }
            }
        }
    }

    private void CutRiver(RiverDefinition river)
    {
        var phase = Hash(0, 0, 7) % 628 / 100.0;
        for (var y = 0; y < _region.Depth; y++)
        {
            var centre = river.X + (int)Math.Round(river.Meander * Math.Sin((y / 17.0) + phase));
            var half = river.Width / 2;
            for (var x = centre - half - 1; x <= centre + half + 1; x++)
            {
                if (!InRegion(x, y))
                {
                    continue;
                }

                if (Math.Abs(x - centre) <= half)
                {
                    var ford = river.Ford is { } f && Math.Abs(y - f) <= 1;
                    if (ford)
                    {
                        _height[x, y] = Ground;
                        _surface[(x, y)] = Id.Of("base", "gravel");
                        continue;
                    }

                    _water.Add((x, y));
                    _riverBed[x, y] = Ground - river.Depth;
                    _height[x, y] = Ground - river.Depth;
                }
                else
                {
                    _height[x, y] = Ground;
                    _surface[(x, y)] = Id.Of("base", "sand");
                }
            }

            if (river.Bridge is { } b && y >= b && y < b + river.BridgeWidth)
            {
                for (var x = centre - half - 1; x <= centre + half + 1; x++)
                {
                    if (InRegion(x, y))
                    {
                        _stamps[new BlockPos(x, y, Ground)] = Id.Of("base", "planks");
                    }
                }
            }
        }
    }

    private void LayRoad(RoadDefinition road)
    {
        var parts = road.From.Split('-', StringSplitOptions.TrimEntries);
        var (ax, ay) = ParsePoint(parts[0]);
        var (bx, by) = ParsePoint(parts[1]);
        var steps = Math.Max(Math.Abs(bx - ax), Math.Abs(by - ay));
        var half = road.Width / 2;
        for (var i = 0; i <= steps; i++)
        {
            var x = ax + (int)Math.Round((bx - ax) * (i / (double)Math.Max(1, steps)));
            var y = ay + (int)Math.Round((by - ay) * (i / (double)Math.Max(1, steps)));
            for (var dx = -half; dx <= half; dx++)
            {
                for (var dy = -half; dy <= half; dy++)
                {
                    var (px, py) = (x + dx, y + dy);
                    if (InRegion(px, py) && !_water.Contains((px, py)) && _height[px, py] == Ground)
                    {
                        _surface[(px, py)] = road.Material;
                    }
                }
            }
        }
    }

    private void Raise(BuildingDefinition building)
    {
        var (x0, y0, x1, y1) = ParseRect(building.At);
        var floor = _height[Math.Clamp(x0, 0, _region.Width - 1), Math.Clamp(y0, 0, _region.Depth - 1)];
        for (var x = x0; x <= x1; x++)
        {
            for (var y = y0; y <= y1; y++)
            {
                _height[x, y] = floor;
                _surface[(x, y)] = building.Floor;
                _builtColumns.Add((x, y));
                var wall = x == x0 || x == x1 || y == y0 || y == y1;
                for (var z = floor + 1; z <= floor + building.Height; z++)
                {
                    _stamps[new BlockPos(x, y, z)] = wall ? building.Walls : Id.Of("base", "air");
                }

                _stamps[new BlockPos(x, y, floor + building.Height + 1)] = building.Roof;
            }
        }

        var door = Directions.TryParse(building.Door, out var side) ? side : Direction.South;
        var (dx, dy) = door switch
        {
            Direction.North => ((x0 + x1) / 2, y1),
            Direction.East => (x1, (y0 + y1) / 2),
            Direction.West => (x0, (y0 + y1) / 2),
            _ => ((x0 + x1) / 2, y0),
        };
        Clear(dx, dy, floor);
        _doorways.Add((building, new BlockPos(dx, dy, floor + 1)));

        foreach (var partition in building.Partitions)
        {
            var axis = partition[0];
            var at = int.Parse(partition[2..], CultureInfo.InvariantCulture);
            if (axis == 'x')
            {
                for (var y = y0 + 1; y < y1; y++)
                {
                    Wall(at, y, floor, building);
                }

                Clear(at, (y0 + y1) / 2, floor);
            }
            else
            {
                for (var x = x0 + 1; x < x1; x++)
                {
                    Wall(x, at, floor, building);
                }

                Clear((x0 + x1) / 2, at, floor);
            }
        }

        void Clear(int x, int y, int f)
        {
            _stamps[new BlockPos(x, y, f + 1)] = Id.Of("base", "air");
            _stamps[new BlockPos(x, y, f + 2)] = Id.Of("base", "air");
        }
    }

    private void Wall(int x, int y, int floor, BuildingDefinition building)
    {
        for (var z = floor + 1; z <= floor + building.Height; z++)
        {
            _stamps[new BlockPos(x, y, z)] = building.Walls;
        }
    }

    private void Plant(WoodDefinition wood)
    {
        var (x0, y0, x1, y1) = ParseRect(wood.At);
        var trunks = new List<(int X, int Y)>();
        for (var x = x0; x <= x1; x++)
        {
            for (var y = y0; y <= y1; y++)
            {
                if (!InRegion(x, y) || _water.Contains((x, y)) || _surface.ContainsKey((x, y)) || Built(x, y))
                {
                    continue;
                }

                if (Hash(x, y, 1) % 10000 >= wood.Density * 10000 || trunks.Any(t => Math.Abs(t.X - x) < 3 && Math.Abs(t.Y - y) < 3))
                {
                    continue;
                }

                trunks.Add((x, y));
                var baseZ = _height[x, y];
                var height = 4 + (int)(Hash(x, y, 2) % 3);
                for (var z = baseZ + 1; z <= baseZ + height; z++)
                {
                    _stamps[new BlockPos(x, y, z)] = Id.Of("base", "wood");
                }

                for (var dx = -1; dx <= 1; dx++)
                {
                    for (var dy = -1; dy <= 1; dy++)
                    {
                        for (var dz = 0; dz <= 1; dz++)
                        {
                            var leaf = new BlockPos(x + dx, y + dy, baseZ + height + dz);
                            if ((dx != 0 || dy != 0 || dz == 1) && !_stamps.ContainsKey(leaf))
                            {
                                _stamps[leaf] = Id.Of("base", "leaves");
                            }
                        }
                    }
                }
            }
        }
    }

    private void CarveCave(HillDefinition hill)
    {
        var (x0, y0, x1, y1) = ParseRect(hill.Cave!);
        for (var x = x0; x <= x1; x++)
        {
            for (var y = y0; y <= y1; y++)
            {
                // The cave floor sits at ground level; the hill above it is its ceiling.
                for (var z = Ground + 1; z <= Ground + 3; z++)
                {
                    _stamps[new BlockPos(x, y, z)] = Id.Of("base", "air");
                }

                _stamps[new BlockPos(x, y, Ground)] = Id.Of("base", "stone");
            }
        }

        // A passage two wide and two high from the cave out through the hillside.
        var mouth = Directions.TryParse(hill.Mouth, out var side) ? side : Direction.South;
        var (sx, sy, _) = mouth.Step();
        var (cx, cy) = ((x0 + x1) / 2, (y0 + y1) / 2);
        var (px, py) = mouth switch
        {
            Direction.North => (cx, y1),
            Direction.East => (x1, cy),
            Direction.West => (x0, cy),
            _ => (cx, y0),
        };
        for (var i = 1; i < 40; i++)
        {
            int x = px + (sx * i), y = py + (sy * i);
            if (!InRegion(x, y) || _height[x, y] <= Ground + 1)
            {
                break;
            }

            for (var w = 0; w <= 1; w++)
            {
                int wx = x + (sy == 0 ? 0 : w), wy = y + (sx == 0 ? 0 : w);
                _stamps[new BlockPos(wx, wy, Ground)] = Id.Of("base", "stone");
                _stamps[new BlockPos(wx, wy, Ground + 1)] = Id.Of("base", "air");
                _stamps[new BlockPos(wx, wy, Ground + 2)] = Id.Of("base", "air");
            }
        }
    }

    private bool Built(int x, int y) => _builtColumns.Contains((x, y));

    private bool InRegion(int x, int y) => x >= 0 && y >= 0 && x < _region.Width && y < _region.Depth;

    private uint Hash(int x, int y, int salt)
    {
        unchecked
        {
            var h = (uint)_seed * 374761393u;
            h += (uint)x * 668265263u;
            h ^= (uint)y * 2246822519u;
            h += (uint)salt * 3266489917u;
            h = (h ^ (h >> 13)) * 1274126177u;
            return h ^ (h >> 16);
        }
    }

    /// <summary>Parses <c>x0,y0 - x1,y1</c>, in either corner order.</summary>
    public static (int X0, int Y0, int X1, int Y1) ParseRect(string text)
    {
        var parts = text.Split('-', StringSplitOptions.TrimEntries);
        if (parts.Length != 2)
        {
            throw new FormatException($"'{text}' is not a rectangle (expected 'x0,y0 - x1,y1').");
        }

        var (ax, ay) = ParsePoint(parts[0]);
        var (bx, by) = ParsePoint(parts[1]);
        return (Math.Min(ax, bx), Math.Min(ay, by), Math.Max(ax, bx), Math.Max(ay, by));
    }

    public static (int X, int Y) ParsePoint(string text)
    {
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        return parts.Length == 2
            ? (int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture))
            : throw new FormatException($"'{text}' is not a point (expected 'x,y').");
    }
}
