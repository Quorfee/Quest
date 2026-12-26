using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Time;

namespace Quest.Engine.World;

/// <summary>
/// Turns an <see cref="IslandPlan"/> into blocks, one chunk at a time on demand. Sea level is z = 0.
/// Terrain is the plan's heightmap smoothed between cells with a little detail; rivers are cut along
/// the plan's drainage with banks that slope down to the water and a level that only ever falls
/// towards the sea; roads are gravel, with plank bridges, shallow gravel fords, and nothing at ferries
/// (the water is crossed by boat); settlements are flattened plots of simple houses around a green or
/// square; woods are trees. Every chunk depends only on the plan and the seed, so any chunk can be
/// generated in any order and always comes out the same.
/// </summary>
public sealed class IslandGenerator : IWorldLayout
{
    private const int TreeGrid = 6;
    private const int ColumnCacheLimit = 512;

    private readonly IslandDefinition _island;
    private readonly int _seed;
    private readonly int _cell;
    private readonly int _width;
    private readonly int _bottom;
    private readonly Dictionary<PlanCell, List<Segment>> _rivers = [];
    private readonly Dictionary<PlanCell, List<Segment>> _roads = [];
    private readonly Dictionary<PlanCell, List<House>> _houses = [];
    private readonly Dictionary<PlanCell, List<Plot>> _plots = [];
    private readonly Dictionary<(int X, int Y), Column[]> _columns = [];
    private readonly List<AreaDefinition> _areas = [];
    private readonly List<House> _allHouses = [];
    private readonly Dictionary<Settlement, List<House>> _housesBySettlement = [];

    public IslandGenerator(IslandPlan plan, int seed)
    {
        Plan = plan;
        _island = plan.Definition;
        _seed = seed;
        _cell = Math.Max(16, _island.Cell);
        _width = plan.Size * _cell;
        _bottom = -_island.SeaDepth - 4;
        Bounds = new BlockBounds(new BlockPos(0, 0, _bottom), new BlockPos(_width - 1, _width - 1, _island.Height + 16));

        LayRivers();
        LayRoads();
        BuildSettlements();
        MarkSetPieces();
    }

    public IslandPlan Plan { get; }

    /// <summary>Blocks along each side of a plan cell.</summary>
    public int CellSize => _cell;

    public BlockBounds Bounds { get; }

    /// <summary>The named settlements and set pieces, as areas the place graph can name.</summary>
    public IReadOnlyList<AreaDefinition> Areas => _areas;

    /// <summary>Each house's doorway: the standing cell in the gap in its wall.</summary>
    public IEnumerable<BlockPos> HouseDoors => _allHouses.Select(h => h.Door);

    /// <summary>The houses of a settlement, nearest the green first: where its people live.</summary>
    public IReadOnlyList<Dwelling> HousesOf(Settlement settlement) =>
        _housesBySettlement.TryGetValue(settlement, out var houses)
            ? [.. houses.Select(h => new Dwelling(h.Door, new BlockPos((h.MinX + h.MaxX) / 2, (h.MinY + h.MaxY) / 2, h.Floor + 1)))]
            : [];

    /// <summary>Generated houses have no authored buildings to fit doors from.</summary>
    public IReadOnlyList<(BuildingDefinition Building, BlockPos Cell)> Doorways => [];

    /// <summary>An island is far too big to hold at once.</summary>
    public bool Streamed => true;

    /// <summary>Stories start in the biggest settlement unless they say otherwise.</summary>
    public BlockPos Start =>
        Plan.Settlements.Count > 0 ? StartIn(Plan.Settlements.MaxBy(s => s.Kind)!) : StandingAt(_width / 2, _width / 2);

    public (int Low, int High) GroundRange(int x0, int y0, int x1, int y1)
    {
        var (low, high) = (int.MaxValue, int.MinValue);
        for (var x = x0; x <= x1; x += 4)
        {
            for (var y = y0; y <= y1; y += 4)
            {
                var column = ColumnAt(x, y);
                low = Math.Min(low, Math.Min(column.Top, column.Water));
                high = Math.Max(high, Math.Max(column.Top, column.Water));
            }
        }

        return low > high ? (0, 0) : (low, high);
    }

    /// <summary>The block at the heart of a plan cell: where its river, roads and settlement meet.</summary>
    public (int X, int Y) Node(PlanCell c)
    {
        // Jittered so roads and rivers wander instead of running on a grid.
        var jitter = _cell / 4;
        var dx = (int)((Noise.Hash(_seed + 201, c.X, c.Y) - 0.5) * 2 * jitter);
        var dy = (int)((Noise.Hash(_seed + 202, c.X, c.Y) - 0.5) * 2 * jitter);
        return ((c.X * _cell) + (_cell / 2) + dx, (c.Y * _cell) + (_cell / 2) + dy);
    }

