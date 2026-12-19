using Quest.Engine.Core;
using Quest.Engine.Parsing;
using Quest.Engine.Tests.Support;
using Quest.Engine.Time;
using Quest.Engine.World;

namespace Quest.Engine.Tests.World;

public class PlaceGraphTests
{
    private static AreaDefinition Area(string id, string name, int x0, int y0, int x1, int y1, PlaceKind kind = PlaceKind.Outdoor, TravelTier tier = TravelTier.Room, int minutes = 1) =>
        new()
        {
            Id = Id.Parse(id),
            Name = name,
            Bounds = new BlockBounds(new BlockPos(x0, y0, -4), new BlockPos(x1, y1, 15)),
            Kind = kind,
            Tier = tier,
            Crossing = TimeSpan.FromMinutes(minutes),
        };

    [Fact]
    public void Recognises_a_hut_as_a_room_joined_to_the_outdoors_by_a_door()
    {
        var world = Build.World();
        var door = Build.Hut(world, 10, 10, 15, 14);
        var graph = new PlaceGraph(world, [Area("t:green", "the green", 0, 0, 47, 47), Area("t:hut", "the hut", 10, 10, 15, 14, PlaceKind.Room)]);

        var hut = graph.Find("t:hut")!;
        var green = graph.Find("t:green")!;
        Assert.Equal(PlaceKind.Room, hut.Kind);
        Assert.Equal(12, hut.Cells.Count); // 4 × 3 floor
        Assert.Contains(door, graph.Doors);

        var exit = Assert.Single(hut.Portals);
        Assert.Equal(PortalKind.Door, exit.Kind);
        Assert.Equal(Direction.South, exit.Direction);
        Assert.Same(green, exit.To);
        Assert.Equal(Direction.North, green.Portals.Single(p => p.To == hut).Direction);
    }

    [Fact]
    public void Digging_through_a_wall_adds_an_opening_and_bricking_up_the_door_removes_it()
    {
        var world = Build.World();
        var door = Build.Hut(world, 10, 10, 15, 14);
        var graph = new PlaceGraph(world, [Area("t:green", "the green", 0, 0, 47, 47), Area("t:hut", "the hut", 10, 10, 15, 14, PlaceKind.Room)]);
        var hut = graph.Find("t:hut")!;
        var version = graph.Version;

        // Knock a hole in the east wall.
        var east = new BlockPos(15, 12, 1);
        Build.Box(world, east, east.Above, "base:air");
        graph.Update([east, east.Above]);

        hut = graph.Find("t:hut")!;
        Assert.True(graph.Version > version);
        Assert.Equal(2, hut.Portals.Count);
        Assert.Contains(hut.Portals, p => p.Direction == Direction.East);

        // Brick up both openings: the hut is sealed.
        Build.Box(world, east, east.Above, "base:stone");
        Build.Box(world, door, door.Above, "base:stone");
        graph.Update([east, east.Above, door, door.Above]);

        Assert.Empty(graph.Find("t:hut")!.Portals);
        Assert.DoesNotContain(graph.Find("t:green")!.Portals, p => p.To.Key == "t:hut");
    }

    [Fact]
    public void A_lane_between_buildings_records_what_blocks_each_closed_direction()
    {
        var world = Build.World();

        // A three-wide lane running north out of town, shut in by buildings on either side and a wall at its foot.
        Build.Box(world, new(10, 10, 1), new(13, 20, 3), "base:masonry");
        Build.Box(world, new(17, 10, 1), new(20, 20, 3), "base:masonry");
        Build.Box(world, new(13, 9, 1), new(17, 9, 3), "base:masonry");
        var graph = new PlaceGraph(world, [Area("t:town", "the town", 0, 21, 30, 47), Area("t:lane", "the lane", 14, 10, 16, 20)]);

        var lane = graph.Find("t:lane")!;
        var exit = Assert.Single(lane.Portals);
        Assert.Equal(Direction.North, exit.Direction);
        Assert.Equal("t:town", exit.To.Key);
        Assert.Equal(
            [Direction.NorthEast, Direction.East, Direction.SouthEast, Direction.South, Direction.SouthWest, Direction.West, Direction.NorthWest],
            lane.Barriers.Keys.Order());
        Assert.All(lane.Barriers.Values, b => Assert.Equal(BarrierKind.Built, b));
    }

    [Fact]
    public void Open_ground_that_carries_on_into_a_neighbour_is_a_way_there_in_that_direction_too()
    {
        var world = Build.World();

        // A road along the north edge of a green: the green lies south of the road as well as east.
        var graph = new PlaceGraph(world, [Area("t:road", "the road", 0, 20, 30, 24), Area("t:green", "the green", 0, 0, 47, 47)]);

        var road = graph.Find("t:road")!;
        var south = road.Exit(Direction.South);
        Assert.NotNull(south);
        Assert.Equal("t:green", south.To.Key);
        Assert.Equal(-1, south.Arrival.Y - south.Cell.Y);
        Assert.False(road.Barriers.ContainsKey(Direction.South));
    }

    [Fact]
    public void Water_and_the_edge_of_the_world_are_barriers()
    {
        var world = Build.World();

        // A strip of bank between a pond to the east and the world's west edge.
        Build.Box(world, new(6, 0, -1), new(47, 47, 0), "base:water");
        var graph = new PlaceGraph(world, [Area("t:bank", "the bank", 0, 0, 5, 47)]);

        var bank = graph.Find("t:bank")!;
        Assert.Equal(BarrierKind.Water, bank.Barriers[Direction.East]);
        Assert.Equal(BarrierKind.Edge, bank.Barriers[Direction.West]);
    }

