using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Tests.Support;
using Quest.Engine.World;

namespace Quest.Engine.Tests.World;

public class IslandTests
{
    private static readonly IslandDefinition Isle = IslandPlan.Choose(BasePack.Content);

    // Building a full plan takes a fraction of a second, so the tests share a few.
    private static readonly Lazy<IslandPlan> One = new(() => new IslandPlan(Isle, 1));
    private static readonly Lazy<IslandGenerator> OneBlocks = new(() => new IslandGenerator(One.Value, 1));

    private static IslandPlan Plan => One.Value;

    private static IslandGenerator Blocks => OneBlocks.Value;

    private static VoxelWorld World() => new(new MaterialPalette(BasePack.Content.Materials.Values), Blocks);

    [Fact]
    public void The_base_pack_has_a_default_island()
    {
        Assert.Equal(Id.Of("base", "island"), Isle.Id);
        Assert.Equal(96, Isle.Size);
    }

    [Fact]
    public void The_same_seed_always_gives_the_same_island_and_another_seed_a_different_one()
    {
        var again = new IslandPlan(Isle, 1);
        var other = new IslandPlan(Isle, 2);

        Assert.Equal(IslandMap.Render(Plan), IslandMap.Render(again));
        Assert.Equal(Plan.Settlements.Select(s => s.Name), again.Settlements.Select(s => s.Name));
        Assert.NotEqual(IslandMap.Render(Plan), IslandMap.Render(other));
    }

    [Fact]
    public void The_island_is_ringed_by_sea()
    {
        for (var i = 0; i < Plan.Size; i++)
        {
            Assert.False(Plan.IsLand(new PlanCell(i, 0)));
            Assert.False(Plan.IsLand(new PlanCell(i, Plan.Size - 1)));
            Assert.False(Plan.IsLand(new PlanCell(0, i)));
            Assert.False(Plan.IsLand(new PlanCell(Plan.Size - 1, i)));
        }

        Assert.True(Plan.Cells().Count(Plan.IsLand) > Plan.Size * Plan.Size / 5);
    }

    [Fact]
    public void Rivers_only_run_downhill_and_reach_a_lake_or_the_sea()
    {
        var rivers = Plan.Cells().Where(Plan.IsRiver).ToList();
        Assert.NotEmpty(rivers);
        foreach (var source in rivers)
        {
            var c = source;
            for (var steps = 0; Plan.IsLand(c); steps++)
            {
                Assert.True(steps < Plan.Size * Plan.Size, $"River from {source} loops.");
                var next = Plan.Downstream[c.X, c.Y];
                Assert.NotNull(next);
                Assert.True(Plan.Filled[next.Value.X, next.Value.Y] <= Plan.Filled[c.X, c.Y], $"River climbs at {c}.");
                c = next.Value;
            }

            Assert.True(Plan.IsWater(c), $"River from {source} ends at {c}, which is not water.");
        }
    }

    [Fact]
    public void The_west_is_wetter_than_the_east()
    {
        double Mean(Func<PlanCell, bool> where) => Plan.Cells().Where(c => Plan.IsLand(c) && where(c)).Average(c => Plan.Rain[c.X, c.Y]);

        Assert.True(Mean(c => c.X < Plan.Size / 3) > Mean(c => c.X > Plan.Size * 2 / 3));
    }

    [Fact]
    public void Every_settlement_has_a_unique_name_and_a_reason_to_be_there()
    {
        Assert.Equal(Isle.Cities, Plan.Settlements.Count(s => s.Kind == SettlementKind.City));
        Assert.True(Plan.Settlements.Count >= Isle.Cities + Isle.Towns + Isle.Villages);
        Assert.Equal(Plan.Settlements.Count, Plan.Settlements.Select(s => s.Name).Distinct().Count());
        Assert.All(Plan.Settlements, s => Assert.True(Plan.IsLand(s.Cell)));
        Assert.All(Plan.Settlements.Where(s => s.Reason is SiteReason.Ford or SiteReason.Bridge or SiteReason.Confluence), s => Assert.True(Plan.IsRiver(s.Cell)));
    }

