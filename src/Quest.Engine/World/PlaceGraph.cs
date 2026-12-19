using Quest.Engine.Parsing;

namespace Quest.Engine.World;

/// <summary>
/// The derived layer: places recognised from the blocks and joined by portals. The expensive part,
/// classifying every standing cell, is cached per chunk and redone only for chunks that change, so
/// digging through a wall adds a portal and bricking up a door removes one.
/// </summary>
public sealed class PlaceGraph
{
    private const int CoverHeight = 8;
    private const int CountryTile = 32;

    private readonly VoxelWorld _world;
    private readonly IReadOnlyList<AreaDefinition> _areas;
    private readonly Dictionary<ChunkPos, (int Version, List<Cell> Cells)> _cellCache = [];
    private readonly Dictionary<BlockPos, Place> _placeByCell = [];
    private readonly Dictionary<string, Place> _places = new(StringComparer.Ordinal);
    private int _nextKey = 1;

    public PlaceGraph(VoxelWorld world, IEnumerable<AreaDefinition> areas)
    {
        _world = world;
        _areas = [.. areas.OrderBy(a => a.Bounds.Width * a.Bounds.Depth)];
        Rebuild();
    }

    /// <summary>Bumped whenever places or portals change.</summary>
    public int Version { get; private set; }

    public IReadOnlyCollection<Place> Places => _places.Values;

    /// <summary>Door cells: standing cells in a narrow gap that belong to no place.</summary>
    public IReadOnlySet<BlockPos> Doors { get; private set; } = new HashSet<BlockPos>();

    public Place? Find(string key) => _places.GetValueOrDefault(key);

    /// <summary>The place a standing cell belongs to; door cells belong to the place you came from.</summary>
    public Place? PlaceAt(BlockPos cell) => _placeByCell.GetValueOrDefault(cell);

    /// <summary>The place nearest a position, for things standing in odd spots (a door, a ledge).</summary>
    public Place? NearestPlace(BlockPos position)
    {
        for (var dz = 0; dz <= 2; dz++)
        {
            foreach (var z in new[] { position.Z - dz, position.Z + dz }.Distinct())
            {
                if (_placeByCell.TryGetValue(position with { Z = z }, out var place))
                {
                    return place;
                }
            }
        }

        return _places.Values.Where(p => p.Cells.Count > 0).MinBy(p => p.Anchor.DistanceTo(position));
    }

    /// <summary>Recomputes cells only for chunks touched by these changes, then relinks places.</summary>
    public void Update(IEnumerable<BlockPos> changed)
    {
        foreach (var position in changed)
        {
            // A block affects standing cells up to two above and one below, and neighbours' narrowness.
            for (var dz = -CoverHeight - 2; dz <= 2; dz++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    for (var dx = -1; dx <= 1; dx++)
                    {
                        _cellCache.Remove(position.Offset(dx, dy, dz).Chunk);
                    }
                }
            }
        }

