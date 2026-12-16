using Quest.Engine.Content;
using Quest.Engine.Core;

namespace Quest.Engine.World;

/// <summary>A cluster of blocks recognised as something with a name: a wall, a roof, a tree, a river.</summary>
public sealed record Feature(Id Kind, string Name, BlockBounds Bounds)
{
    public IReadOnlyList<string> Nouns { get; init; } = [];

    public IReadOnlyList<string> Adjectives { get; init; } = [];

    public Id Material { get; init; }

    /// <summary>How many (trees in a wood, blocks in a wall).</summary>
    public int Count { get; init; } = 1;

    /// <summary>Visible from far away.</summary>
    public bool Landmark { get; init; }

    /// <summary>Stable across rebuilds unless the feature itself changes much, for spotting changes.</summary>
    public string Key => $"{Kind}/{Material}/{Bounds.Centre.X / 4},{Bounds.Centre.Y / 4}";

    public override string ToString() => Name;
}

/// <summary>The starter catalogue of things the recogniser knows.</summary>
public static class FeatureKinds
{
    public static readonly Id Walls = Id.Of("base", "walls");
    public static readonly Id Roof = Id.Of("base", "roof");
    public static readonly Id Floor = Id.Of("base", "floor");
    public static readonly Id Wall = Id.Of("base", "wall");
    public static readonly Id Tree = Id.Of("base", "tree");
    public static readonly Id Wood = Id.Of("base", "wood");
    public static readonly Id River = Id.Of("base", "river");
    public static readonly Id Pond = Id.Of("base", "pond");
    public static readonly Id Bridge = Id.Of("base", "bridge");
    public static readonly Id Hill = Id.Of("base", "hill");
    public static readonly Id Structure = Id.Of("base", "structure");
    public static readonly Id Rubble = Id.Of("base", "rubble");
}

/// <summary>
/// Turns block clusters into named features. The catalogue is small on purpose (walls, roof, floor,
/// free-standing walls, trees and woods, rivers and ponds, bridges, hills), and anything built that
/// doesn't fit is described plainly by its material rather than guessed at.
/// </summary>
public sealed class FeatureRecogniser(VoxelWorld world)
{
    private const int Margin = 4;

    public IReadOnlyList<Feature> Recognise(Place place)
    {
        if (place.Cells.Count == 0)
        {
            return [];
        }

        return place.IsCovered ? Enclosure(place) : Outdoors(place);
    }

    private List<Feature> Enclosure(Place place)
    {
        var walls = new Dictionary<ushort, int>();
        var roofs = new Dictionary<ushort, int>();
        var floors = new Dictionary<ushort, int>();
        foreach (var cell in place.Cells)
        {
            Count(floors, world[cell.Below]);
            foreach (var (dx, dy) in Sides)
            {
                var side = world[cell.Offset(dx, dy, 0)];
                if (world.Palette.IsSolid(side))
                {
                    Count(walls, side);
                }
            }

            for (var dz = 2; dz <= 8; dz++)
            {
                var above = world[cell.Offset(0, 0, dz)];
                if (world.Palette.IsSolid(above))
                {
                    Count(roofs, above);
                    break;
                }
            }
        }

        var features = new List<Feature>();
        var bounds = place.Bounds;
        if (Dominant(walls) is { } wall)
        {
            var m = world.Palette[wall];
            features.Add(new Feature(FeatureKinds.Walls, place.Kind == PlaceKind.Room ? $"walls of {m.Name}" : $"{Adjective(m)} {m.Name} walls".Trim(), bounds)
            {
                Nouns = ["wall", "walls"],
                Adjectives = [.. m.Adjectives, .. m.Name.Split(' ')],
                Material = m.Id,
            });
        }

        if (Dominant(roofs) is { } roof)
        {
            var m = world.Palette[roof];
            var name = m.Id.Name switch
            {
                "thatch" => "a thatched roof",
                "planks" => "a boarded ceiling",
                _ when m.Natural => $"a low ceiling of {m.Name}",
                _ => $"a roof of {m.Name}",
            };
            features.Add(new Feature(FeatureKinds.Roof, name, bounds)
            {
                Nouns = place.Kind == PlaceKind.Room ? ["roof", "ceiling"] : ["ceiling", "roof"],
                Adjectives = [.. m.Adjectives],
                Material = m.Id,
            });
        }

        if (Dominant(floors) is { } floor)
        {
            var m = world.Palette[floor];
            features.Add(new Feature(FeatureKinds.Floor, m.Id.Name == "grass" ? "a floor of trodden turf" : $"a floor of {m.Name}", bounds)
            {
                Nouns = ["floor", "ground"],
                Adjectives = [.. m.Adjectives],
                Material = m.Id,
            });
        }

        return features;
    }