    [Fact]
    public void Roads_join_every_settlement()
    {
        var links = new Dictionary<PlanCell, List<PlanCell>>();
        foreach (var road in Plan.Roads)
        {
            for (var i = 0; i + 1 < road.Cells.Count; i++)
            {
                Link(road.Cells[i], road.Cells[i + 1]);
                Link(road.Cells[i + 1], road.Cells[i]);
            }
        }

        var reached = new HashSet<PlanCell> { Plan.Settlements[0].Cell };
        var queue = new Queue<PlanCell>(reached);
        while (queue.TryDequeue(out var c))
        {
            foreach (var n in links.GetValueOrDefault(c) ?? [])
            {
                if (reached.Add(n))
                {
                    queue.Enqueue(n);
                }
            }
        }

        Assert.All(Plan.Settlements, s => Assert.Contains(s.Cell, reached));

        void Link(PlanCell a, PlanCell b)
        {
            if (!links.TryGetValue(a, out var list))
            {
                links[a] = list = [];
            }

            list.Add(b);
        }
    }

    [Fact]
    public void Roads_cross_rivers_only_at_fords_bridges_and_ferries()
    {
        var crossings = Plan.Crossings.Select(c => c.Cell).ToHashSet();
        foreach (var road in Plan.Roads)
        {
            Assert.All(road.Cells.Where(c => Plan.IsRiver(c) || Plan.BiomeAt(c) == Biome.Lake), c => Assert.Contains(c, crossings));
            for (var i = 0; i + 1 < road.Cells.Count; i++)
            {
                PlanCell a = road.Cells[i], b = road.Cells[i + 1];
                if (a.X != b.X && a.Y != b.Y)
                {
                    PlanCell p = new(b.X, a.Y), q = new(a.X, b.Y);
                    var slipsBetween = (Plan.IsRiver(p) && Plan.Downstream[p.X, p.Y] == q) || (Plan.IsRiver(q) && Plan.Downstream[q.X, q.Y] == p);
                    Assert.False(slipsBetween, $"Road from {a} to {b} slips between river cells.");
                }
            }
        }

        Assert.All(Plan.Crossings.Where(c => c.Kind == CrossingKind.Ford), c => Assert.True(Plan.Flow[c.Cell.X, c.Cell.Y] < Isle.FordLimit));
    }

    [Fact]
    public void Set_pieces_go_where_their_rules_say()
    {
        var isle = Isle with
        {
            SetPieces =
            [
                new SetPieceRule { Place = Id.Of("test", "watchtower"), High = true, Remote = 4 },
                new SetPieceRule { Place = Id.Of("test", "ford-shrine"), Near = "river" },
            ],
        };
        var plan = new IslandPlan(isle, 1);

        var tower = Assert.Single(plan.SetPieces, p => p.Rule.Place.Name == "watchtower");
        Assert.All(plan.Settlements, s => Assert.True(s.Cell.DistanceTo(tower.Cell) >= 4));
        Assert.True(plan.Height[tower.Cell.X, tower.Cell.Y] > 0.5);
        Assert.Single(plan.SetPieces, p => p.Rule.Place.Name == "ford-shrine");

        var blocks = new IslandGenerator(plan, 1);
        Assert.Contains(blocks.Areas, a => a.Id == Id.Of("test", "watchtower"));
    }

    [Fact]
    public void The_map_draws_one_character_per_cell()
    {
        var lines = IslandMap.Render(Plan).TrimEnd('\n').Split('\n');

        Assert.Equal(Plan.Size, lines.Length);
        Assert.All(lines, l => Assert.Equal(Plan.Size, l.Length));
        Assert.Equal(Isle.Cities, lines.Sum(l => l.Count(ch => ch == 'C')));
    }

    [Fact]
    public void Chunks_come_out_the_same_whatever_order_they_are_made_in()
    {
        var settlement = Plan.Settlements[0];
        var start = Blocks.StartIn(settlement);
        var fresh = new VoxelWorld(new MaterialPalette(BasePack.Content.Materials.Values), new IslandGenerator(new IslandPlan(Isle, 1), 1));
        var used = World();

        // Make neighbours first in one world so any cross-chunk state would show.
        for (var dx = -1; dx <= 1; dx++)
        {
            _ = used[start.Offset(dx * 16, 16, 0)];
        }

        var palette = new MaterialPalette(BasePack.Content.Materials.Values);
        for (var dz = -16; dz <= 16; dz += 16)
        {
            var pos = start.Offset(0, 0, dz).Chunk;
            Assert.Equal(fresh.ChunkAt(pos).Encode(palette), used.ChunkAt(pos).Encode(palette));
        }
    }