        Rebuild();
    }

    /// <summary>Forgets every cached chunk and rebuilds, after the world's blocks were replaced.</summary>
    public void Reset()
    {
        _cellCache.Clear();
        Rebuild();
    }

    public void Rebuild()
    {
        var cells = new Dictionary<BlockPos, Cell>();
        foreach (var chunk in _world.Bounds.Chunks())
        {
            foreach (var cell in CellsOf(chunk))
            {
                cells[cell.Pos] = cell;
            }
        }

        Relabel(cells);
        Version++;
    }

    /// <summary>
    /// The cheapest route between two places, as the portals to pass through. Searches coarse first:
    /// between top-level places, then only inside the corridor that search found.
    /// </summary>
    public IReadOnlyList<Portal>? Route(Place from, Place to)
    {
        if (from == to)
        {
            return [];
        }

        HashSet<Place>? corridor = null;
        if (from.Root != to.Root)
        {
            var coarse = Search(from.Root, to.Root, p => CoarseEdges(p), _ => true);
            if (coarse is null)
            {
                return null;
            }

            corridor = [from.Root, .. coarse.Select(e => e.To)];
        }

        // The corridor is a shortcut, not a rule: if it misses a way round, search everywhere.
        return Search(from, to, p => p.Portals, p => corridor is null || corridor.Contains(p.Root))
            ?? (corridor is null ? null : Search(from, to, p => p.Portals, _ => true));
    }

    private IEnumerable<Portal> CoarseEdges(Place root) =>
        _places.Values
            .Where(p => p.Root == root)
            .SelectMany(p => p.Portals)
            .Where(p => p.To.Root != root)
            .GroupBy(p => p.To.Root)
            .Select(g => g.MinBy(p => p.Time)! with { From = root, To = g.Key });

    private static List<Portal>? Search(Place from, Place to, Func<Place, IEnumerable<Portal>> edges, Func<Place, bool> allowed)
    {
        var open = new PriorityQueue<Place, double>();
        var cost = new Dictionary<Place, double> { [from] = 0 };
        var came = new Dictionary<Place, Portal>();
        open.Enqueue(from, 0);
        while (open.TryDequeue(out var current, out _))
        {
            if (current == to)
            {
                var path = new List<Portal>();
                for (var p = to; came.TryGetValue(p, out var via); p = via.From)
                {
                    path.Add(via);
                }

                path.Reverse();
                return path;
            }

            foreach (var portal in edges(current))
            {
                if (!allowed(portal.To))
                {
                    continue;
                }

                var next = cost[current] + portal.Time.TotalMinutes;
                if (next < cost.GetValueOrDefault(portal.To, double.PositiveInfinity))
                {
                    cost[portal.To] = next;
                    came[portal.To] = portal;

                    // Heuristic: straight-line distance at a brisk 100 m a minute, which never overestimates.
                    open.Enqueue(portal.To, next + (portal.To.Anchor.DistanceTo(to.Anchor) / 100.0));
                }
            }
        }

        return null;
    }

    private List<Cell> CellsOf(ChunkPos chunk)
    {
        var data = _world.ChunkAt(chunk);
        if (_cellCache.TryGetValue(chunk, out var cached) && cached.Version == data.Version)
        {
            return cached.Cells;
        }

        var cells = new List<Cell>();
        var origin = chunk.Origin;
        for (var z = 0; z < ChunkPos.Size; z++)
        {
            for (var y = 0; y < ChunkPos.Size; y++)
            {
                for (var x = 0; x < ChunkPos.Size; x++)
                {
                    var p = origin.Offset(x, y, z);
                    if (_world.Bounds.Contains(p) && IsStanding(p))
                    {
                        cells.Add(Classify(p));
                    }
                }
            }
        }

        _cellCache[chunk] = (data.Version, cells);
        return cells;
    }

    /// <summary>
    /// Room for a body, on a floor that bears weight. Leafy canopies (solid, see-through and natural)
    /// don't; glass someone laid does.
    /// </summary>
    private bool IsStanding(BlockPos p) =>
        _world.IsOpen(p) && _world.IsOpen(p.Above) && _world.IsSolid(p.Below)
        && _world.MaterialAt(p.Below) is not { Transparent: true, Natural: true };

    private Cell Classify(BlockPos p)
    {
        var covered = false;
        for (var dz = 2; dz <= CoverHeight && !covered; dz++)
        {
            // Leaves overhead are shade, not a roof: only opaque blocks cover a place.
            covered = _world.IsOpaque(p.Offset(0, 0, dz));
        }

        bool Wall(int dx, int dy) => _world.IsSolid(p.Offset(dx, dy, 0)) && _world.IsSolid(p.Offset(dx, dy, 1));
        return new Cell(p, covered, NarrowX: Wall(1, 0) && Wall(-1, 0), NarrowY: Wall(0, 1) && Wall(0, -1));
    }

    private static IEnumerable<BlockPos> Neighbours(BlockPos p, IReadOnlyDictionary<BlockPos, Cell> cells)
    {
        foreach (var (dx, dy) in Steps)
        {
            foreach (var dz in LevelSteps)
            {
                var n = p.Offset(dx, dy, dz);
                if (cells.ContainsKey(n))
                {
                    yield return n;
                    break;
                }
            }
        }
    }

    private static readonly (int Dx, int Dy)[] Steps = [(0, 1), (1, 0), (0, -1), (-1, 0)];

    private static readonly int[] LevelSteps = [0, -1, 1];

    private void Relabel(Dictionary<BlockPos, Cell> cells)
    {
        // 1. Doors: short runs of narrow, covered cells.
        var narrow = cells.Values.Where(c => c.Covered && (c.NarrowX || c.NarrowY)).Select(c => c.Pos).ToHashSet();
        var doors = new HashSet<BlockPos>();
        var tunnelCells = new HashSet<BlockPos>();
        foreach (var run in Components(narrow, p => Neighbours(p, cells).Where(narrow.Contains)))
        {
            (run.Count <= 2 ? doors : tunnelCells).UnionWith(run);
        }

        // 2. Covered places, and outdoor places split by authored area.
        var oldPlaces = _places.Values.ToList();
        var groups = new List<(HashSet<BlockPos> Cells, PlaceKind Kind, AreaDefinition? Area)>();
        var covered = cells.Values.Where(c => c.Covered && !doors.Contains(c.Pos)).Select(c => c.Pos).ToHashSet();
        // An authored covered area (a cave chamber) is its own place even where nothing narrows at
        // its edge, so cells are grouped by the area whose bounds hold them before joining up.
        foreach (var byArea in covered.GroupBy(AuthoredCoveredArea))
        {
            var set = byArea.ToHashSet();
            foreach (var component in Components(set, p => Neighbours(p, cells).Where(set.Contains)))
            {
                var kind = component.Count(tunnelCells.Contains) * 10 >= component.Count * 6 && component.Count >= 3
                    ? PlaceKind.Tunnel
                    : RoofIsBuilt(component) ? PlaceKind.Room : PlaceKind.Cave;
                groups.Add((component, kind, byArea.Key ?? CoveredArea(component)));
            }
        }

        var outdoor = cells.Values.Where(c => !c.Covered).Select(c => c.Pos).ToHashSet();
        foreach (var byArea in outdoor.GroupBy(OutdoorKey))
        {
            var area = byArea.Key.Area;
            var set = byArea.ToHashSet();
            var parts = Components(set, p => Neighbours(p, cells).Where(set.Contains)).OrderByDescending(c => c.Count).ToList();
            foreach (var part in parts)
            {
                // Tiny fragments (a gap behind a barrel) are not worth naming: fold them in later as unplaced.
                if (part.Count >= 2 || parts.Count == 1)
                {
                    groups.Add((part, PlaceKind.Outdoor, area));
                }
            }
        }

        // 3. Make places, keeping identities stable across rebuilds.
        _places.Clear();
        _placeByCell.Clear();
        var claimedAreas = new HashSet<string>(StringComparer.Ordinal);
        var pieces = new Dictionary<Place, AreaDefinition>();
        foreach (var (groupCells, kind, area) in groups.OrderByDescending(g => g.Cells.Count))
        {
            var key = area is not null && claimedAreas.Add(area.Id.ToString())
                ? area.Id.ToString()
                : StableKey(groupCells, oldPlaces);
            var place = new Place(key, area?.Name ?? DefaultName(kind, groupCells), kind, groupCells)
            {
                Area = key == area?.Id.ToString() ? area : null,
            };
            if (place.Area is null && area is not null)
            {
                place.Name = kind == PlaceKind.Outdoor ? area.Name : DefaultName(kind, groupCells);
                pieces[place] = area;
            }

            _places[key] = place;
            foreach (var c in groupCells)
            {
                _placeByCell[c] = place;
            }
        }

        AssignParents();

        // A piece of an area cut off from the rest (the far bank of a river) belongs to the same area.
        foreach (var (piece, area) in pieces)
        {
            if (piece.Parent is null && _places.GetValueOrDefault(area.Id.ToString()) is { } whole && whole != piece)
            {
                piece.Parent = whole.Parent ?? whole;
            }
        }

        Doors = doors;
        LinkPortals(cells, doors);
    }

    private (AreaDefinition? Area, int TileX, int TileY) OutdoorKey(BlockPos p)
    {
        var area = _areas.FirstOrDefault(a => a.Kind is PlaceKind.Outdoor && a.Bounds.ContainsColumn(p.X, p.Y));
        return area is not null
            ? (area, 0, 0)
            : (null, (int)Math.Floor(p.X / (double)CountryTile), (int)Math.Floor(p.Y / (double)CountryTile));
    }

    private AreaDefinition? AuthoredCoveredArea(BlockPos p) =>
        _areas.FirstOrDefault(a => a.Kind is PlaceKind.Room or PlaceKind.Cave or PlaceKind.Tunnel && a.Bounds.Contains(p));

    private AreaDefinition? CoveredArea(HashSet<BlockPos> component)
    {
        var anchor = Place.NearestTo(component, BlockBounds.Of(component).Centre);
        return _areas.FirstOrDefault(a => a.Kind is PlaceKind.Room or PlaceKind.Cave or PlaceKind.Tunnel && a.Bounds.Contains(anchor))
            ?? _areas.FirstOrDefault(a => a.Kind is PlaceKind.Building && a.Bounds.Contains(anchor));
    }

    private bool RoofIsBuilt(HashSet<BlockPos> component)
    {
        int built = 0, natural = 0;
        foreach (var c in component)
        {
            for (var dz = 2; dz <= CoverHeight; dz++)
            {
                var index = _world[c.Offset(0, 0, dz)];
                if (_world.Palette.IsSolid(index))
                {
                    if (_world.Palette[index].Natural)
                    {
                        natural++;
                    }
                    else
                    {
                        built++;
                    }

                    break;
                }
            }
        }

        return built > natural;
    }

    private string StableKey(HashSet<BlockPos> cells, List<Place> oldPlaces)
    {
        var best = oldPlaces
            .Where(p => p.Area is null && !_places.ContainsKey(p.Key))
            .Select(p => (Place: p, Overlap: p.Cells.Count(cells.Contains)))
            .Where(x => x.Overlap > 0)
            .OrderByDescending(x => x.Overlap)
            .Select(x => x.Place)
            .FirstOrDefault();
        return best?.Key ?? $"recognised-{_nextKey++}";
    }

    private static string DefaultName(PlaceKind kind, HashSet<BlockPos> cells) => kind switch
    {
        PlaceKind.Room => cells.Count <= 9 ? "a small room" : "a room",
        PlaceKind.Tunnel => "a narrow tunnel",
        PlaceKind.Cave => cells.Count <= 6 ? "a hollow" : "a cave",
        _ => "open country",
    };

    private void AssignParents()
    {
        foreach (var area in _areas.Where(a => a.Kind is PlaceKind.Building or PlaceKind.Region))
        {
            var key = area.Id.ToString();
            if (!_places.ContainsKey(key))
            {
                _places[key] = new Place(key, area.Name, area.Kind, []) { Area = area };
            }
        }

        foreach (var place in _places.Values)
        {
            var area = place.Area;
            if (area is not null && !area.Parent.IsEmpty)
            {
                place.Parent = _places.GetValueOrDefault(area.Parent.ToString());
            }
            else if (place.Cells.Count > 0 && place.IsCovered)
            {
                // A room inside a building's bounds belongs to that building.
                place.Parent = _areas
                    .Where(a => a.Kind == PlaceKind.Building && a.Bounds.Contains(place.Anchor) && a.Id.ToString() != place.Key)
                    .Select(a => _places[a.Id.ToString()])
                    .FirstOrDefault();
            }
        }
    }

    private void LinkPortals(Dictionary<BlockPos, Cell> cells, HashSet<BlockPos> doors)
    {
        foreach (var place in _places.Values)
        {
            place.ClearPortals();
        }

        var candidates = new Dictionary<Place, List<Portal>>();

        void Add(Portal portal)
        {
            if (!candidates.TryGetValue(portal.From, out var list))
            {
                candidates[portal.From] = list = [];
            }

            if (!list.Any(p => p.To == portal.To && p.Kind == portal.Kind && p.Cell == portal.Cell))
            {
                list.Add(portal);
            }
        }

        // Doors: the places on either side of a short narrow run.
        foreach (var run in Components(doors, p => Neighbours(p, cells).Where(doors.Contains)))
        {
            var sides = run
                .SelectMany(d => Neighbours(d, cells).Where(n => !doors.Contains(n)).Select(n => (Door: d, Side: n)))
                .Where(x => _placeByCell.ContainsKey(x.Side))
                .ToList();
            foreach (var a in sides)
            {
                foreach (var b in sides.Where(b => _placeByCell[b.Side] != _placeByCell[a.Side]))
                {
                    var from = _placeByCell[a.Side];
                    var to = _placeByCell[b.Side];
                    var direction = Directions.FromOffset(b.Side.X - a.Side.X, b.Side.Y - a.Side.Y);
                    Add(new Portal(from, to, PortalKind.Door, direction, a.Door, TravelTime(from, to)) { Arrival = b.Side });
                }
            }
        }

        // Paths and openings: places whose cells touch.
        var boundaries = new Dictionary<(Place From, Place To), List<(BlockPos Cell, BlockPos Across)>>();
        foreach (var (cell, from) in _placeByCell)
        {
            foreach (var n in Neighbours(cell, cells))
            {
                if (_placeByCell.TryGetValue(n, out var to) && to != from)
                {
                    if (!boundaries.TryGetValue((from, to), out var list))
                    {
                        boundaries[(from, to)] = list = [];
                    }

                    list.Add((cell, n));
                }
            }
        }

        foreach (var ((from, to), list) in boundaries)
        {
            var middle = BlockBounds.Of(list.Select(x => x.Cell)).Centre;
            var (cell, across) = list.OrderBy(x => x.Cell.DistanceTo(middle)).ThenBy(x => x.Cell.X).ThenBy(x => x.Cell.Y).First();
            var kind = (from.IsCovered, to.IsCovered) switch
            {
                (false, false) => PortalKind.Path,
                _ when from.Kind == PlaceKind.Tunnel || to.Kind == PlaceKind.Tunnel => PortalKind.TunnelMouth,
                _ => PortalKind.Opening,
            };
            var direction = from.Kind == PlaceKind.Outdoor && to.Kind == PlaceKind.Outdoor
                ? Directions.FromOffset(to.Anchor.X - from.Anchor.X, to.Anchor.Y - from.Anchor.Y)
                : Directions.FromOffset(across.X - cell.X, across.Y - cell.Y);
            Add(new Portal(from, to, kind, direction, cell, TravelTime(from, to)) { Arrival = across });
        }

        foreach (var (place, portals) in candidates)
        {
            foreach (var portal in ResolveDirections(place, portals))
            {
                place.AddPortal(portal);
            }
        }

        foreach (var place in _places.Values.Where(p => p.Kind == PlaceKind.Outdoor && p.Cells.Count > 0))
        {
            LinkEdges(place, cells);
        }
    }

    /// <summary>
    /// Looks at each compass direction an outdoor place has no exit in. Where open ground carries on
    /// into a neighbouring place (the green also lies south of the road), that direction becomes
    /// another way there; otherwise the place records what stops you: walls, water, rock, the edge.
    /// Each stretch of the place's edge counts for the direction it lies in, seen from the anchor,
    /// and only where it faces outwards that way.
    /// </summary>
    private void LinkEdges(Place place, Dictionary<BlockPos, Cell> cells)
    {
        var taken = place.Portals.Select(p => p.Direction).ToHashSet();
        var ways = new Dictionary<Direction, Dictionary<Place, List<(BlockPos Cell, BlockPos Across)>>>();
        var barriers = new Dictionary<Direction, Dictionary<BarrierKind, int>>();
        foreach (var cell in place.Cells)
        {
            foreach (var (dx, dy) in Steps)
            {
                var sector = Directions.FromOffset(cell.X + (dx / 2.0) - place.Anchor.X, cell.Y + (dy / 2.0) - place.Anchor.Y);
                var (sx, sy, _) = sector.Step();
                if (taken.Contains(sector) || (sx * dx) + (sy * dy) <= 0)
                {
                    continue;
                }

                var across = LevelSteps.Select(dz => cell.Offset(dx, dy, dz)).Where(cells.ContainsKey).Cast<BlockPos?>().FirstOrDefault();
                if (across is { } n)
                {
                    // Open ground: a way on if it belongs to another outdoor place, else nothing to say.
                    if (_placeByCell.TryGetValue(n, out var to) && to != place && to.Kind == PlaceKind.Outdoor)
                    {
                        var byPlace = ways.TryGetValue(sector, out var w) ? w : ways[sector] = [];
                        (byPlace.TryGetValue(to, out var list) ? list : byPlace[to] = []).Add((cell, n));
                    }

                    continue;
                }

                if (BarrierAt(cell.Offset(dx, dy, 0)) is { } barrier)
                {
                    var tally = barriers.TryGetValue(sector, out var t) ? t : barriers[sector] = [];
                    tally[barrier] = tally.GetValueOrDefault(barrier) + 1;
                }
            }
        }

        foreach (var (direction, byPlace) in ways.OrderBy(w => w.Key))
        {
            // A touch of a cell or two is a crack, not a way through.
            var (to, list) = byPlace.Where(w => w.Value.Count >= 2).OrderByDescending(w => w.Value.Count).ThenBy(w => w.Key.Key, StringComparer.Ordinal).FirstOrDefault();
            if (to is null)
            {
                continue;
            }

            var middle = BlockBounds.Of(list.Select(x => x.Cell)).Centre;
            var (cell, n) = list.OrderBy(x => x.Cell.DistanceTo(middle)).ThenBy(x => x.Cell.X).ThenBy(x => x.Cell.Y).First();
            place.AddPortal(new Portal(place, to, PortalKind.Path, direction, cell, TravelTime(place, to)) { Arrival = n });
            barriers.Remove(direction);
        }

        place.Barriers = barriers
            .Where(b => !place.Portals.Any(p => p.Direction == b.Key))
            .ToDictionary(b => b.Key, b => b.Value.OrderByDescending(t => t.Value).ThenBy(t => t.Key).First().Key);
    }

    /// <summary>What stops you stepping into a column beside a standing cell, judged at foot level.</summary>
    private BarrierKind? BarrierAt(BlockPos foot)
    {
        if (!_world.Bounds.ContainsColumn(foot.X, foot.Y))
        {
            return BarrierKind.Edge;
        }

        for (var dz = 0; dz <= 2; dz++)
        {
            var p = foot.Offset(0, 0, dz);
            if (_world.IsSolid(p))
            {
                var material = _world.MaterialAt(p);
                return !material.Natural ? BarrierKind.Built
                    : material.Id.Name is "wood" or "leaves" ? BarrierKind.Trees
                    : dz == 0 && !_world.IsSolid(p.Above) && !_world.IsSolid(p.Offset(0, 0, 2)) ? null // a low step under an overhang
                    : BarrierKind.Steep;
            }
        }

        // Nothing in the way at foot or head height, so the ground isn't there to stand on.
        for (var depth = 1; depth <= 4; depth++)
        {
            var p = foot.Offset(0, 0, -depth);
            if (_world.MaterialAt(p).Liquid)
            {
                return BarrierKind.Water;
            }

            if (_world.IsSolid(p))
            {
                return depth == 1 ? null : BarrierKind.Drop;
            }
        }

        return BarrierKind.Drop;
    }

    /// <summary>Gives each exit its own direction: when two want the same, the closer fit keeps it.</summary>
    private static IEnumerable<Portal> ResolveDirections(Place place, List<Portal> portals)
    {
        var taken = new HashSet<Direction>();
        foreach (var portal in portals.OrderBy(p => p.Kind == PortalKind.Door ? 0 : 1).ThenBy(p => AngleError(place, p)).ThenBy(p => p.To.Key, StringComparer.Ordinal))
        {
            var direction = portal.Direction;
            if (!taken.Add(direction))
            {
                var preferred = Angle(place, portal);
                direction = Enumerable.Range(0, 8).Select(i => (Direction)i)
                    .Where(d => !taken.Contains(d))
                    .OrderBy(d => Math.Abs(DeltaAngle(preferred, (int)d * 45)))
                    .FirstOrDefault(direction);
                taken.Add(direction);
            }

            yield return portal with { Direction = direction };
        }
    }

    private static double Angle(Place place, Portal portal)
    {
        var (from, to) = portal.Kind == PortalKind.Path ? (place.Anchor, portal.To.Anchor) : (portal.Cell, portal.Arrival);
        return Math.Atan2(to.X - from.X, to.Y - from.Y) * 180 / Math.PI;
    }

    private static double AngleError(Place place, Portal portal) =>
        Math.Abs(DeltaAngle(Angle(place, portal), (int)portal.Direction * 45));

    private static double DeltaAngle(double a, double b) => ((a - b + 540) % 360) - 180;

    private static TimeSpan TravelTime(Place from, Place to) =>
        TimeSpan.FromSeconds(Math.Max(30, (from.Crossing.TotalSeconds + to.Crossing.TotalSeconds) / 2));

    private static List<HashSet<BlockPos>> Components(HashSet<BlockPos> cells, Func<BlockPos, IEnumerable<BlockPos>> neighbours)
    {
        var seen = new HashSet<BlockPos>();
        var components = new List<HashSet<BlockPos>>();
        foreach (var start in cells.OrderBy(c => c.Z).ThenBy(c => c.Y).ThenBy(c => c.X))
        {
            if (!seen.Add(start))
            {
                continue;
            }

            var component = new HashSet<BlockPos> { start };
            var queue = new Queue<BlockPos>([start]);
            while (queue.TryDequeue(out var p))
            {
                foreach (var n in neighbours(p))
                {
                    if (seen.Add(n))
                    {
                        component.Add(n);
                        queue.Enqueue(n);
                    }
                }
            }

            components.Add(component);
        }

        return components;
    }

    private readonly record struct Cell(BlockPos Pos, bool Covered, bool NarrowX, bool NarrowY);
}