    private List<Feature> Outdoors(Place place)
    {
        var features = new List<Feature>();
        var b = place.Bounds;
        var scan = new BlockBounds(b.Min.Offset(-Margin, -Margin, -3), b.Max.Offset(Margin, Margin, 10));
        var wood = new HashSet<BlockPos>();
        var water = new HashSet<BlockPos>();
        var builtFree = new HashSet<BlockPos>();
        var palette = world.Palette;

        for (var x = scan.Min.X; x <= scan.Max.X; x++)
        {
            for (var y = scan.Min.Y; y <= scan.Max.Y; y++)
            {
                for (var z = scan.Min.Z; z <= scan.Max.Z; z++)
                {
                    var p = new BlockPos(x, y, z);
                    if (!world.Bounds.Contains(p))
                    {
                        continue;
                    }

                    var index = world[p];
                    var material = palette[index];
                    if (material.Id.Name == "wood")
                    {
                        wood.Add(p);
                    }
                    else if (material.Liquid)
                    {
                        water.Add(p);
                    }
                }
            }
        }

        // Trees: wooden trunks, two or more blocks tall.
        var trunks = Components(wood, Vertical).Where(t => t.Count >= 2).ToList();
        if (trunks.Count >= 6)
        {
            features.Add(new Feature(FeatureKinds.Wood, trunks.Count >= 15 ? "a dense wood" : "a stand of trees", BlockBounds.Of(trunks.SelectMany(t => t)))
            {
                Nouns = ["trees", "tree", "wood", "woods"],
                Count = trunks.Count,
                Material = Id.Of("base", "wood"),
            });
        }
        else
        {
            foreach (var trunk in trunks)
            {
                var tall = trunk.Count >= 6;
                features.Add(new Feature(FeatureKinds.Tree, tall ? "a tall tree" : "a tree", BlockBounds.Of(trunk))
                {
                    Nouns = ["tree", "trunk"],
                    Adjectives = tall ? ["tall"] : [],
                    Material = Id.Of("base", "wood"),
                    Landmark = trunk.Count >= 10,
                });
            }
        }

        // Water: long thin bodies are rivers, the rest ponds.
        foreach (var body in Components(water, Horizontal).Where(w => w.Count >= 3))
        {
            var bounds = BlockBounds.Of(body);
            var longSide = Math.Max(bounds.Width, bounds.Depth);
            var shortSide = Math.Min(bounds.Width, bounds.Depth);
            var river = longSide >= 3 * shortSide && longSide >= 8;
            features.Add(new Feature(river ? FeatureKinds.River : FeatureKinds.Pond, river ? "a river" : "a pond", bounds)
            {
                Nouns = river ? ["river", "water", "stream"] : ["pond", "water", "pool"],
                Material = Id.Of("base", "water"),
                Count = body.Count,
            });
        }

        // Bridges: standing on built material with water just below or beside.
        var bridgeCells = place.Cells
            .Where(c => !palette[world[c.Below]].Natural && Enumerable.Range(2, 3).Any(d => palette.IsLiquid(world[c.Offset(0, 0, -d)])
                || Sides.Any(s => palette.IsLiquid(world[c.Offset(s.Dx, s.Dy, -1)]))))
            .ToHashSet();
        foreach (var span in Components(bridgeCells, Horizontal).Where(s => s.Count >= 2))
        {
            var m = palette[world[span.First().Below]];
            features.Add(new Feature(FeatureKinds.Bridge, $"a {(m.Id.Name == "planks" ? "wooden" : m.Name)} bridge", BlockBounds.Of(span))
            {
                Nouns = ["bridge"],
                Adjectives = [.. m.Adjectives, "wooden"],
                Material = m.Id,
            });
        }

        // Free-standing walls and other built things next to the place.
        foreach (var cell in place.Cells)
        {
            foreach (var (dx, dy) in Sides)
            {
                var foot = cell.Offset(dx, dy, 0);
                if (!world.IsSolid(foot) || !world.IsSolid(foot.Above) || Roofed(foot))
                {
                    continue;
                }

                var material = palette[world[foot]];
                if (!material.Natural || material.Id.Name == "stone")
                {
                    for (var z = foot.Z; world.IsSolid(foot with { Z = z }) && z < foot.Z + 4; z++)
                    {
                        builtFree.Add(foot with { Z = z });
                    }
                }
            }
        }

        foreach (var cluster in Components(builtFree, Horizontal).Where(c => c.Count >= 2))
        {
            var material = Dominant(cluster.GroupBy(p => world[p]).ToDictionary(g => g.Key, g => g.Count()))!.Value;
            var m = palette[material];
            var bounds = BlockBounds.Of(cluster);
            var line = Math.Min(bounds.Width, bounds.Depth) == 1 && Math.Max(bounds.Width, bounds.Depth) >= 2;
            features.Add(line
                ? new Feature(FeatureKinds.Wall, $"a {Adjective(m)} {m.Name} wall".Replace("  ", " ", StringComparison.Ordinal), bounds)
                {
                    Nouns = ["wall"],
                    Adjectives = [.. m.Adjectives, .. m.Name.Split(' ')],
                    Material = m.Id,
                    Count = cluster.Count,
                }
                : new Feature(FeatureKinds.Structure, $"a {Adjective(m)} structure of {m.Name}".Replace("  ", " ", StringComparison.Ordinal), bounds)
                {
                    Nouns = ["structure", "heap", m.Name],
                    Adjectives = [.. m.Adjectives],
                    Material = m.Id,
                    Count = cluster.Count,
                });
        }

        // Rising ground: natural solid columns well above the place's floor.
        var floor = place.Cells.Min(c => c.Z);
        var high = new HashSet<BlockPos>();
        for (var x = scan.Min.X; x <= scan.Max.X; x++)
        {
            for (var y = scan.Min.Y; y <= scan.Max.Y; y++)
            {
                var top = world.GroundLevel(x, y, scan.Max.Z);
                if (top is { } t && t >= floor + 3 && palette[world[new BlockPos(x, y, t)]] is { Natural: true } m && m.Id.Name is not ("wood" or "leaves"))
                {
                    high.Add(new BlockPos(x, y, t));
                }
            }
        }

        foreach (var hill in Components(high, Horizontal).Where(h => h.Count >= 9))
        {
            var bounds = BlockBounds.Of(hill);
            var height = bounds.Max.Z - floor;
            var m = palette[world[Place.NearestTo(hill, bounds.Centre)]];
            features.Add(new Feature(FeatureKinds.Hill, height >= 6 ? $"a {(m.Id.Name == "stone" ? "rocky" : "grassy")} hill" : $"a {(m.Id.Name == "stone" ? "rocky" : "grassy")} rise", bounds)
            {
                Nouns = ["hill", "rise", "slope", "outcrop"],
                Adjectives = m.Id.Name == "stone" ? ["rocky", "stone"] : ["grassy", "green"],
                Material = m.Id,
                Landmark = height >= 6,
            });
        }

        return features;
    }