    [Fact]
    public void A_long_narrow_dug_passage_is_a_tunnel()
    {
        var world = Build.World();

        // A low stone hill, then a tunnel cut north into it from the open ground.
        Build.Box(world, new(20, 20, 1), new(30, 30, 5), "base:stone");
        Build.Box(world, new(25, 20, 1), new(25, 26, 2), "base:air");
        var graph = new PlaceGraph(world, [Area("t:field", "the field", 0, 0, 47, 47)]);

        var tunnel = graph.Places.Single(p => p.Kind == PlaceKind.Tunnel);
        Assert.Equal("a narrow tunnel", tunnel.Name);
        Assert.StartsWith("recognised-", tunnel.Key, StringComparison.Ordinal);
        var mouth = graph.Find("t:field")!.Portals.Single(p => p.To == tunnel);
        Assert.Equal(Direction.North, mouth.Direction);

        // Extending the tunnel keeps its identity.
        Build.Box(world, new(25, 27, 1), new(25, 28, 2), "base:air");
        graph.Update([new BlockPos(25, 27, 1), new BlockPos(25, 28, 2)]);
        var longer = graph.Places.Single(p => p.Kind == PlaceKind.Tunnel);
        Assert.Equal(tunnel.Key, longer.Key);
        Assert.True(longer.Cells.Count > tunnel.Cells.Count);
    }

    [Fact]
    public void Natural_rock_overhead_makes_a_cave()
    {
        var world = Build.World();
        Build.Box(world, new(20, 20, 1), new(30, 30, 6), "base:stone");
        Build.Box(world, new(22, 22, 1), new(28, 28, 3), "base:air");
        Build.Box(world, new(25, 19, 1), new(26, 21, 2), "base:air"); // a wide mouth
        var graph = new PlaceGraph(world, [Area("t:field", "the field", 0, 0, 47, 47)]);

        Assert.Single(graph.Places, p => p.Kind == PlaceKind.Cave);
    }

    [Fact]
    public void Outdoor_areas_join_by_paths_and_routes_follow_travel_time()
    {
        var world = Build.World();
        var graph = new PlaceGraph(world,
        [
            Area("t:green", "the green", 0, 0, 15, 47),
            Area("t:lane", "the lane", 16, 0, 31, 47),
            Area("t:wood", "the wood", 32, 0, 47, 47, tier: TravelTier.Overland, minutes: 120),
        ]);
        var green = graph.Find("t:green")!;
        var wood = graph.Find("t:wood")!;

        // The lane lies all along the green's east side, so north-east and south-east lead there too.
        Assert.Equal([Direction.NorthEast, Direction.East, Direction.SouthEast], green.Portals.Select(p => p.Direction).Order());
        Assert.All(green.Portals, p => Assert.Equal("t:lane", p.To.Key));
        var route = graph.Route(green, wood)!;
        Assert.Equal(["t:lane", "t:wood"], route.Select(p => p.To.Key));
        Assert.Equal(TimeSpan.FromMinutes(60.5), route[1].Time);
    }

    [Fact]
    public void Routes_search_coarse_regions_first()
    {
        var world = Build.World();
        AreaDefinition Region(string id, int x0, int x1) => Area(id, id, x0, 0, x1, 47, PlaceKind.Region);
        var graph = new PlaceGraph(world,
        [
            Region("t:west", 0, 23), Region("t:east", 24, 47),
            Area("t:a", "a", 0, 0, 11, 47) with { Parent = Id.Parse("t:west") },
            Area("t:b", "b", 12, 0, 23, 47) with { Parent = Id.Parse("t:west") },
            Area("t:c", "c", 24, 0, 35, 47) with { Parent = Id.Parse("t:east") },
            Area("t:d", "d", 36, 0, 47, 47) with { Parent = Id.Parse("t:east") },
        ]);

        var route = graph.Route(graph.Find("t:a")!, graph.Find("t:d")!)!;

        Assert.Equal(["t:b", "t:c", "t:d"], route.Select(p => p.To.Key));
        Assert.Equal("t:west", graph.Find("t:a")!.Root.Key);
    }

    [Fact]
    public void Ground_outside_any_area_is_open_country_in_tiles()
    {
        var graph = new PlaceGraph(Build.World(64), []);

        Assert.Equal(4, graph.Places.Count);
        Assert.All(graph.Places, p => Assert.Equal("open country", p.Name));
        Assert.All(graph.Places, p => Assert.Equal(TimeSpan.FromMinutes(10), p.Crossing));
    }

    [Fact]
    public void Two_exits_never_share_a_direction()
    {
        var world = Build.World();
        var graph = new PlaceGraph(world,
        [
            Area("t:centre", "centre", 16, 0, 31, 15),
            Area("t:nw", "nw", 0, 16, 23, 47),
            Area("t:ne", "ne", 24, 16, 47, 47),
            Area("t:w", "w", 0, 0, 15, 15),
            Area("t:e", "e", 32, 0, 47, 15),
        ]);

        var directions = graph.Find("t:centre")!.Portals.Select(p => p.Direction).ToList();
        Assert.Equal(directions.Count, directions.Distinct().Count());
    }
}