    public PlanCell CellAt(int x, int y) => new(Math.Clamp(x / _cell, 0, Plan.Size - 1), Math.Clamp(y / _cell, 0, Plan.Size - 1));

    /// <summary>The top solid block of the column (houses and trees aside).</summary>
    public int SurfaceAt(int x, int y) => ColumnAt(x, y).Top;

    /// <summary>The top of any water in the column, or null if it is dry.</summary>
    public int? WaterAt(int x, int y) => ColumnAt(x, y) is { Water: var w, Top: var t } && w > t ? w : null;

    /// <summary>The cell you would stand in on top of the column, or above the water if it is wet.</summary>
    public BlockPos StandingAt(int x, int y)
    {
        var column = ColumnAt(x, y);
        return new BlockPos(x, y, Math.Max(column.Top, column.Water) + 1);
    }

    /// <summary>A dry standing cell at a settlement's centre.</summary>
    public BlockPos StartIn(Settlement settlement)
    {
        var (x, y) = Node(settlement.Cell);
        return DryNear(x, y);
    }

    /// <summary>
    /// A dry cell on open ground past the last houses, on the side of the settlement a house is on, or
    /// null if there is only water that way. <paramref name="variant"/> spreads neighbours' fields out.
    /// </summary>
    public BlockPos? FieldsBeyond(Settlement settlement, Dwelling house, int variant)
    {
        var (cx, cy) = Node(settlement.Cell);
        var reach = SizeOf(settlement.Kind).Reach;
        var angle = Math.Atan2(house.Door.Y - cy, house.Door.X - cx) + (((variant % 5) - 2) * 0.12);
        for (var turn = 0; turn < 8; turn++)
        {
            // Their own side first, then a little further round each way.
            var towards = angle + ((turn % 2 == 0 ? 1 : -1) * ((turn + 1) / 2) * 0.4);
            // Past the corner of the settlement's square bounds, so the fields lie outside it whichever way they are.
            var edge = reach / Math.Max(Math.Abs(Math.Cos(towards)), Math.Abs(Math.Sin(towards)));
            for (var beyond = 4; beyond <= 20; beyond += 4)
            {
                var x = cx + (int)Math.Round(Math.Cos(towards) * (edge + beyond));
                var y = cy + (int)Math.Round(Math.Sin(towards) * (edge + beyond));
                if (WaterAt(x, y) is null && SurfaceAt(x, y) > 0 && !InHouse(x, y))
                {
                    return StandingAt(x, y);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The nearest dry cell to a house with water beside it, clear of the middle of the settlement, or
    /// null if there is none within a short walk.
    /// </summary>
    public BlockPos? WatersideNear(Settlement settlement, Dwelling house)
    {
        var (cx, cy) = Node(settlement.Cell);
        var middle = (SizeOf(settlement.Kind).Reach / 3) + 1;
        var (hx, hy) = (house.Door.X, house.Door.Y);
        for (var r = 1; r <= 50; r++)
        {
            for (var i = -r; i <= r; i++)
            {
                foreach (var (x, y) in new[] { (hx + i, hy - r), (hx + i, hy + r), (hx - r, hy + i), (hx + r, hy + i) })
                {
                    if (Math.Max(Math.Abs(x - cx), Math.Abs(y - cy)) > middle && WaterAt(x, y) is null && SurfaceAt(x, y) > 0 && !InHouse(x, y)
                        && (WaterAt(x + 1, y) ?? WaterAt(x - 1, y) ?? WaterAt(x, y + 1) ?? WaterAt(x, y - 1)) is not null)
                    {
                        return StandingAt(x, y);
                    }
                }
            }
        }

        return null;
    }

    /// <summary>The nearest dry standing cell outside any house, searching outwards from a column.</summary>
    public BlockPos DryNear(int x, int y)
    {
        for (var r = 0; r < _cell * 2; r++)
        {
            for (var dx = -r; dx <= r; dx++)
            {
                for (var dy = -r; dy <= r; dy++)
                {
                    if ((Math.Abs(dx) == r || Math.Abs(dy) == r) && WaterAt(x + dx, y + dy) is null && !InHouse(x + dx, y + dy) && SurfaceAt(x + dx, y + dy) > 0)
                    {
                        return StandingAt(x + dx, y + dy);
                    }
                }
            }
        }

        return StandingAt(x, y);
    }

    public void Generate(Chunk chunk, MaterialPalette palette)
    {
        var m = new Materials(palette);
        var origin = chunk.Position.Origin;
        if (origin.Z > _island.Height + 16)
        {
            return;
        }

        if (origin.Z + ChunkPos.Size <= _bottom)
        {
            chunk.Fill(m.Bedrock);
            return;
        }

        var columns = ColumnsOf(origin.X, origin.Y);

        for (var lx = 0; lx < ChunkPos.Size; lx++)
        {
            for (var ly = 0; ly < ChunkPos.Size; ly++)
            {
                var column = columns[(lx * ChunkPos.Size) + ly];
                int x = origin.X + lx, y = origin.Y + ly;
                for (var lz = 0; lz < ChunkPos.Size; lz++)
                {
                    var z = origin.Z + lz;
                    ushort block;
                    if (z <= _bottom)
                    {
                        block = m.Bedrock;
                    }
                    else if (z > column.Top)
                    {
                        block = z <= column.Water ? m.Water : (ushort)0;
                    }
                    else if (z == column.Top)
                    {
                        block = m.Of(column.Surface);
                    }
                    else if (z >= column.Top - 2 && column.Surface is not (Surface.Stone or Surface.Snow))
                    {
                        block = column.Surface is Surface.Sand or Surface.Gravel ? m.Of(column.Surface) : m.Earth;
                    }
                    else
                    {
                        block = column.Ore && z < column.Top - 4 && Noise.Hash(_seed + 301 + z, x, y) < 0.02 ? m.Ore : m.Stone;
                    }

                    chunk.Set(lx, ly, lz, block);
                }
            }
        }

        StampHouses(chunk, m);
        StampTrees(chunk, m);
        StampBridges(chunk, m);
    }

    // ---- Columns ---------------------------------------------------------------------------------

    private enum Surface
    {
        Grass,
        Sand,
        Gravel,
        Earth,
        Stone,
        Heather,
        Snow,
        Cobbles,
        Planks,
    }

    private readonly record struct Column(int Top, int Water, Surface Surface, bool Ore, bool Built, bool Bridge);

    private Column ColumnAt(int x, int y)
    {
        var cx = (int)Math.Floor(x / (double)ChunkPos.Size) * ChunkPos.Size;
        var cy = (int)Math.Floor(y / (double)ChunkPos.Size) * ChunkPos.Size;
        return ColumnsOf(cx, cy)[((x - cx) * ChunkPos.Size) + (y - cy)];
    }

    private Column[] ColumnsOf(int ox, int oy)
    {
        lock (_columns)
        {
            if (_columns.TryGetValue((ox, oy), out var cached))
            {
                return cached;
            }

            var columns = new Column[ChunkPos.Size * ChunkPos.Size];
            for (var lx = 0; lx < ChunkPos.Size; lx++)
            {
                for (var ly = 0; ly < ChunkPos.Size; ly++)
                {
                    columns[(lx * ChunkPos.Size) + ly] = Compute(ox + lx, oy + ly);
                }
            }

            if (_columns.Count >= ColumnCacheLimit)
            {
                _columns.Clear();
            }

            _columns[(ox, oy)] = columns;
            return columns;
        }
    }

    /// <summary>The smoothed terrain height, before rivers, roads and houses.</summary>
    private double Terrain(int x, int y)
    {
        var fx = ((x + 0.5) / _cell) - 0.5;
        var fy = ((y + 0.5) / _cell) - 0.5;
        int ix = (int)Math.Floor(fx), iy = (int)Math.Floor(fy);
        double tx = fx - ix, ty = fy - iy;
        var h00 = PlanHeight(ix, iy);
        var h10 = PlanHeight(ix + 1, iy);
        var h01 = PlanHeight(ix, iy + 1);
        var h11 = PlanHeight(ix + 1, iy + 1);
        var h = (h00 * (1 - tx) * (1 - ty)) + (h10 * tx * (1 - ty)) + (h01 * (1 - tx) * ty) + (h11 * tx * ty);
        if (h > 1)
        {
            // Detail grows with height so beaches stay low and hills get knobbly.
            h += (Noise.Fbm(_seed + 101, x / 24.0, y / 24.0, 3) - 0.5) * Math.Min(6, h / 3);
        }

        return h;
    }

    private double PlanHeight(int x, int y)
    {
        var c = new PlanCell(x, y);
        if (!Plan.Inside(c))
        {
            return -_island.SeaDepth;
        }

        var h = Plan.Height[x, y];
        return h > 0 ? h * _island.Height : h * _island.SeaDepth;
    }

    private double LakeLevel(int x, int y)
    {
        var fx = ((x + 0.5) / _cell) - 0.5;
        var fy = ((y + 0.5) / _cell) - 0.5;
        int ix = (int)Math.Floor(fx), iy = (int)Math.Floor(fy);
        var level = double.NegativeInfinity;
        foreach (var c in new[] { new PlanCell(ix, iy), new PlanCell(ix + 1, iy), new PlanCell(ix, iy + 1), new PlanCell(ix + 1, iy + 1) })
        {
            if (Plan.BiomeAt(c) == Biome.Lake && Plan.Inside(c))
            {
                level = Math.Max(level, Plan.Filled[c.X, c.Y] * _island.Height);
            }
        }

        return level;
    }

    private Column Compute(int x, int y)
    {
        var raw = Terrain(x, y);
        var top = (int)Math.Round(raw);
        var cell = CellAt(x, y);
        var biome = Plan.BiomeAt(cell);
        var water = 0;
        var built = false;
        Surface? forced = null;

        // Lakes fill any ground below their surface near them.
        var lake = LakeLevel(x, y);
        if (!double.IsNegativeInfinity(lake) && raw < lake)
        {
            water = (int)Math.Round(lake);
            forced = Surface.Earth;
        }

        // Rivers: the nearest channel wins. Banks slope down to the water.
        var inRiver = false;
        var fordable = false;
        if (Nearest(_rivers, cell, x, y) is { } river)
        {
            var half = river.Segment.Width / 2.0;
            var level = (int)Math.Floor(Math.Min(river.Segment.Level(river.T), raw - 1));
            if (river.Distance <= half)
            {
                var depth = river.Distance < half - 1 ? 1 + (river.Segment.Width / 4) : 1;
                top = Math.Min(top, level - depth);
                water = Math.Max(water, level);
                forced = river.Distance < half - 1 ? Surface.Gravel : Surface.Sand;
                inRiver = true;
                fordable = river.Segment.Fordable;
            }
            else if (river.Distance <= half + 4)
            {
                top = Math.Min(top, level + 1 + (int)(river.Distance - half));
                forced ??= Surface.Sand;
            }
        }

        // Roads are gravel. Where one meets a small river the bed rises to the surface as a ford;
        // a big river gets a plank bridge; lakes and the sea are left to ferries.
        var bridge = false;
        if (Nearest(_roads, cell, x, y) is { } road && road.Distance <= road.Segment.Width / 2.0)
        {
            if (inRiver && water > top && fordable)
            {
                top = water;
                water = 0;
                forced = Surface.Gravel;
            }
            else if (inRiver && water > top)
            {
                bridge = true;
            }
            else if (water <= top)
            {
                forced = road.Segment.Paved ? Surface.Cobbles : Surface.Gravel;
            }
        }

        // Settlement plots are levelled.
        if (_plots.TryGetValue(cell, out var plots))
        {
            foreach (var plot in plots)
            {
                if (plot.Contains(x, y) && water <= top)
                {
                    top = plot.Floor;
                    forced ??= plot.Ground;
                    built = true;
                }
            }
        }

        if (raw < 0.5 && water <= top)
        {
            water = 0;
        }

        var surface = forced ?? Natural(x, y, top, biome);
        if (top < 0 && forced is null)
        {
            surface = top < -6 ? Surface.Gravel : Surface.Sand;
        }

        return new Column(top, water, surface, biome is Biome.Hills or Biome.Mountains, built, bridge);
    }

    private Surface Natural(int x, int y, int top, Biome biome)
    {
        if (top > _island.Height * 0.82)
        {
            return Surface.Snow;
        }

        var slope = Math.Max(Math.Abs(Terrain(x + 1, y) - Terrain(x - 1, y)), Math.Abs(Terrain(x, y + 1) - Terrain(x, y - 1)));
        if (slope > 4 || (biome == Biome.Mountains && top > _island.Height * 0.5))
        {
            return Surface.Stone;
        }

        if (top <= 1)
        {
            return Surface.Sand;
        }

        return biome switch
        {
            Biome.Coast when top <= 3 => Surface.Sand,
            Biome.Moor or Biome.Heath => Surface.Heather,
            Biome.Marsh => Surface.Earth,
            _ => Surface.Grass,
        };
    }

    // ---- Rivers and roads --------------------------------------------------------------------------

    private sealed record Segment(int Ax, int Ay, int Bx, int By, double LevelA, double LevelB, int Width, bool Paved, bool Fordable = false)
    {
        public double Level(double t) => LevelA + ((LevelB - LevelA) * t);
    }

    private readonly record struct Hit(Segment Segment, double Distance, double T);

    private static Hit? Nearest(Dictionary<PlanCell, List<Segment>> index, PlanCell cell, int x, int y)
    {
        if (!index.TryGetValue(cell, out var segments))
        {
            return null;
        }

        Hit? best = null;
        foreach (var s in segments)
        {
            double dx = s.Bx - s.Ax, dy = s.By - s.Ay;
            var length = (dx * dx) + (dy * dy);
            var t = length == 0 ? 0 : Math.Clamp((((x - s.Ax) * dx) + ((y - s.Ay) * dy)) / length, 0, 1);
            double px = s.Ax + (t * dx) - x, py = s.Ay + (t * dy) - y;
            var distance = Math.Sqrt((px * px) + (py * py));
            if (best is null || distance < best.Value.Distance)
            {
                best = new Hit(s, distance, t);
            }
        }

        return best;
    }

    private void Index(Dictionary<PlanCell, List<Segment>> index, Segment segment)
    {
        // Register the segment with every plan cell its corridor touches.
        var reach = segment.Width + 6;
        int minX = (Math.Min(segment.Ax, segment.Bx) - reach) / _cell, maxX = (Math.Max(segment.Ax, segment.Bx) + reach) / _cell;
        int minY = (Math.Min(segment.Ay, segment.By) - reach) / _cell, maxY = (Math.Max(segment.Ay, segment.By) + reach) / _cell;
        for (var cx = minX; cx <= maxX; cx++)
        {
            for (var cy = minY; cy <= maxY; cy++)
            {
                var c = new PlanCell(cx, cy);
                if (Plan.Inside(c))
                {
                    if (!index.TryGetValue(c, out var list))
                    {
                        index[c] = list = [];
                    }

                    list.Add(segment);
                }
            }
        }
    }

    /// <summary>The river's surface where it leaves a cell: it only ever falls towards the sea.</summary>
    private double WaterLevel(PlanCell c) =>
        Plan.Height[c.X, c.Y] <= 0 ? 0
        : Plan.BiomeAt(c) == Biome.Lake ? Plan.Filled[c.X, c.Y] * _island.Height
        : Math.Max(0, (Plan.Filled[c.X, c.Y] * _island.Height) - 1);

    private void LayRivers()
    {
        foreach (var c in Plan.Cells().Where(Plan.IsRiver))
        {
            var d = Plan.Downstream[c.X, c.Y]!.Value;
            var (ax, ay) = Node(c);
            var (bx, by) = Node(d);
            var flow = Plan.Flow[c.X, c.Y] / Math.Max(1, _island.RiverThreshold);
            var width = Math.Clamp((int)Math.Round(2 + (Math.Sqrt(flow) * 2)), 3, 12);
            var from = WaterLevel(c);
            var to = Math.Min(from, WaterLevel(d));
            Index(_rivers, new Segment(ax, ay, bx, by, from, to, width, false, Plan.Flow[c.X, c.Y] < _island.FordLimit));
        }
    }

    private void LayRoads()
    {
        var towns = Plan.Settlements.Where(s => s.Kind >= SettlementKind.Town).Select(s => s.Cell).ToHashSet();
        foreach (var road in Plan.Roads)
        {
            for (var i = 0; i + 1 < road.Cells.Count; i++)
            {
                var (ax, ay) = Node(road.Cells[i]);
                var (bx, by) = Node(road.Cells[i + 1]);
                var paved = towns.Contains(road.Cells[i]) && towns.Contains(road.Cells[i + 1]);
                Index(_roads, new Segment(ax, ay, bx, by, 0, 0, road.Major ? 4 : 3, paved));
            }
        }
    }

    private void StampBridges(Chunk chunk, Materials m)
    {
        var origin = chunk.Position.Origin;
        var columns = ColumnsOf(origin.X, origin.Y);
        for (var lx = 0; lx < ChunkPos.Size; lx++)
        {
            for (var ly = 0; ly < ChunkPos.Size; ly++)
            {
                var column = columns[(lx * ChunkPos.Size) + ly];
                var deck = column.Water + 1;
                if (column.Bridge && deck >= origin.Z && deck < origin.Z + ChunkPos.Size)
                {
                    chunk.Set(lx, ly, deck - origin.Z, m.Planks);
                }
            }
        }
    }

    // ---- Settlements -----------------------------------------------------------------------------

    private sealed record Plot(int MinX, int MinY, int MaxX, int MaxY, int Floor, Surface Ground)
    {
        public bool Contains(int x, int y, int inset = 0) => x >= MinX - inset && x <= MaxX + inset && y >= MinY - inset && y <= MaxY + inset;
    }

    /// <summary>A house in a settlement: its doorway, and a cell to stand in inside.</summary>
    public sealed record Dwelling(BlockPos Door, BlockPos Inside);

    private sealed record House(int MinX, int MinY, int MaxX, int MaxY, int Floor, BlockPos Door, bool Stone);

    private bool InHouse(int x, int y) => _houses.TryGetValue(CellAt(x, y), out var houses) && houses.Any(h => x >= h.MinX && x <= h.MaxX && y >= h.MinY && y <= h.MaxY);

    /// <summary>The green's half-width, how many houses, how far they reach from the middle, and how long it takes to cross.</summary>
    private static (int Green, int Houses, int Reach, TimeSpan Crossing) SizeOf(SettlementKind kind) => kind switch
    {
        SettlementKind.City => (12, 32, 40, TimeSpan.FromHours(1.5)),
        SettlementKind.Town => (9, 18, 30, TimeSpan.FromHours(1)),
        SettlementKind.Village => (6, 8, 20, TimeSpan.FromMinutes(15)),
        _ => (3, 3, 12, TimeSpan.FromMinutes(5)),
    };

    private void BuildSettlements()
    {
        foreach (var settlement in Plan.Settlements)
        {
            var (cx, cy) = Node(settlement.Cell);
            var (green, houses, reach, crossing) = SizeOf(settlement.Kind);
            var stone = settlement.Kind >= SettlementKind.Town;
            var centreFloor = Math.Max(1, (int)Math.Round(Terrain(cx, cy)));
            // The green or square is levelled wherever it is dry; a river through it keeps its channel.
            AddPlot(settlement.Cell, new Plot(cx - green, cy - green, cx + green, cy + green, centreFloor, stone ? Surface.Cobbles : Surface.Grass));

            // Not HashCode.Combine: it is salted per process, and islands must come out the same every run.
            var random = new Random((int)(Noise.Hash(_seed + 501, settlement.Cell.X, settlement.Cell.Y) * int.MaxValue));
            var placed = new List<House>();
            for (var attempt = 0; attempt < houses * 8 && placed.Count < houses; attempt++)
            {
                var angle = random.NextDouble() * Math.Tau;
                var distance = green + 3 + (random.NextDouble() * (reach - green - 3));
                int w = random.Next(5, 8), d = random.Next(5, 7);
                var hx = cx + (int)Math.Round(Math.Cos(angle) * distance) - (w / 2);
                var hy = cy + (int)Math.Round(Math.Sin(angle) * distance) - (d / 2);
                var plot = new Plot(hx - 1, hy - 1, hx + w, hy + d, 0, Surface.Grass);
                if (placed.Any(h => Overlaps(plot, h)) || !Dry(plot) || NearRoad(plot))
                {
                    continue;
                }

                var floor = Math.Max(1, (int)Math.Round(Terrain(hx + (w / 2), hy + (d / 2))));
                if (Math.Abs(floor - centreFloor) > 6 || Corners(plot).Any(p => Math.Abs(Terrain(p.X, p.Y) - floor) > 3))
                {
                    continue;
                }

                // The door faces the green.
                var door = Math.Abs(Math.Cos(angle)) > Math.Abs(Math.Sin(angle))
                    ? new BlockPos(Math.Cos(angle) > 0 ? hx : hx + w - 1, hy + (d / 2), floor + 1)
                    : new BlockPos(hx + (w / 2), Math.Sin(angle) > 0 ? hy : hy + d - 1, floor + 1);
                var house = new House(hx, hy, hx + w - 1, hy + d - 1, floor, door, stone);
                placed.Add(house);
                AddPlot(CellAt(hx, hy), plot with { Floor = floor });
                AddPlot(CellAt(hx + w, hy + d), plot with { Floor = floor });
                foreach (var c in new[] { CellAt(hx, hy), CellAt(hx + w, hy + d), CellAt(hx, hy + d), CellAt(hx + w, hy) }.Distinct())
                {
                    if (!_houses.TryGetValue(c, out var list))
                    {
                        _houses[c] = list = [];
                    }

                    list.Add(house);
                }
            }

            _allHouses.AddRange(placed);
            _housesBySettlement[settlement] = placed;
            var kind = settlement.Kind.ToString().ToLowerInvariant();
            _areas.Add(new AreaDefinition
            {
                Id = Id.Of(_island.Id.Namespace, Slug(settlement.Name)),
                Name = settlement.Name,
                Bounds = new BlockBounds(new BlockPos(cx - reach, cy - reach, centreFloor - 8), new BlockPos(cx + reach, cy + reach, centreFloor + 16)),
                Kind = PlaceKind.Outdoor,
                Tier = TravelTier.Room,
                Crossing = crossing,
                Description = $"{settlement.Name} is a {kind} {Why(settlement.Reason)}.",
                Nouns = [settlement.Name.ToLowerInvariant(), kind],
                Tags = [kind, settlement.Reason.ToString().ToLowerInvariant(), "settlement"],
                Landmark = settlement.Kind >= SettlementKind.Town,
                Quarters = settlement.Kind == SettlementKind.Hamlet ? 1 : 3,
            });
        }
    }

    private static string Why(SiteReason reason) => reason switch
    {
        SiteReason.Ford => "that grew up at a ford",
        SiteReason.Bridge => "that grew up around a bridge",
        SiteReason.Confluence => "where two rivers meet",
        SiteReason.Harbour => "around a sheltered harbour",
        SiteReason.RiverMouth => "at a river mouth",
        SiteReason.Mine => "that lives by its mines",
        SiteReason.Crossroads => "at a crossroads",
        _ => "among good farmland",
    };

    private static string Slug(string name) => name.ToLowerInvariant().Replace(' ', '-');

    private static bool Overlaps(Plot a, House b) => a.MinX <= b.MaxX + 1 && a.MaxX >= b.MinX - 1 && a.MinY <= b.MaxY + 1 && a.MaxY >= b.MinY - 1;

    private static IEnumerable<(int X, int Y)> Corners(Plot p) => [(p.MinX, p.MinY), (p.MaxX, p.MinY), (p.MinX, p.MaxY), (p.MaxX, p.MaxY)];

    private bool Dry(Plot plot) =>
        Corners(plot).Append((X: (plot.MinX + plot.MaxX) / 2, Y: (plot.MinY + plot.MaxY) / 2)).All(p =>
            Terrain(p.X, p.Y) > 1 && double.IsNegativeInfinity(LakeLevel(p.X, p.Y)) &&
            (Nearest(_rivers, CellAt(p.X, p.Y), p.X, p.Y) is not { } r || r.Distance > (r.Segment.Width / 2.0) + 5));

    private bool NearRoad(Plot plot) =>
        Corners(plot).Append((X: (plot.MinX + plot.MaxX) / 2, Y: (plot.MinY + plot.MaxY) / 2)).Any(p =>
            Nearest(_roads, CellAt(p.X, p.Y), p.X, p.Y) is { } r && r.Distance <= (r.Segment.Width / 2.0) + 1);

    private void AddPlot(PlanCell cell, Plot plot)
    {
        if (!_plots.TryGetValue(cell, out var list))
        {
            _plots[cell] = list = [];
        }

        if (!list.Contains(plot))
        {
            list.Add(plot);
        }
    }

    private void StampHouses(Chunk chunk, Materials m)
    {
        var origin = chunk.Position.Origin;
        var cells = new[]
        {
            CellAt(origin.X, origin.Y), CellAt(origin.X + ChunkPos.Size - 1, origin.Y),
            CellAt(origin.X, origin.Y + ChunkPos.Size - 1), CellAt(origin.X + ChunkPos.Size - 1, origin.Y + ChunkPos.Size - 1),
        }.Distinct();
        foreach (var house in cells.SelectMany(c => _houses.GetValueOrDefault(c) ?? []).Distinct())
        {
            var wall = house.Stone ? m.Masonry : m.Planks;
            for (var x = house.MinX; x <= house.MaxX; x++)
            {
                for (var y = house.MinY; y <= house.MaxY; y++)
                {
                    var edge = x == house.MinX || x == house.MaxX || y == house.MinY || y == house.MaxY;
                    for (var z = house.Floor; z <= house.Floor + 4; z++)
                    {
                        ushort block;
                        if (z == house.Floor)
                        {
                            block = m.Planks;
                        }
                        else if (z == house.Floor + 4)
                        {
                            block = m.Thatch;
                        }
                        else if (edge)
                        {
                            var doorway = x == house.Door.X && y == house.Door.Y && z <= house.Floor + 2;
                            block = doorway ? (ushort)0 : wall;
                        }
                        else
                        {
                            block = 0;
                        }

                        Put(chunk, x, y, z, block);
                    }
                }
            }
        }
    }

    // ---- Trees -----------------------------------------------------------------------------------

    private void StampTrees(Chunk chunk, Materials m)
    {
        var origin = chunk.Position.Origin;
        var minGx = (int)Math.Floor((origin.X - 3) / (double)TreeGrid);
        var maxGx = (int)Math.Floor((origin.X + ChunkPos.Size + 3) / (double)TreeGrid);
        var minGy = (int)Math.Floor((origin.Y - 3) / (double)TreeGrid);
        var maxGy = (int)Math.Floor((origin.Y + ChunkPos.Size + 3) / (double)TreeGrid);
        for (var gx = minGx; gx <= maxGx; gx++)
        {
            for (var gy = minGy; gy <= maxGy; gy++)
            {
                if (Tree(gx, gy) is not { } tree)
                {
                    continue;
                }

                var (x, y, ground, height) = tree;
                if (ground + height + 2 < origin.Z || ground > origin.Z + ChunkPos.Size)
                {
                    continue;
                }

                for (var z = ground + 1; z <= ground + height; z++)
                {
                    Put(chunk, x, y, z, m.Wood);
                }

                for (var dx = -2; dx <= 2; dx++)
                {
                    for (var dy = -2; dy <= 2; dy++)
                    {
                        for (var dz = height - 1; dz <= height + 1; dz++)
                        {
                            var corner = Math.Abs(dx) == 2 && Math.Abs(dy) == 2;
                            if (corner || (dx == 0 && dy == 0 && dz <= height) || (dz == height + 1 && (Math.Abs(dx) == 2 || Math.Abs(dy) == 2)))
                            {
                                continue;
                            }

                            Put(chunk, x + dx, y + dy, ground + dz, m.Leaves, onlyIntoAir: true);
                        }
                    }
                }
            }
        }
    }

    private (int X, int Y, int Ground, int Height)? Tree(int gx, int gy)
    {
        var x = (gx * TreeGrid) + (int)(Noise.Hash(_seed + 401, gx, gy) * TreeGrid);
        var y = (gy * TreeGrid) + (int)(Noise.Hash(_seed + 402, gx, gy) * TreeGrid);
        if (x < 0 || y < 0 || x >= _width || y >= _width)
        {
            return null;
        }

        var density = Plan.BiomeAt(CellAt(x, y)) switch
        {
            Biome.Forest => 0.75,
            Biome.Hills => 0.12,
            Biome.Grassland => 0.05,
            Biome.Marsh or Biome.Heath => 0.04,
            _ => 0,
        };
        if (Noise.Hash(_seed + 403, gx, gy) >= density)
        {
            return null;
        }

        var column = ColumnAt(x, y);
        if (column.Built || column.Water > column.Top || column.Surface is not Surface.Grass || column.Top < 2 || InHouse(x, y) ||
            (Nearest(_roads, CellAt(x, y), x, y) is { } road && road.Distance <= (road.Segment.Width / 2.0) + 3))
        {
            return null;
        }

        return (x, y, column.Top, 4 + (int)(Noise.Hash(_seed + 404, gx, gy) * 3));
    }

    private static void Put(Chunk chunk, int x, int y, int z, ushort block, bool onlyIntoAir = false)
    {
        var origin = chunk.Position.Origin;
        int lx = x - origin.X, ly = y - origin.Y, lz = z - origin.Z;
        if (lx < 0 || ly < 0 || lz < 0 || lx >= ChunkPos.Size || ly >= ChunkPos.Size || lz >= ChunkPos.Size)
        {
            return;
        }

        if (onlyIntoAir && chunk[lx, ly, lz] != 0)
        {
            return;
        }

        chunk.Set(lx, ly, lz, block);
    }

    // ---- Set pieces ------------------------------------------------------------------------------

    private void MarkSetPieces()
    {
        foreach (var piece in Plan.SetPieces)
        {
            var (x, y) = Node(piece.Cell);
            var z = (int)Math.Round(Terrain(x, y));
            _areas.Add(new AreaDefinition
            {
                Id = piece.Rule.Place,
                Name = piece.Rule.Place.Name.Replace('-', ' '),
                Bounds = new BlockBounds(new BlockPos(x - 12, y - 12, z - 8), new BlockPos(x + 12, y + 12, z + 16)),
                Tags = ["set-piece"],
                Landmark = piece.Rule.High,
            });
        }
    }

    // ---- Materials -------------------------------------------------------------------------------

    private sealed class Materials
    {
        private readonly ushort[] _surfaces;

        public Materials(MaterialPalette palette)
        {
            ushort M(string name, string fallback = "stone")
            {
                var id = Id.Of("base", name);
                return palette.Contains(id) ? palette.IndexOf(id) : palette.Contains(Id.Of("base", fallback)) ? palette.IndexOf(Id.Of("base", fallback)) : (ushort)0;
            }

            Bedrock = M("bedrock");
            Stone = M("stone");
            Earth = M("earth");
            Water = M("water", "air");
            Ore = M("iron-ore");
            Wood = M("wood");
            Leaves = M("leaves", "air");
            Planks = M("planks");
            Masonry = M("masonry");
            Thatch = M("thatch");
            _surfaces = new ushort[Enum.GetValues<Surface>().Length];
            _surfaces[(int)Surface.Grass] = M("grass");
            _surfaces[(int)Surface.Sand] = M("sand");
            _surfaces[(int)Surface.Gravel] = M("gravel");
            _surfaces[(int)Surface.Earth] = Earth;
            _surfaces[(int)Surface.Stone] = Stone;
            _surfaces[(int)Surface.Heather] = M("heather", "grass");
            _surfaces[(int)Surface.Snow] = M("snow");
            _surfaces[(int)Surface.Cobbles] = M("cobbles");
            _surfaces[(int)Surface.Planks] = Planks;
        }

        public ushort Bedrock { get; }

        public ushort Stone { get; }

        public ushort Earth { get; }

        public ushort Water { get; }

        public ushort Ore { get; }

        public ushort Wood { get; }

        public ushort Leaves { get; }

        public ushort Planks { get; }

        public ushort Masonry { get; }

        public ushort Thatch { get; }

        public ushort Of(Surface surface) => _surfaces[(int)surface];
    }

    /// <summary>A one-line summary of a settlement for previews.</summary>
    public static string Describe(Settlement s) =>
        string.Create(CultureInfo.InvariantCulture, $"{s.Kind,-8} {s.Name,-16} {s.Reason,-11} cell {s.Cell.X},{s.Cell.Y}");
}
