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

    /// <summary>How sure the recogniser is, 0 to 1. Guesses below its threshold are never made.</summary>
    public double Confidence { get; init; } = 1;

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
    public static readonly Id Building = Id.Of("base", "building");
    public static readonly Id Tower = Id.Of("base", "tower");
    public static readonly Id Well = Id.Of("base", "well");
    public static readonly Id Boat = Id.Of("base", "boat");
}

/// <summary>
/// Turns block clusters into named features: walls, roof and floor; what kind of building a room is
/// (hut, cottage, house, barn, hall or tower); free-standing walls and towers; trees and woods;
/// rivers, ponds and wells; bridges and boats; hills. Each guess is scored, and one that falls below
/// <see cref="Threshold"/> is never made: anything built that doesn't fit is described plainly by
/// its material rather than guessed at.
/// </summary>
public sealed class FeatureRecogniser(VoxelWorld world)
{
    private const int Margin = 4;

    /// <summary>The least confidence a guess needs before it is named.</summary>
    public const double Threshold = 0.75;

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

        if (place.Kind == PlaceKind.Room && Dominant(walls) is { } builtWall && Dominant(roofs) is { } builtRoof &&
            Building(place, world.Palette[builtWall], world.Palette[builtRoof]) is { Confidence: >= Threshold } building)
        {
            features.Add(building);
        }

