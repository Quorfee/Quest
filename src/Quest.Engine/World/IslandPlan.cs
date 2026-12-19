using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Packs;

namespace Quest.Engine.World;

/// <summary>What covers a plan cell.</summary>
public enum Biome
{
    Ocean,
    Lake,
    Coast,
    Grassland,
    Forest,
    Heath,
    Moor,
    Marsh,
    Hills,
    Mountains,
}

public enum SettlementKind
{
    Hamlet,
    Village,
    Town,
    City,
}

/// <summary>Why a settlement grew where it did.</summary>
public enum SiteReason
{
    Ford,
    Bridge,
    Confluence,
    Harbour,
    RiverMouth,
    Mine,
    Farmland,
    Crossroads,
}

public enum CrossingKind
{
    Ford,
    Bridge,
    Ferry,
}

public readonly record struct PlanCell(int X, int Y)
{
    public PlanCell Offset(int dx, int dy) => new(X + dx, Y + dy);

    public double DistanceTo(PlanCell other) => Math.Sqrt(((X - other.X) * (X - other.X)) + ((Y - other.Y) * (Y - other.Y)));
}

public sealed record Settlement(string Name, SettlementKind Kind, PlanCell Cell, SiteReason Reason);

public sealed record Road(IReadOnlyList<PlanCell> Cells, bool Major);

public sealed record Crossing(PlanCell Cell, CrossingKind Kind);

public sealed record SetPiece(SetPieceRule Rule, PlanCell Cell);

/// <summary>
/// The coarse plan of an island, built in stages from a seed so the geography is plausible: rivers run
/// downhill to lakes or the sea, the west is wetter, villages grow at fords, bridges, harbours and
/// confluences, and roads take the easy ground and cross water at fords, bridges or ferries.
/// The same seed always gives the same island.
/// </summary>
public sealed class IslandPlan
{
    private static readonly (int Dx, int Dy)[] Neighbours8 = [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];

    private readonly int _seed;

    public IslandPlan(IslandDefinition definition, int seed)
    {
        Definition = definition;
        _seed = seed;
        Size = Math.Max(16, definition.Size);
        Height = new double[Size, Size];
        Filled = new double[Size, Size];
        Rain = new double[Size, Size];
        Warmth = new double[Size, Size];
        Flow = new double[Size, Size];
        Biomes = new Biome[Size, Size];
        Downstream = new PlanCell?[Size, Size];

        Shape();
        Climate();
        Drain();
        Classify();
        Site();
        Connect();
        PlaceSetPieces();
    }

    public IslandDefinition Definition { get; }

    /// <summary>The island a story uses: its <c>island</c> setting, else the first loaded, else the defaults.</summary>
    public static IslandDefinition Choose(GameContent content) =>
        (content.Setting("island") is { } id ? content.Islands.GetValueOrDefault(Id.Qualify(id, "base")) : null)
        ?? content.Islands.Values.FirstOrDefault()
        ?? new IslandDefinition { Id = Id.Of("base", "island"), Name = "the island" };

    public int Size { get; }

    /// <summary>Terrain height per cell: below 0 is sea, 1 the highest peak.</summary>
    public double[,] Height { get; }

    /// <summary>Height with every hollow filled to its spill point: lakes sit where this is above <see cref="Height"/>.</summary>
    public double[,] Filled { get; }

    /// <summary>Rainfall, 0 to 1. Fronts come from the west, so the west is wetter and hills cast rain shadows.</summary>
    public double[,] Rain { get; }

    /// <summary>Relative warmth, 0 to 1: colder to the north and with height.</summary>
    public double[,] Warmth { get; }

    /// <summary>Rain-weighted drainage through each cell.</summary>
    public double[,] Flow { get; }

    public Biome[,] Biomes { get; }

    /// <summary>Where water leaves each land cell, or null at the sea or a lake.</summary>
    public PlanCell?[,] Downstream { get; }

    public List<Settlement> Settlements { get; } = [];

    public List<Road> Roads { get; } = [];

    public List<Crossing> Crossings { get; } = [];

    public List<SetPiece> SetPieces { get; } = [];

    public bool Inside(PlanCell c) => c.X >= 0 && c.Y >= 0 && c.X < Size && c.Y < Size;

    public bool IsLand(PlanCell c) => Inside(c) && Biomes[c.X, c.Y] is not (Biome.Ocean or Biome.Lake);

