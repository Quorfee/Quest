using Quest.Engine.Core;
using Quest.Engine.Tests.Support;
using Quest.Engine.World;

namespace Quest.Engine.Tests.World;

public class FeatureRecogniserTests
{
    private static readonly AreaDefinition Field = new()
    {
        Id = Id.Parse("t:field"),
        Name = "the field",
        Bounds = new BlockBounds(new BlockPos(0, 0, -4), new BlockPos(47, 47, 15)),
    };

    private static (VoxelWorld World, PlaceGraph Graph, FeatureRecogniser Recogniser) Setup(Action<VoxelWorld> build)
    {
        var world = Build.World();
        build(world);
        return (world, new PlaceGraph(world, [Field]), new FeatureRecogniser(world));
    }

    [Fact]
    public void A_hut_has_walls_a_thatched_roof_and_a_floor()
    {
        var (_, graph, recogniser) = Setup(w => Build.Hut(w, 10, 10, 15, 14));
        var room = graph.Places.Single(p => p.Kind == PlaceKind.Room);

        var features = recogniser.Recognise(room);

        Assert.Contains(features, f => f.Kind == FeatureKinds.Walls && f.Name == "walls of dressed stone");
        Assert.Contains(features, f => f.Kind == FeatureKinds.Roof && f.Name == "a thatched roof");
        Assert.Contains(features, f => f.Kind == FeatureKinds.Floor);
    }

    [Fact]
    public void A_free_standing_line_of_stone_is_a_wall()
    {
        var (_, graph, recogniser) = Setup(w => Build.Box(w, new(20, 20, 1), new(24, 20, 2), "base:stone"));

        var wall = Assert.Single(recogniser.Recognise(graph.Find("t:field")!), f => f.Kind == FeatureKinds.Wall);

        Assert.Equal("a grey stone wall", wall.Name);
        Assert.Contains("wall", wall.Nouns);
    }

    [Fact]
    public void Unrecognised_built_blocks_are_described_plainly_rather_than_guessed()
    {
        var (_, graph, recogniser) = Setup(w => Build.Box(w, new(20, 20, 1), new(22, 22, 2), "base:planks"));

        var structure = Assert.Single(recogniser.Recognise(graph.Find("t:field")!), f => f.Kind == FeatureKinds.Structure);
        Assert.Equal("a sawn structure of planks", structure.Name);
    }

    [Fact]
    public void Trunks_with_leaves_are_trees_and_many_make_a_wood()
    {
        void Tree(VoxelWorld w, int x, int y)
        {
            Build.Box(w, new(x, y, 1), new(x, y, 4), "base:wood");
            Build.Box(w, new(x - 1, y - 1, 5), new(x + 1, y + 1, 6), "base:leaves");
        }

        var (_, graph, recogniser) = Setup(w => Tree(w, 20, 20));
        Assert.Single(recogniser.Recognise(graph.Find("t:field")!), f => f.Kind == FeatureKinds.Tree);

        (_, graph, recogniser) = Setup(w =>
        {
            for (var i = 0; i < 8; i++)
            {
                Tree(w, 4 + (i * 5), 30);
            }
        });
        var wood = Assert.Single(recogniser.Recognise(graph.Find("t:field")!), f => f.Kind == FeatureKinds.Wood);
        Assert.Equal(8, wood.Count);
    }

    [Fact]
    public void Long_water_is_a_river_and_planks_over_it_a_bridge()
    {
        var (_, graph, recogniser) = Setup(w =>
        {
            Build.Box(w, new(0, 20, -1), new(47, 23, 0), "base:water");
            Build.Box(w, new(24, 20, 0), new(25, 23, 0), "base:planks");
        });

        var features = recogniser.Recognise(graph.Places.OrderByDescending(p => p.Cells.Count).First());

        Assert.Contains(features, f => f.Kind == FeatureKinds.River);
        Assert.Contains(features, f => f.Kind == FeatureKinds.Bridge && f.Name == "a wooden bridge");
    }

    [Fact]
    public void A_tall_rise_of_rock_is_a_landmark_hill()
    {
        var (_, graph, recogniser) = Setup(w => Build.Box(w, new(30, 30, 1), new(36, 36, 8), "base:stone"));

        var hill = Assert.Single(recogniser.Recognise(graph.Find("t:field")!), f => f.Kind == FeatureKinds.Hill);
        Assert.Equal("a rocky hill", hill.Name);
        Assert.True(hill.Landmark);
    }