    private bool Roofed(BlockPos wallFoot)
    {
        for (var dz = 2; dz <= 4; dz++)
        {
            var above = wallFoot.Offset(0, 0, dz);
            if (world.IsSolid(above) && !world.Palette[world[above]].Natural && world.Palette[world[above]].Id.Name is "thatch" or "planks")
            {
                return true;
            }
        }

        // A wall that carries a roof beside it is part of a building.
        return Sides.Any(s => world.IsSolid(wallFoot.Offset(s.Dx, s.Dy, 3)) && !world.Palette[world[wallFoot.Offset(s.Dx, s.Dy, 3)]].Natural);
    }

    private static string Adjective(MaterialDefinition material) => material.Adjectives.Count > 0 ? material.Adjectives[0] : string.Empty;

    private static void Count(Dictionary<ushort, int> counts, ushort material) =>
        counts[material] = counts.GetValueOrDefault(material) + 1;

    private ushort? Dominant(Dictionary<ushort, int> counts) =>
        counts.Count == 0 ? null : counts.Where(kv => world.Palette.IsSolid(kv.Key) || counts.Count == 1).OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).Select(kv => (ushort?)kv.Key).FirstOrDefault();

    private static readonly (int Dx, int Dy)[] Sides = [(0, 1), (1, 0), (0, -1), (-1, 0)];

    private static IEnumerable<BlockPos> Vertical(BlockPos p) => [p.Above, p.Below];

    private static IEnumerable<BlockPos> Horizontal(BlockPos p) =>
        [p.Offset(1, 0, 0), p.Offset(-1, 0, 0), p.Offset(0, 1, 0), p.Offset(0, -1, 0), p.Above, p.Below];

    private static List<HashSet<BlockPos>> Components(HashSet<BlockPos> cells, Func<BlockPos, IEnumerable<BlockPos>> neighbours)
    {
        var seen = new HashSet<BlockPos>();
        var result = new List<HashSet<BlockPos>>();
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
                    if (cells.Contains(n) && seen.Add(n))
                    {
                        component.Add(n);
                        queue.Enqueue(n);
                    }
                }
            }

            result.Add(component);
        }

        return result;
    }
}
