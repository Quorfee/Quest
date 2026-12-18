using Quest.Engine.Core;
using Quest.Engine.Parsing;
using Quest.Engine.Tests.Support;
using Quest.Engine.World;

namespace Quest.Engine.Tests.World;

public class VisibilityTests
{
    private static AreaDefinition Area(string id, int x0, int x1) => new()
    {
        Id = Id.Parse(id),
        Name = id,
        Bounds = new BlockBounds(new BlockPos(x0, 0, -4), new BlockPos(x1, 47, 15)),
    };

    [Fact]
    public void Walls_block_line_of_sight_and_glass_does_not()
    {
        var world = Build.World();
        var visibility = new Visibility(world);
        var a = new BlockPos(5, 10, 1);
        var b = new BlockPos(15, 10, 1);
        Assert.True(visibility.LineOfSight(a, b));

        Build.Box(world, new(10, 0, 1), new(10, 47, 5), "base:stone");
        Assert.False(visibility.LineOfSight(a, b));

        Build.Box(world, new(10, 10, 1), new(10, 10, 2), "base:glass");
        Assert.True(visibility.LineOfSight(a, b, toHeight: 1.6));
    }

    [Fact]
    public void Chunk_faces_connect_only_through_open_space()
    {
        var world = Build.World();
        var visibility = new Visibility(world);

        // Underground chunk: solid stone, nothing connects.
        Assert.False(visibility.FacesConnect(new ChunkPos(0, 0, -1), 0, 1));

        // Above ground: open air connects every face.
        Assert.True(visibility.FacesConnect(new ChunkPos(0, 0, 0), 0, 4));
    }

    [Fact]
    public void Potentially_visible_chunks_skip_sealed_rock()
    {
        var world = Build.World();
        var visibility = new Visibility(world);

        var visible = visibility.PotentiallyVisible(new BlockPos(8, 8, 1), radiusChunks: 3);

        Assert.Contains(new ChunkPos(2, 2, 0), visible);
        Assert.DoesNotContain(new ChunkPos(2, 2, -1), visible);
    }

    [Fact]
    public void Outdoors_you_see_neighbouring_ground_unless_a_wall_or_the_dark_hides_it()
    {
        var world = Build.World();
        var graph = new PlaceGraph(world, [Area("t:west", 0, 15), Area("t:middle", 16, 31), Area("t:east", 32, 47)]);
        var visibility = new Visibility(world);
        var west = graph.Find("t:west")!;
        var eye = new BlockPos(8, 24, 1);

        Assert.Equal(["t:east", "t:middle"], visibility.VisiblePlaces(graph, west, eye, 64).Select(p => p.Key).Order());
        Assert.Equal(["t:middle"], visibility.VisiblePlaces(graph, west, eye, 12).Select(p => p.Key));

        Build.Box(world, new(31, 0, 1), new(31, 47, 6), "base:stone");
        graph.Rebuild();
        var behindWall = visibility.VisiblePlaces(graph, graph.Find("t:west")!, eye, 64).Select(p => p.Key).ToList();
        Assert.Contains("t:middle", behindWall);
        Assert.DoesNotContain("t:east", behindWall);
    }

    [Fact]
    public void From_inside_a_hut_you_see_out_through_the_door()
    {
        var world = Build.World();
        Build.Hut(world, 10, 10, 15, 14);
        var graph = new PlaceGraph(world, [Area("t:green", 0, 47)]);
        var visibility = new Visibility(world);
        var room = graph.Places.Single(p => p.Kind == PlaceKind.Room);

        var seen = visibility.VisiblePlaces(graph, room, room.Anchor, 64);

        Assert.Equal(["t:green"], seen.Select(p => p.Key));
        Assert.Equal(Direction.South, room.Portals.Single().Direction);
    }

    [Fact]
    public void Landmarks_show_over_distance_when_their_top_is_in_sight()
    {
        var world = Build.World(64);
        Build.Box(world, new(50, 50, 1), new(56, 56, 12), "base:stone");
        var hill = new Feature(FeatureKinds.Hill, "a rocky hill", new BlockBounds(new(50, 50, 1), new(56, 56, 12))) { Landmark = true };
        var visibility = new Visibility(world);

        Assert.Single(visibility.VisibleLandmarks([hill], new BlockPos(2, 2, 1), range: 120));
        Assert.Empty(visibility.VisibleLandmarks([hill], new BlockPos(2, 2, 1), range: 20));
    }
}
