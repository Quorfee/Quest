using System.Globalization;
using System.Text;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Parsing;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.World;

namespace Quest.Engine.Mapping;

/// <summary>
/// Keeps track of what the player has seen and draws it up as a <see cref="GameMap"/>. Places
/// count once visited; on an island, the plan cells around everywhere the player has stood or
/// travelled through count as explored, and the rest stays blank.
/// </summary>
public sealed class Cartographer(GameSession game)
{
    /// <summary>Explored plan cells, as ranges of cell indices in base 36: "a-f,1k,2b-2d".</summary>
    public static readonly Id ExploredProperty = Id.Of("base", "explored");

    /// <summary>How far around the player, in plan cells, counts as seen from where they stand.</summary>
    public const int SightCells = 3;

    /// <summary>How far, in steps from the player's place, the local map reaches.</summary>
    public const int Reach = 8;

    /// <summary>The most boxes the local map draws.</summary>
    public const int MaxRooms = 40;

    private HashSet<int>? _explored;
    private string? _exploredFrom;

    /// <summary>The map as it stands, at the scale asked for (local if there is no island).</summary>
    public GameMap Build(MapScale scale = MapScale.Local)
    {
        var overland = Overland();
        return new GameMap
        {
            Local = Local(),
            Overland = overland,
            Scale = scale == MapScale.Overland && overland is not null ? MapScale.Overland : MapScale.Local,
        };
    }

    // ---- The local schematic ----------------------------------------------------------------------

    /// <summary>The player's place and the places around it they know, laid out on a grid.</summary>
    public LocalMap? Local()
    {
        if (game.CurrentPlace is not { } here)
        {
            return null;
        }

        var visited = VisitedKeys();
        var slots = new Dictionary<Place, (int X, int Y)> { [here] = (0, 0) };
        var taken = new Dictionary<(int, int), Place> { [(0, 0)] = here };
        var order = new List<Place> { here };

        // Places the player has been to first, out from here, so they get the slots next to each
        // other; then the unexplored places their ways lead to, where there's room.
        var depth = new Dictionary<Place, int> { [here] = 0 };
        var queue = new Queue<Place>([here]);
        while (queue.Count > 0)
        {
            var place = queue.Dequeue();
            foreach (var portal in place.Portals.Where(p => visited.Contains(p.To.Key) && !slots.ContainsKey(p.To)))
            {
                if (depth[place] < Reach && Put(portal, place) is not null)
                {
                    depth[portal.To] = depth[place] + 1;
                    queue.Enqueue(portal.To);
                }
            }
        }

        foreach (var place in order.ToList())
        {
            foreach (var portal in place.Portals.Where(p => !slots.ContainsKey(p.To)))
            {
                Put(portal, place);
            }
        }

        (int X, int Y)? Put(Portal portal, Place from)
        {
            if (slots.Count >= MaxRooms || Compass(portal, from, portal.To) is not { } direction ||
                Slot(taken, slots[from].X, slots[from].Y, direction, visited.Contains(portal.To.Key) ? 3 : 1) is not { } slot)
            {
                return null;
            }

            slots[portal.To] = slot;
            taken[slot] = portal.To;
            order.Add(portal.To);
            return slot;
        }

        var links = new List<MapLink>();
        var linked = new HashSet<(string, string)>();
        foreach (var place in order.Where(p => p == here || visited.Contains(p.Key)))
        {
            var (x, y) = slots[place];
            foreach (var portal in place.Portals)
            {
                if (slots.TryGetValue(portal.To, out var target) && Compass(portal, place, portal.To) is { } direction &&
                    target.X - x == direction.Step().X && target.Y - y == direction.Step().Y &&
                    linked.Add((place.Key, portal.To.Key)) && linked.Add((portal.To.Key, place.Key)))
                {
                    links.Add(new MapLink(place.Key, portal.To.Key, direction, portal.Kind));
                }
            }
        }

        var rooms = new List<MapRoom>();
        foreach (var place in order)
        {
            var (x, y) = slots[place];
            var known = visited.Contains(place.Key) || place == here;
            var drawn = links.Where(l => l.From == place.Key).Select(l => l.Direction)
                .Concat(links.Where(l => l.To == place.Key).Select(l => l.Direction.Opposite()))
                .ToHashSet();
            var exits = known
                ? place.Portals
                    .Select(p => (p, Direction: p.Direction is Direction.Up or Direction.Down ? p.Direction : Compass(p, place, p.To)))
                    .Where(e => e.Direction is not null)
                    .Select(e => new MapExit(e.Direction!.Value, e.p.To.Key, e.p.To.Name, drawn.Contains(e.Direction.Value) && Directions.IsCompass(e.Direction.Value)) { Visited = visited.Contains(e.p.To.Key) })
                    .DistinctBy(e => e.Direction)
                    .OrderBy(e => e.Direction)
                    .ToList()
                : [];
            rooms.Add(new MapRoom(place.Key, place.Name, place.Kind, x, y, place.Anchor)
            {
                Visited = known,
                Here = place == here,
                Exits = exits,
            });
        }

        return new LocalMap([.. rooms.OrderBy(r => -r.Y).ThenBy(r => r.X)], links);
    }