    public bool IsRiver(PlanCell c) => IsLand(c) && Flow[c.X, c.Y] >= Definition.RiverThreshold && Downstream[c.X, c.Y] is not null;

    public bool IsWater(PlanCell c) => Inside(c) && Biomes[c.X, c.Y] is Biome.Ocean or Biome.Lake;

    public Biome BiomeAt(PlanCell c) => Inside(c) ? Biomes[c.X, c.Y] : Biome.Ocean;

    public IEnumerable<PlanCell> Cells()
    {
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                yield return new PlanCell(x, y);
            }
        }
    }

    private IEnumerable<PlanCell> Around(PlanCell c) => Neighbours8.Select(d => c.Offset(d.Dx, d.Dy)).Where(Inside);

    // ---- Stage 1: coastline and heightmap --------------------------------------------------------

    private void Shape()
    {
        var land = Math.Clamp(Definition.Land, 0.2, 0.9);
        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                double u = (double)x / Size, v = (double)y / Size;

                // A warped radial mask keeps the sea all round, with a ragged, bay-cut coast.
                var wx = u + (0.12 * (Noise.Fbm(_seed + 11, u * 3, v * 3, 3) - 0.5));
                var wy = v + (0.12 * (Noise.Fbm(_seed + 12, u * 3, v * 3, 3) - 0.5));
                var d = Math.Sqrt(((wx - 0.5) * (wx - 0.5)) + ((wy - 0.5) * (wy - 0.5))) * 2;
                var mask = 1 - Smooth(land - 0.25, land + 0.25, d);

                var hills = Noise.Fbm(_seed, u * 4, v * 4, 5);
                var ridges = 1 - Math.Abs((Noise.Fbm(_seed + 7, u * 3, v * 3, 4) * 2) - 1);
                var h = (0.55 * hills) + (0.35 * ridges * ridges * mask) + (0.75 * mask) - 0.75;
                Height[x, y] = Math.Clamp(h, -1, 1);
            }
        }

        // Keep one main island: land not joined to the biggest landmass sinks a little below the sea.
        var main = LargestLandmass();
        var top = 0.0;
        foreach (var c in Cells())
        {
            if (Height[c.X, c.Y] > 0 && !main.Contains(c))
            {
                Height[c.X, c.Y] = -0.02;
            }

            top = Math.Max(top, Height[c.X, c.Y]);
        }

        // Stretch land heights so the highest peak is 1, and lift lowland a little off the sea.
        foreach (var c in Cells())
        {
            ref var h = ref Height[c.X, c.Y];
            if (h > 0)
            {
                h = 0.02 + (0.98 * Math.Pow(h / Math.Max(top, 0.001), 1.7));
            }
        }
    }

    private HashSet<PlanCell> LargestLandmass()
    {
        var seen = new HashSet<PlanCell>();
        var best = new HashSet<PlanCell>();
        foreach (var start in Cells().Where(c => Height[c.X, c.Y] > 0))
        {
            if (seen.Contains(start))
            {
                continue;
            }

            var mass = new HashSet<PlanCell> { start };
            var queue = new Queue<PlanCell>([start]);
            seen.Add(start);
            while (queue.TryDequeue(out var c))
            {
                foreach (var n in Around(c).Where(n => Height[n.X, n.Y] > 0 && seen.Add(n)))
                {
                    mass.Add(n);
                    queue.Enqueue(n);
                }
            }

            if (mass.Count > best.Count)
            {
                best = mass;
            }
        }

        return best;
    }

    // ---- Stage 2: climate ----------------------------------------------------------------------

    private void Climate()
    {
        // Fronts come in off the western sea carrying moisture, dropping it as the land rises.
        for (var y = 0; y < Size; y++)
        {
            var moisture = 1.0;
            var previous = 0.0;
            for (var x = 0; x < Size; x++)
            {
                var h = Math.Max(0, Height[x, y]);
                if (Height[x, y] <= 0)
                {
                    moisture = Math.Min(1, moisture + 0.04);
                    Rain[x, y] = moisture * 0.5;
                }
                else
                {
                    var rise = Math.Max(0, h - previous);
                    var rain = Math.Min(moisture, (moisture * 0.035) + (rise * moisture * 4) + (h * moisture * 0.04));
                    moisture = Math.Max(0.15, moisture - (rain * 0.3));
                    Rain[x, y] = rain;
                }

                previous = h;
            }
        }

        var max = Cells().Where(IsLandHeight).Select(c => Rain[c.X, c.Y]).DefaultIfEmpty(1).Max();
        foreach (var c in Cells())
        {
            Rain[c.X, c.Y] = Math.Clamp(Rain[c.X, c.Y] / max, 0, 1);
            Warmth[c.X, c.Y] = Math.Clamp(1 - (0.35 * c.Y / Size) - (0.9 * Math.Max(0, Height[c.X, c.Y])), 0, 1);
        }
    }

    private bool IsLandHeight(PlanCell c) => Height[c.X, c.Y] > 0;

    // ---- Stage 3: hydrology ----------------------------------------------------------------------

    private void Drain()
    {
        // Priority flood from the sea: every land cell gets a path down to the sea, and hollows fill
        // to their spill point (those become lakes).
        const double Epsilon = 1e-5;
        var done = new bool[Size, Size];
        var queue = new PriorityQueue<PlanCell, double>();
        foreach (var c in Cells())
        {
            Filled[c.X, c.Y] = Height[c.X, c.Y];
            if (Height[c.X, c.Y] <= 0)
            {
                done[c.X, c.Y] = true;
                if (Around(c).Any(IsLandHeight))
                {
                    queue.Enqueue(c, Height[c.X, c.Y]);
                }
            }
        }

        var order = new List<PlanCell>();
        while (queue.TryDequeue(out var c, out _))
        {
            foreach (var n in Around(c))
            {
                if (done[n.X, n.Y])
                {
                    continue;
                }

                done[n.X, n.Y] = true;
                Filled[n.X, n.Y] = Math.Max(Height[n.X, n.Y], Filled[c.X, c.Y] + Epsilon);
                Downstream[n.X, n.Y] = c;
                order.Add(n);
                queue.Enqueue(n, Filled[n.X, n.Y]);
            }
        }

        // Prefer the steepest way down where there is one, so rivers wander less than the flood order.
        foreach (var c in order)
        {
            var lowest = Around(c).Where(n => Filled[n.X, n.Y] < Filled[c.X, c.Y]).OrderBy(n => Filled[n.X, n.Y]).ThenBy(n => n.X).ThenBy(n => n.Y).FirstOrDefault(new PlanCell(-1, -1));
            if (Inside(lowest))
            {
                Downstream[c.X, c.Y] = lowest;
            }
        }

        // Rain gathers downstream, highest cells first.
        foreach (var c in order.OrderByDescending(c => Filled[c.X, c.Y]))
        {
            Flow[c.X, c.Y] += 1 + (Rain[c.X, c.Y] * 2);
            if (Downstream[c.X, c.Y] is { } d && Height[d.X, d.Y] > 0)
            {
                Flow[d.X, d.Y] += Flow[c.X, c.Y];
            }
        }
    }

    // ---- Stage 2b: biomes, from rain, height, exposure and drainage -------------------------------

    private void Classify()
    {
        foreach (var c in Cells())
        {
            var h = Height[c.X, c.Y];
            var rain = Rain[c.X, c.Y];
            var nearSea = Around(c).Any(n => Height[n.X, n.Y] <= 0);
            Biomes[c.X, c.Y] = h switch
            {
                <= 0 => Biome.Ocean,
                _ when Filled[c.X, c.Y] - h > 0.004 => Biome.Lake,
                _ when nearSea && h < 0.06 => Biome.Coast,
                > 0.72 => Biome.Mountains,
                > 0.5 => rain > 0.45 ? Biome.Moor : Biome.Hills,
                _ when h < 0.12 && rain > 0.45 && Flow[c.X, c.Y] > Definition.RiverThreshold * 0.6 => Biome.Marsh,
                _ when rain > 0.38 && Noise.Fbm(_seed + 31, c.X / 9.0, c.Y / 9.0, 3) > 0.42 => Biome.Forest,
                _ when rain < 0.18 => Biome.Heath,
                _ => Biome.Grassland,
            };
        }

        // Lakes drain from their outflow; inside a lake water has nowhere to go.
        foreach (var c in Cells().Where(c => Biomes[c.X, c.Y] == Biome.Lake))
        {
            Downstream[c.X, c.Y] = null;
        }
    }

    // ---- Stage 4: settlements by logic -----------------------------------------------------------

    private void Site()
    {
        var random = new Random(_seed ^ 0x5e771e);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var candidates = new List<(PlanCell Cell, double Score, SiteReason Reason)>();
        foreach (var c in Cells().Where(IsLand))
        {
            var biome = BiomeAt(c);
            if (biome is Biome.Mountains or Biome.Marsh)
            {
                continue;
            }

            var score = 0.0;
            var reason = SiteReason.Farmland;
            void Consider(double points, SiteReason why)
            {
                score += points;
                if (points >= 3 && (reason == SiteReason.Farmland || points > 3))
                {
                    reason = why;
                }
            }

            var inflows = Around(c).Count(n => IsRiver(n) && Downstream[n.X, n.Y] == c);
            if (IsRiver(c))
            {
                Consider(Flow[c.X, c.Y] < Definition.FordLimit ? 3 : 3.5, Flow[c.X, c.Y] < Definition.FordLimit ? SiteReason.Ford : SiteReason.Bridge);
                if (inflows >= 2)
                {
                    Consider(4, SiteReason.Confluence);
                }

                if (Downstream[c.X, c.Y] is { } d && Height[d.X, d.Y] <= 0)
                {
                    Consider(5, SiteReason.RiverMouth);
                }
            }

            // A harbour wants a bay: sea on a few sides, sheltered on the rest.
            var sea = Around(c).Count(n => Height[n.X, n.Y] <= 0);
            if (sea == 3 && Noise.Hash(_seed + 43, c.X, c.Y) < 0.35)
            {
                Consider(3.5, SiteReason.Harbour);
            }
            else if (sea > 0)
            {
                score += 0.5;
            }

            if (biome == Biome.Hills && Around(c).Any(n => BiomeAt(n) == Biome.Mountains) && Noise.Fbm(_seed + 41, c.X / 6.0, c.Y / 6.0, 2) > 0.6)
            {
                Consider(3, SiteReason.Mine);
            }

            var slope = Around(c).Max(n => Math.Abs(Height[n.X, n.Y] - Height[c.X, c.Y]));
            score += Math.Max(0, 2 - (slope * 40));
            score += biome is Biome.Grassland ? 1.5 : biome is Biome.Forest or Biome.Coast ? 0.5 : 0;
            score += random.NextDouble() * 0.5;
            candidates.Add((c, score, reason));
        }

        candidates.Sort((a, b) => b.Score.CompareTo(a.Score) is var order and not 0 ? order : a.Cell.X != b.Cell.X ? a.Cell.X.CompareTo(b.Cell.X) : a.Cell.Y.CompareTo(b.Cell.Y));
        var plan = new (SettlementKind Kind, int Count, double Spacing)[]
        {
            (SettlementKind.City, Definition.Cities, Size / 4.0),
            (SettlementKind.Town, Definition.Towns, Size / 7.0),
            (SettlementKind.Village, Definition.Villages, Size / 14.0),
            (SettlementKind.Hamlet, Definition.Hamlets, Size / 22.0),
        };
        foreach (var (kind, count, spacing) in plan)
        {
            var placed = 0;
            foreach (var (cell, _, reason) in candidates)
            {
                if (placed >= count)
                {
                    break;
                }

                if (Settlements.Any(s => s.Cell.DistanceTo(cell) < Math.Max(spacing, Spacing(s.Kind))))
                {
                    continue;
                }

                Settlements.Add(new Settlement(Name(random, names, reason), kind, cell, reason));
                placed++;
            }
        }

        double Spacing(SettlementKind kind) => kind switch
        {
            SettlementKind.City => Size / 10.0,
            SettlementKind.Town => Size / 14.0,
            SettlementKind.Village => Size / 20.0,
            _ => Size / 26.0,
        };
    }

    private string Name(Random random, HashSet<string> used, SiteReason reason)
    {
        // Names say something about the place: fords end in -ford, harbours in -mouth or -hithe.
        var ends = reason switch
        {
            SiteReason.Ford => ["ford"],
            SiteReason.Bridge => ["bridge", "ford"],
            SiteReason.RiverMouth or SiteReason.Harbour => ["mouth", "hithe", "wick"],
            _ => Definition.NameEnds.Where(e => e is not ("ford" or "bridge" or "mouth" or "hithe")).ToArray(),
        };
        for (var attempt = 0; attempt < 50; attempt++)
        {
            var start = Definition.NameStarts[random.Next(Definition.NameStarts.Count)];
            var middle = Definition.NameMiddles.Count > 0 && random.NextDouble() < 0.25 ? Definition.NameMiddles[random.Next(Definition.NameMiddles.Count)] : string.Empty;
            var end = ends.Length > 0 ? ends[random.Next(ends.Length)] : "ton";
            var name = start + middle + end;
            if (used.Add(name))
            {
                return name;
            }
        }

        var fallback = $"{Definition.NameStarts[0]}{used.Count}";
        used.Add(fallback);
        return fallback;
    }

    // ---- Stage 5: roads as least-cost paths, with crossings -----------------------------------------

    private void Connect()
    {
        if (Settlements.Count < 2)
        {
            return;
        }

        var onRoad = new HashSet<PlanCell>();
        var links = new HashSet<(int, int)>();

        // A spanning tree joins everyone; towns and cities also link to their two nearest peers.
        var inTree = new List<int> { 0 };
        while (inTree.Count < Settlements.Count)
        {
            var best = (From: -1, To: -1, Distance: double.MaxValue);
            for (var i = 0; i < Settlements.Count; i++)
            {
                if (inTree.Contains(i))
                {
                    continue;
                }

                foreach (var j in inTree)
                {
                    var d = Settlements[i].Cell.DistanceTo(Settlements[j].Cell);
                    if (d < best.Distance)
                    {
                        best = (j, i, d);
                    }
                }
            }

            inTree.Add(best.To);
            links.Add((Math.Min(best.From, best.To), Math.Max(best.From, best.To)));
        }

        var major = Settlements.Select((s, i) => (s, i)).Where(x => x.s.Kind >= SettlementKind.Town).ToList();
        foreach (var (s, i) in major)
        {
            foreach (var (_, j) in major.Where(o => o.i != i).OrderBy(o => o.s.Cell.DistanceTo(s.Cell)).Take(2))
            {
                links.Add((Math.Min(i, j), Math.Max(i, j)));
            }
        }

        // Build major roads first so lesser ones join them.
        foreach (var (a, b) in links.OrderByDescending(l => (int)Settlements[l.Item1].Kind + (int)Settlements[l.Item2].Kind).ThenBy(l => l.Item1).ThenBy(l => l.Item2))
        {
            var path = PathBetween(Settlements[a].Cell, Settlements[b].Cell, onRoad);
            if (path is null)
            {
                continue;
            }

            var isMajor = Settlements[a].Kind >= SettlementKind.Town && Settlements[b].Kind >= SettlementKind.Town;
            Roads.Add(new Road(path, isMajor));
            foreach (var cell in path)
            {
                onRoad.Add(cell);
                if (Crossings.All(x => x.Cell != cell))
                {
                    if (BiomeAt(cell) == Biome.Lake)
                    {
                        Crossings.Add(new Crossing(cell, CrossingKind.Ferry));
                    }
                    else if (IsRiver(cell))
                    {
                        Crossings.Add(new Crossing(cell, Flow[cell.X, cell.Y] < Definition.FordLimit ? CrossingKind.Ford : CrossingKind.Bridge));
                    }
                }
            }
        }
    }

    private bool Flows(PlanCell a, PlanCell b) =>
        (IsRiver(a) && Downstream[a.X, a.Y] == b) || (IsRiver(b) && Downstream[b.X, b.Y] == a);

    private List<PlanCell>? PathBetween(PlanCell from, PlanCell to, HashSet<PlanCell> onRoad)
    {
        double Cost(PlanCell a, PlanCell b)
        {
            if (!Inside(b) || Height[b.X, b.Y] <= 0)
            {
                return double.PositiveInfinity;
            }

            var diagonal = a.X != b.X && a.Y != b.Y;
            if (diagonal && Flows(new PlanCell(b.X, a.Y), new PlanCell(a.X, b.Y)))
            {
                // A diagonal step would slip between two river cells without crossing either.
                return double.PositiveInfinity;
            }

            var step = diagonal ? 1.414 : 1;
            var climb = Math.Abs(Height[b.X, b.Y] - Height[a.X, a.Y]) * 60;
            var ground = BiomeAt(b) switch
            {
                Biome.Mountains => 8,
                Biome.Marsh => 5,
                Biome.Moor => 2,
                Biome.Forest => 1.6,
                Biome.Hills => 1.5,
                Biome.Lake => 25,
                _ => 1,
            };
            var water = IsRiver(b) && !onRoad.Contains(b) ? (Flow[b.X, b.Y] < Definition.FordLimit ? 3 : 8) : 0;
            var cost = (step * ground) + climb + water;
            return onRoad.Contains(b) ? cost * 0.35 : cost;
        }

        var open = new PriorityQueue<PlanCell, double>();
        var spent = new Dictionary<PlanCell, double> { [from] = 0 };
        var came = new Dictionary<PlanCell, PlanCell>();
        open.Enqueue(from, 0);
        while (open.TryDequeue(out var current, out _))
        {
            if (current == to)
            {
                var path = new List<PlanCell> { to };
                while (came.TryGetValue(path[^1], out var back))
                {
                    path.Add(back);
                }

                path.Reverse();
                return path;
            }

            foreach (var (dx, dy) in Neighbours8)
            {
                var next = current.Offset(dx, dy);
                var cost = Cost(current, next);
                if (double.IsInfinity(cost))
                {
                    continue;
                }

                var total = spent[current] + cost;
                if (!spent.TryGetValue(next, out var known) || total < known)
                {
                    spent[next] = total;
                    came[next] = current;
                    open.Enqueue(next, total + (next.DistanceTo(to) * 0.9));
                }
            }
        }

        return null;
    }

    // ---- Stage 6: set pieces placed by pack rules ------------------------------------------------

    private void PlaceSetPieces()
    {
        var roadCells = Roads.SelectMany(r => r.Cells).ToHashSet();
        foreach (var rule in Definition.SetPieces)
        {
            var best = Cells()
                .Where(c => IsLand(c) && (rule.Biomes.Count == 0 || rule.Biomes.Contains(BiomeAt(c).ToString(), StringComparer.OrdinalIgnoreCase)))
                .Where(c => Settlements.All(s => s.Cell.DistanceTo(c) >= rule.Remote) && SetPieces.All(p => p.Cell.DistanceTo(c) >= 3))
                .Where(c => rule.Near switch
                {
                    "river" => Around(c).Append(c).Any(IsRiver),
                    "coast" => Around(c).Any(n => Height[n.X, n.Y] <= 0),
                    "road" => Around(c).Append(c).Any(roadCells.Contains),
                    "lake" => Around(c).Any(n => BiomeAt(n) == Biome.Lake),
                    "settlement" => Settlements.Any(s => s.Cell.DistanceTo(c) <= 3),
                    _ => true,
                })
                .OrderByDescending(c => (rule.High ? Height[c.X, c.Y] : -Height[c.X, c.Y]) + (Noise.Hash(_seed + 91, c.X, c.Y) * 0.05))
                .Cast<PlanCell?>()
                .FirstOrDefault();
            if (best is { } cell)
            {
                SetPieces.Add(new SetPiece(rule, cell));
            }
        }
    }

    private static double Smooth(double edge0, double edge1, double x)
    {
        var t = Math.Clamp((x - edge0) / (edge1 - edge0), 0, 1);
        return t * t * (3 - (2 * t));
    }
}