    /// <summary>A building with walls of a material, a roof and a door gap in the south wall.</summary>
    private static void Building(VoxelWorld w, int x0, int y0, int x1, int y1, int wallTop, string wall, string roof)
    {
        Build.Box(w, new(x0, y0, 1), new(x1, y1, wallTop), wall);
        Build.Box(w, new(x0 + 1, y0 + 1, 1), new(x1 - 1, y1 - 1, wallTop), "base:air");
        Build.Box(w, new(x0, y0, wallTop + 1), new(x1, y1, wallTop + 1), roof);
        var door = new BlockPos((x0 + x1) / 2, y0, 1);
        Build.Box(w, door, door.Above, "base:air");
    }

    private static Feature? BuildingOf(Action<VoxelWorld> build)
    {
        var (_, graph, recogniser) = Setup(build);
        var room = graph.Places.Where(p => p.Kind == PlaceKind.Room).MaxBy(p => p.Cells.Count)!;
        return recogniser.Recognise(room).FirstOrDefault(f => f.Kind == FeatureKinds.Building || f.Kind == FeatureKinds.Tower);
    }

    [Fact]
    public void Rooms_are_recognised_as_the_buildings_they_are()
    {
        Assert.Equal("a cottage", BuildingOf(w => Building(w, 10, 10, 15, 14, 3, "base:planks", "base:thatch"))?.Name);
        Assert.Equal("a house", BuildingOf(w => Building(w, 10, 10, 15, 14, 3, "base:masonry", "base:planks"))?.Name);
        Assert.Equal("a hut", BuildingOf(w => Building(w, 10, 10, 14, 13, 2, "base:planks", "base:thatch"))?.Name);
        Assert.Equal("a barn", BuildingOf(w => Building(w, 5, 5, 14, 12, 5, "base:planks", "base:thatch"))?.Name);
        Assert.Equal("a hall", BuildingOf(w => Building(w, 5, 5, 14, 12, 5, "base:masonry", "base:planks"))?.Name);

        var tower = BuildingOf(w => Building(w, 10, 10, 13, 13, 7, "base:masonry", "base:planks"));
        Assert.Equal("a tower", tower?.Name);
        Assert.True(tower!.Landmark);
    }

    [Fact]
    public void A_cave_is_never_taken_for_a_building()
    {
        var (_, graph, recogniser) = Setup(w =>
        {
            Build.Box(w, new(20, 20, 1), new(28, 28, 5), "base:stone");
            Build.Box(w, new(22, 22, 1), new(26, 26, 3), "base:air");
            Build.Box(w, new(24, 20, 1), new(24, 21, 2), "base:air");
        });

        Assert.All(graph.Places.Where(p => p.IsCovered), p => Assert.DoesNotContain(recogniser.Recognise(p), f => f.Kind == FeatureKinds.Building));
    }

    [Fact]
    public void A_stone_ringed_shaft_of_water_is_a_well_but_a_bare_puddle_is_not()
    {
        var (_, graph, recogniser) = Setup(w =>
        {
            Build.Box(w, new(20, 20, -3), new(20, 20, 0), "base:water");
            Build.Box(w, new(19, 19, 1), new(21, 21, 1), "base:masonry");
            Build.Box(w, new(20, 20, 1), new(20, 20, 1), "base:air");
            Build.Box(w, new(35, 35, 0), new(36, 35, 0), "base:water");
        });

        var features = recogniser.Recognise(graph.Find("t:field")!);
        var well = Assert.Single(features, f => f.Kind == FeatureKinds.Well);
        Assert.Equal("a well of dressed stone", well.Name);
        Assert.True(well.Confidence >= FeatureRecogniser.Threshold);
    }

    [Fact]
    public void Planks_afloat_and_touching_no_land_are_a_boat_not_a_bridge()
    {
        var (_, graph, recogniser) = Setup(w =>
        {
            Build.Box(w, new(10, 10, -2), new(30, 30, 0), "base:water");
            Build.Box(w, new(18, 18, 1), new(20, 22, 1), "base:planks");
        });

        var features = graph.Places.SelectMany(recogniser.Recognise).ToList();

        Assert.Contains(features, f => f.Kind == FeatureKinds.Boat && f.Name == "a wooden boat");
        Assert.DoesNotContain(features, f => f.Kind == FeatureKinds.Bridge);
    }

    [Fact]
    public void A_tall_narrow_pile_of_stone_is_a_tower_and_a_low_one_is_not()
    {
        var (_, graph, recogniser) = Setup(w => Build.Box(w, new(20, 20, 1), new(22, 22, 8), "base:masonry"));
        var tower = Assert.Single(recogniser.Recognise(graph.Find("t:field")!), f => f.Kind == FeatureKinds.Tower);
        Assert.Equal("a grey dressed stone tower", tower.Name);
        Assert.True(tower.Landmark);

        (_, graph, recogniser) = Setup(w => Build.Box(w, new(20, 20, 1), new(22, 22, 3), "base:masonry"));
        Assert.DoesNotContain(recogniser.Recognise(graph.Find("t:field")!), f => f.Kind == FeatureKinds.Tower);
    }
}
