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
}