        return features;
    }

    /// <summary>
    /// What kind of building a room is, from its size, headroom, height, walls, roof and doors.
    /// Each kind is scored on how many of its signs are present.
    /// </summary>
    private Feature? Building(Place place, MaterialDefinition wall, MaterialDefinition roof)
    {
        if (wall.Natural)
        {
            return null;
        }

        var area = place.Cells.Count;
        var headroom = place.Cells.Select(Headroom).Order().ElementAt(place.Cells.Count / 2);
        var height = Height(place);
        var doors = place.Portals.Count(p => p.Kind == PortalKind.Door);
        var bounds = place.Bounds;
        var footprint = (bounds.Width + 2) * (bounds.Depth + 2);
        var stone = wall.Id.Name is "masonry" or "cobbles" or "stone";
        var thatched = roof.Id.Name == "thatch";

        static double Score(params bool[] signs) => signs.Count(s => s) / (double)signs.Length;

        var kinds = new List<(double Score, string Name, string[] Nouns, bool Landmark)>
        {
            (Score(footprint <= 49, height >= 8, height >= footprint / 4.0, doors >= 1), "a tower", ["tower", "building"], true),
            (Score(area >= 40, headroom >= 4, !stone, doors >= 1), "a barn", ["barn", "building"], false),
            (Score(area >= 40, headroom >= 4, stone, doors >= 1), "a hall", ["hall", "building"], false),
            (Score(area < 9, doors >= 1, true, headroom <= 4), "a hut", ["hut", "shed", "building"], false),
            (Score(area is >= 9 and < 40, doors >= 1, thatched, !stone), "a cottage", ["cottage", "house", "home", "building"], false),
            (Score(area is >= 9 and < 60, doors >= 1, !thatched || stone, height < 8), "a house", ["house", "home", "building"], false),
        };
        var best = kinds.OrderByDescending(k => k.Score).First();
        return new Feature(best.Name == "a tower" ? FeatureKinds.Tower : FeatureKinds.Building, best.Name, bounds)
        {
            Nouns = best.Nouns,
            Adjectives = [.. wall.Adjectives],
            Material = wall.Id,
            Landmark = best.Landmark,
            Confidence = best.Score,
        };
    }

    /// <summary>Open space above a standing cell before something solid.</summary>
    private int Headroom(BlockPos cell)
    {
        for (var dz = 1; dz <= 12; dz++)
        {
            if (world.IsSolid(cell.Offset(0, 0, dz)))
            {
                return dz;
            }
        }

        return 12;
    }

    /// <summary>How tall the building round a room stands, from its floor to its highest built block.</summary>
    private int Height(Place place)
    {
        var floor = place.Cells.Min(c => c.Z) - 1;
        var top = floor;
        var b = place.Bounds;
        for (var x = b.Min.X - 1; x <= b.Max.X + 1; x++)
        {
            for (var y = b.Min.Y - 1; y <= b.Max.Y + 1; y++)
            {
                for (var z = floor + 1; z <= floor + 24; z++)
                {
                    var p = new BlockPos(x, y, z);
                    if (world.IsSolid(p) && !world.Palette[world[p]].Natural)
                    {
                        top = Math.Max(top, z);
                    }
                }
            }
        }

        return top - floor;
    }

    private List<Feature> Outdoors(Place place)
    {
        var features = new List<Feature>();
        var b = place.Bounds;
        var scan = new BlockBounds(b.Min.Offset(-Margin, -Margin, -3), b.Max.Offset(Margin, Margin, 10));
        var wood = new HashSet<BlockPos>();
        var water = new HashSet<BlockPos>();
        var builtFree = new HashSet<BlockPos>();
        var floating = new HashSet<BlockPos>();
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
                    else if (material is { Solid: true, Natural: false } && palette.IsLiquid(world[p.Below]))
                    {
                        floating.Add(p);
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

        // Water: a narrow deep shaft ringed with stone is a well; long thin bodies are rivers, the rest ponds.
        foreach (var body in Components(water, Horizontal).Where(w => w.Count >= 2))
        {
            var bounds = BlockBounds.Of(body);
            if (Well(body, bounds) is { Confidence: >= Threshold } well)
            {
                features.Add(well);
                continue;
            }

            if (body.Count < 3)
            {
                continue;
            }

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

        // Boats: built things afloat that touch no land.
        var boats = new HashSet<BlockPos>();
        foreach (var hull in Components(floating, Horizontal).Where(h => h.Count is >= 3 and <= 60))
        {
            var touches = hull.SelectMany(p => Sides.Select(s => p.Offset(s.Dx, s.Dy, 0))).Count(n => !hull.Contains(n) && world.IsSolid(n));
            var score = (touches == 0 ? 0.5 : 0) + (hull.Count <= 40 ? 0.25 : 0) + (BlockBounds.Of(hull).Height <= 2 ? 0.25 : 0);
            if (score >= Threshold)
            {
                boats.UnionWith(hull);
                var m = palette[Dominant(hull.GroupBy(p => world[p]).ToDictionary(g => g.Key, g => g.Count()))!.Value];
                features.Add(new Feature(FeatureKinds.Boat, m.Id.Name is "planks" or "wood" ? "a wooden boat" : $"a boat of {m.Name}", BlockBounds.Of(hull))
                {
                    Nouns = ["boat", "raft", "vessel"],
                    Adjectives = [.. m.Adjectives, "wooden"],
                    Material = m.Id,
                    Count = hull.Count,
                    Confidence = score,
                });
            }
        }

        // Bridges: standing on built material with water just below or beside.
        var bridgeCells = place.Cells
            .Where(c => !boats.Contains(c.Below) && !palette[world[c.Below]].Natural && Enumerable.Range(2, 3).Any(d => palette.IsLiquid(world[c.Offset(0, 0, -d)])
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
                    for (var z = foot.Z; world.IsSolid(foot with { Z = z }) && z < foot.Z + 16; z++)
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
            var tall = bounds.Height;
            var towerScore = ((tall >= 6 ? 1 : 0) + (tall >= 2 * Math.Max(bounds.Width, bounds.Depth) ? 1 : 0) + (bounds.Width * bounds.Depth <= 49 ? 1 : 0) + (bounds.Width >= 2 && bounds.Depth >= 2 ? 1 : 0)) / 4.0;
            if (towerScore >= Threshold)
            {
                features.Add(new Feature(FeatureKinds.Tower, $"a {Adjective(m)} {m.Name} tower".Replace("  ", " ", StringComparison.Ordinal), bounds)
                {
                    Nouns = ["tower"],
                    Adjectives = [.. m.Adjectives, .. m.Name.Split(' ')],
                    Material = m.Id,
                    Count = cluster.Count,
                    Landmark = true,
                    Confidence = towerScore,
                });
                continue;
            }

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

    /// <summary>A well: water in a shaft no more than two blocks across and two or more deep, ringed with built blocks.</summary>
    private Feature? Well(HashSet<BlockPos> body, BlockBounds bounds)
    {
        if (bounds.Width > 2 || bounds.Depth > 2)
        {
            return null;
        }

        var top = bounds.Max.Z;
        var rim = new HashSet<BlockPos>();
        foreach (var p in body.Where(p => p.Z == top))
        {
            for (var dx = -1; dx <= 1; dx++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    var n = p.Offset(dx, dy, 0);
                    if (!body.Contains(n))
                    {
                        rim.Add(n);
                    }
                }
            }
        }

        var built = rim.Count(n => (world.IsSolid(n) || world.IsSolid(n.Above)) && !world.Palette[world[world.IsSolid(n.Above) ? n.Above : n]].Natural);
        var deep = bounds.Height >= 2;
        var score = ((double)built / Math.Max(1, rim.Count) * 0.75) + (deep ? 0.25 : 0);
        var m = world.Palette[world[rim.FirstOrDefault(n => world.IsSolid(n.Above) && !world.Palette[world[n.Above]].Natural) is var r && r != default ? r.Above : rim.First()]];
        return new Feature(FeatureKinds.Well, m.Natural ? "a well" : $"a well of {m.Name}", bounds)
        {
            Nouns = ["well", "water"],
            Adjectives = [.. m.Adjectives],
            Material = Id.Of("base", "water"),
            Confidence = score,
        };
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

        // A wall that carries a roof beside it (built blocks over open space) is part of a building.
        return Sides.Any(s => world.IsSolid(wallFoot.Offset(s.Dx, s.Dy, 3)) && !world.Palette[world[wallFoot.Offset(s.Dx, s.Dy, 3)]].Natural
                              && world.IsOpen(wallFoot.Offset(s.Dx, s.Dy, 1)));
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