    [Fact]
    public void The_edge_of_the_world_is_open_sea()
    {
        var world = World();

        Assert.True(Blocks.SurfaceAt(5, 5) < 0);
        Assert.Equal(0, Blocks.WaterAt(5, 5));
        Assert.True(world.MaterialAt(new BlockPos(5, 5, 0)).Liquid);
        Assert.True(world.IsOpen(new BlockPos(5, 5, 1)));
        Assert.Equal("bedrock", world.MaterialAt(new BlockPos(5, 5, Blocks.Bounds.Min.Z)).Id.Name);
    }

    [Fact]
    public void Every_settlement_is_an_area_with_dry_ground_to_stand_on_and_houses()
    {
        var world = World();
        foreach (var settlement in Plan.Settlements)
        {
            var area = Assert.Single(Blocks.Areas, a => a.Name == settlement.Name);
            Assert.Contains(settlement.Kind.ToString().ToLowerInvariant(), area.Tags);

            var start = Blocks.StartIn(settlement);
            Assert.True(start.Z > 0, $"{settlement.Name} stands in the sea.");
            Assert.True(world.IsOpen(start), $"{settlement.Name}: start is blocked.");
            Assert.True(world.IsSolid(start.Below), $"{settlement.Name}: nothing underfoot.");
            Assert.True(area.Bounds.Contains(start));
        }

        Assert.True(Blocks.HouseDoors.Count() >= Plan.Settlements.Count * 2);
        var door = Blocks.HouseDoors.First();
        Assert.True(world.IsOpen(door));
        Assert.True(world.IsOpen(door.Above));
        Assert.Equal("thatch", world.MaterialAt(new BlockPos(door.X, door.Y, door.Z + 3)).Id.Name);
    }

    [Fact]
    public void Rivers_carry_water_and_their_level_falls_towards_the_sea()
    {
        var world = World();
        var wet = 0;
        foreach (var c in Plan.Cells().Where(c => Plan.IsRiver(c) && Plan.Height[c.X, c.Y] > 0.1).Take(20))
        {
            var (x, y) = Blocks.Node(c);
            if (Blocks.WaterAt(x, y) is { } level)
            {
                wet++;
                Assert.True(world.MaterialAt(new BlockPos(x, y, level)).Liquid);
                var d = Plan.Downstream[c.X, c.Y]!.Value;
                var (dx, dy) = Blocks.Node(d);
                if (Blocks.WaterAt(dx, dy) is { } below)
                {
                    Assert.True(below <= level, $"River rises from {c} to {d}.");
                }
            }
        }

        Assert.True(wet >= 15, $"Only {wet} of 20 river nodes hold water.");
    }

    [Fact]
    public void Bridges_carry_roads_over_big_rivers_and_fords_are_shallow_gravel()
    {
        var world = World();
        foreach (var crossing in Plan.Crossings.Where(c => c.Kind != CrossingKind.Ferry).Take(6))
        {
            var (x, y) = Blocks.Node(crossing.Cell);
            var (found, deck) = (false, false);
            for (var dx = -6; dx <= 6 && !found; dx++)
            {
                for (var dy = -6; dy <= 6 && !found; dy++)
                {
                    var top = Blocks.SurfaceAt(x + dx, y + dy);
                    var material = world.MaterialAt(new BlockPos(x + dx, y + dy, top)).Id.Name;
                    if (crossing.Kind == CrossingKind.Ford && material == "gravel" && Blocks.WaterAt(x + dx, y + dy) is null)
                    {
                        found = true;
                    }
                    else if (crossing.Kind == CrossingKind.Bridge && Blocks.WaterAt(x + dx, y + dy) is { } water &&
                             world.MaterialAt(new BlockPos(x + dx, y + dy, water + 1)).Id.Name == "planks")
                    {
                        found = deck = true;
                    }
                }
            }

            Assert.True(found, $"No {crossing.Kind} at {crossing.Cell}.");
            Assert.Equal(crossing.Kind == CrossingKind.Bridge, deck);
        }
    }

    [Fact]
    public void Mountains_are_bare_rock_and_the_highest_peaks_carry_snow()
    {
        var world = World();
        var peak = Plan.Cells().Where(Plan.IsLand).MaxBy(c => Plan.Height[c.X, c.Y]);
        var (x, y) = Blocks.Node(peak);
        var top = Blocks.SurfaceAt(x, y);

        Assert.True(top > Isle.Height * 0.6);
        var rock = world.MaterialAt(new BlockPos(x, y, top)).Id.Name;
        Assert.True(rock is "snow" or "stone", rock);
    }
}