/// <summary>Deterministic value noise: the same seed and coordinates always give the same value.</summary>
public static class Noise
{
    /// <summary>A hash of integer coordinates to [0, 1).</summary>
    public static double Hash(int seed, int x, int y)
    {
        unchecked
        {
            var h = (uint)seed * 0x9E3779B1u;
            h ^= (uint)x * 0x85EBCA77u;
            h = (h << 13) | (h >> 19);
            h ^= (uint)y * 0xC2B2AE3Du;
            h ^= h >> 16;
            h *= 0x7FEB352Du;
            h ^= h >> 15;
            h *= 0x846CA68Bu;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (double)0x1000000;
        }
    }

    /// <summary>Smoothly interpolated value noise at real coordinates, in [0, 1].</summary>
    public static double Value(int seed, double x, double y)
    {
        var x0 = (int)Math.Floor(x);
        var y0 = (int)Math.Floor(y);
        double tx = x - x0, ty = y - y0;
        tx = tx * tx * (3 - (2 * tx));
        ty = ty * ty * (3 - (2 * ty));
        var a = Hash(seed, x0, y0);
        var b = Hash(seed, x0 + 1, y0);
        var c = Hash(seed, x0, y0 + 1);
        var d = Hash(seed, x0 + 1, y0 + 1);
        return (a + ((b - a) * tx)) + (((c + ((d - c) * tx)) - (a + ((b - a) * tx))) * ty);
    }

    /// <summary>Fractal noise: octaves of value noise, each finer and fainter, in [0, 1].</summary>
    public static double Fbm(int seed, double x, double y, int octaves)
    {
        double total = 0, amplitude = 1, norm = 0, frequency = 1;
        for (var i = 0; i < octaves; i++)
        {
            total += Value(seed + (i * 101), x * frequency, y * frequency) * amplitude;
            norm += amplitude;
            amplitude *= 0.5;
            frequency *= 2;
        }

        return total / norm;
    }
}