    /// <summary>The compass direction of a way, or for "in" and "out" the way it really lies.</summary>
    private static Direction? Compass(Portal portal, Place from, Place to)
    {
        if (Directions.IsCompass(portal.Direction))
        {
            return portal.Direction;
        }

        if (portal.Direction is Direction.Up or Direction.Down)
        {
            return null;
        }

        var dx = to.Anchor.X - from.Anchor.X;
        var dy = to.Anchor.Y - from.Anchor.Y;
        return dx == 0 && dy == 0 ? null : Directions.FromOffset(dx, dy);
    }

    /// <summary>The first free slot in a direction from (x, y): next door, else up to <paramref name="reach"/> steps further.</summary>
    private static (int X, int Y)? Slot(Dictionary<(int, int), Place> taken, int x, int y, Direction direction, int reach)
    {
        var (dx, dy, _) = direction.Step();
        for (var n = 1; n <= reach; n++)
        {
            var slot = (x + (dx * n), y + (dy * n));
            if (!taken.ContainsKey(slot))
            {
                return slot;
            }
        }

        return null;
    }

    private HashSet<string> VisitedKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entity in game.World.Entities)
        {
            if (entity.Kind == EntityKind.Place && entity.Property(Props.PlaceKey) is { } key &&
                game.World.HasFact(new FactKey(GameSession.VisitedFact, game.Player.Id, entity.Id)))
            {
                keys.Add(key);
            }
        }

        return keys;
    }

    // ---- The island -------------------------------------------------------------------------------

    /// <summary>The island as far as the player has explored it, or null if the story has no island.</summary>
    public OverlandMap? Overland()
    {
        if (game.Overland.Island is not { } island || game.Player.Position is not { } at)
        {
            return null;
        }

        var plan = island.Plan;
        var explored = Explored();
        var roads = plan.Roads.SelectMany(r => r.Cells).ToHashSet();
        var crossings = plan.Crossings.ToDictionary(c => c.Cell, c => c.Kind);
        var cells = new MapTerrain[plan.Size * plan.Size];
        int land = 0, seen = 0;
        foreach (var c in plan.Cells())
        {
            var index = (c.Y * plan.Size) + c.X;
            if (plan.IsLand(c))
            {
                land++;
                seen += explored.Contains(index) ? 1 : 0;
            }

            if (!explored.Contains(index))
            {
                continue;
            }

            cells[index] = crossings.TryGetValue(c, out var crossing) ? crossing switch
            {
                CrossingKind.Bridge => MapTerrain.Bridge,
                CrossingKind.Ford => MapTerrain.Ford,
                _ => MapTerrain.Ferry,
            }
            : roads.Contains(c) ? MapTerrain.Road
            : plan.IsRiver(c) ? MapTerrain.River
            : plan.BiomeAt(c) switch
            {
                Biome.Ocean => MapTerrain.Sea,
                Biome.Lake => MapTerrain.Lake,
                Biome.Coast => MapTerrain.Coast,
                Biome.Grassland => MapTerrain.Grass,
                Biome.Forest => MapTerrain.Forest,
                Biome.Heath => MapTerrain.Heath,
                Biome.Moor => MapTerrain.Moor,
                Biome.Marsh => MapTerrain.Marsh,
                Biome.Hills => MapTerrain.Hills,
                _ => MapTerrain.Mountains,
            };
        }

        var known = game.Overland.Known(game.Player).Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        var settlements = plan.Settlements
            .Where(s => known.Contains(s.Name) || explored.Contains((s.Cell.Y * plan.Size) + s.Cell.X))
            .Select(s => new MapSettlement(s.Name, s.Kind, s.Cell.X, s.Cell.Y) { Visited = explored.Contains((s.Cell.Y * plan.Size) + s.Cell.X) })
            .OrderBy(s => s.Name, StringComparer.Ordinal)
            .ToList();
        var player = island.CellAt(at.X, at.Y);
        return new OverlandMap(plan.Definition.Name, plan.Size, cells, settlements, player.X, player.Y)
        {
            CellSize = island.CellSize,
            Explored = land == 0 ? 0 : (double)seen / land,
        };
    }

    /// <summary>Marks the plan cells around a block position as explored, as on standing there.</summary>
    public void Explore(BlockPos at, int radius, Cause cause)
    {
        if (game.Overland.Island is not { } island)
        {
            return;
        }

        var centre = island.CellAt(at.X, at.Y);
        Explore(Around(island.Plan, centre, radius), cause);
    }

    /// <summary>Marks the cells along a journey, and those either side, as explored.</summary>
    public void Explore(IEnumerable<PlanCell> route, Cause cause)
    {
        if (game.Overland.Island is not { } island)
        {
            return;
        }

        var plan = island.Plan;
        var explored = Explored();
        var before = explored.Count;
        foreach (var c in route)
        {
            if (plan.Inside(c))
            {
                explored.Add((c.Y * plan.Size) + c.X);
            }
        }

        if (explored.Count != before)
        {
            var encoded = Encode(explored);
            _exploredFrom = encoded;
            game.Ledger.SetProperty(game.Player.Id, ExploredProperty, encoded, cause);
        }
    }

    /// <summary>The cells within a radius of a cell, round rather than square.</summary>
    public static IEnumerable<PlanCell> Around(IslandPlan plan, PlanCell centre, int radius)
    {
        for (var dy = -radius; dy <= radius; dy++)
        {
            for (var dx = -radius; dx <= radius; dx++)
            {
                if ((dx * dx) + (dy * dy) <= (radius * radius) + radius && plan.Inside(centre.Offset(dx, dy)))
                {
                    yield return centre.Offset(dx, dy);
                }
            }
        }
    }

    /// <summary>Explored cell indices, read from the player (cached until it changes, as on undo).</summary>
    private HashSet<int> Explored()
    {
        var stored = game.Player.Property(ExploredProperty) ?? string.Empty;
        if (_explored is null || !string.Equals(stored, _exploredFrom, StringComparison.Ordinal))
        {
            _explored = Decode(stored);
            _exploredFrom = stored;
        }

        return _explored;
    }

    internal static string Encode(IEnumerable<int> cells)
    {
        var text = new StringBuilder();
        var sorted = cells.Order().ToList();
        for (var i = 0; i < sorted.Count;)
        {
            var start = sorted[i];
            var end = start;
            while (i + 1 < sorted.Count && sorted[i + 1] == end + 1)
            {
                end = sorted[++i];
            }

            i++;
            text.Append(text.Length > 0 ? "," : string.Empty).Append(Base36(start));
            if (end != start)
            {
                text.Append('-').Append(Base36(end));
            }
        }

        return text.ToString();
    }

    internal static HashSet<int> Decode(string text)
    {
        var cells = new HashSet<int>();
        foreach (var part in text.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var dash = part.IndexOf('-', StringComparison.Ordinal);
            var start = FromBase36(dash < 0 ? part : part[..dash]);
            var end = dash < 0 ? start : FromBase36(part[(dash + 1)..]);
            for (var c = start; c <= end; c++)
            {
                cells.Add(c);
            }
        }

        return cells;
    }

    private const string Digits = "0123456789abcdefghijklmnopqrstuvwxyz";

    private static string Base36(int n)
    {
        if (n == 0)
        {
            return "0";
        }

        var text = new StringBuilder();
        for (; n > 0; n /= 36)
        {
            text.Insert(0, Digits[n % 36]);
        }

        return text.ToString();
    }

    private static int FromBase36(string text)
    {
        var n = 0;
        foreach (var ch in text)
        {
            n = (n * 36) + Digits.IndexOf(char.ToLowerInvariant(ch), StringComparison.Ordinal);
        }

        return n;
    }

    /// <summary>Distance in metres, said the old way: "about 40 yards", "about 3 miles".</summary>
    public static string Distance(double metres)
    {
        var yards = metres * 1.0936;
        if (yards < 15)
        {
            return "a few yards";
        }

        if (yards < 1500)
        {
            var rounded = yards < 100 ? Math.Round(yards / 5) * 5 : Math.Round(yards / 50) * 50;
            return $"about {rounded.ToString(CultureInfo.InvariantCulture)} yards";
        }

        var miles = metres / 1609.34;
        return miles < 1.25 ? "about a mile" : $"about {Math.Round(miles).ToString(CultureInfo.InvariantCulture)} miles";
    }
}
