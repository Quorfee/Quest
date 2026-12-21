using Quest.Engine.Parsing;
using Quest.Engine.Runtime;
using Quest.Engine.World;

namespace Quest.Engine.Mapping;

/// <summary>
/// The map said in words, for screen readers and anyone who'd rather read it: where you are, the
/// ways out, and the places you know with their direction and distance.
/// </summary>
public static class MapText
{
    public static string Describe(GameMap map) =>
        map.Scale == MapScale.Overland && map.Overland is { } overland ? Describe(overland)
        : map.Local is { } local ? Describe(local, map.Overland is not null)
        : "You have no idea where you are.";

    public static string Describe(LocalMap map, bool island = false)
    {
        var here = map.Here;
        var lines = new List<string> { $"You are in {here.Name}." };
        var ways = here.Exits.GroupBy(e => e.To)
            .Select(g => $"{Text.List(g.Select(e => e.Direction.Name()))} to {g.First().ToName}{(g.First().Visited ? string.Empty : " (not yet visited)")}")
            .ToList();
        lines.Add(ways.Count == 0 ? "There's no way out that you know of." : $"Ways out: {string.Join("; ", ways)}.");

        var others = map.Rooms
            .Where(r => r.Visited && !r.Here)
            .OrderBy(r => r.Position.DistanceTo(here.Position))
            .Select(r => $"{r.Name}, {Cartographer.Distance(r.Position.DistanceTo(here.Position))} {Directions.FromOffset(r.Position.X - here.Position.X, r.Position.Y - here.Position.Y).Name()}")
            .ToList();
        if (others.Count > 0)
        {
            lines.Add($"Other places you know nearby: {string.Join("; ", others)}.");
        }

        var unexplored = map.Rooms.Where(r => !r.Visited).Select(r => r.Name).Distinct().ToList();
        if (unexplored.Count > 0)
        {
            lines.Add($"Not yet visited, but you know the way: {Text.List(unexplored)}.");
        }

        if (island)
        {
            lines.Add("(MAP ISLAND shows the whole island.)");
        }

        return string.Join(" ", lines);
    }

    public static string Describe(OverlandMap map)
    {
        var lines = new List<string> { $"A map of {map.Name}." };
        var here = map.SettlementAt(map.PlayerX, map.PlayerY);
        var nearest = map.Settlements.Where(s => s != here).OrderBy(s => Cells(map, s)).FirstOrDefault();
        lines.Add(here is not null
            ? $"You are in {here.Name}, {Text.Article(Kind(here))} {Kind(here)}."
            : nearest is not null
                ? $"You are in open country, {Where(map, nearest)} of {nearest.Name}."
                : "You are in open country.");

        var known = map.Settlements.Where(s => s != here).OrderBy(s => Cells(map, s)).ToList();
        if (known.Count > 0)
        {
            lines.Add("Settlements you know: " + string.Join("; ", known.Select(s =>
                $"{s.Name}, {Text.Article(Kind(s))} {Kind(s)}, {Where(map, s)}{(s.Visited ? string.Empty : " (heard of, not seen)")}")) + ".");
        }

        var percent = (int)Math.Round(map.Explored * 100);
        lines.Add(percent == 0 ? "You have seen hardly any of the island yet." : $"You have explored about {percent}% of the island.");
        return string.Join(" ", lines);
    }

    private static double Cells(OverlandMap map, MapSettlement s) =>
        Math.Sqrt(Math.Pow(s.X - map.PlayerX, 2) + Math.Pow(s.Y - map.PlayerY, 2));

    private static string Where(OverlandMap map, MapSettlement s) =>
        $"{Cartographer.Distance(Cells(map, s) * map.CellSize)} {Directions.FromOffset(s.X - map.PlayerX, s.Y - map.PlayerY).Name()}";

    private static string Kind(MapSettlement s) => s.Kind.ToString().ToLowerInvariant();
}
