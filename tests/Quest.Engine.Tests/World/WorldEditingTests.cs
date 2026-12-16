using Quest.Engine.Parsing;
using Quest.Engine.Tests.Support;
using Quest.Engine.World;

namespace Quest.Engine.Tests.World;

public class WorldEditingTests
{
    [Fact]
    public void Digging_sideways_walks_to_the_face_and_clears_two_blocks()
    {
        var world = Build.World();
        Build.Box(world, new(20, 10, 1), new(30, 20, 6), "base:stone");

        var plan = WorldEditing.PlanDig(world, new BlockPos(10, 15, 1), Direction.East)!;

        Assert.Equal(new BlockPos(19, 15, 1), plan.StandAt);
        Assert.Equal([new BlockPos(20, 15, 1), new BlockPos(20, 15, 2)], plan.Blocks);
    }

    [Fact]
    public void Digging_down_takes_the_floor_and_up_the_block_overhead()
    {
        var world = Build.World();
        var here = new BlockPos(5, 5, 1);

        Assert.Equal([here.Below], WorldEditing.PlanDig(world, here, Direction.Down)!.Blocks);
        Assert.Null(WorldEditing.PlanDig(world, here, Direction.Up));
    }

    [Fact]
    public void Undiggable_material_or_open_ground_gives_no_plan()
    {
        var world = Build.World(16);
        Assert.Null(WorldEditing.PlanDig(world, new BlockPos(5, 5, 1), Direction.North));

        var deep = Build.World();
        Build.Box(deep, new(5, 5, 0), new(5, 5, 0), "base:bedrock");
        Assert.Null(WorldEditing.PlanDig(deep, new BlockPos(5, 5, 1), Direction.Down));
    }

    [Fact]
    public void A_wall_fills_a_doorway_exactly_or_raises_a_section_outdoors()
    {
        var world = Build.World();
        var door = Build.Hut(world, 10, 10, 15, 14);

        var fromInside = WorldEditing.PlanWall(world, new BlockPos(12, 12, 1), Direction.South)!;
        Assert.Equal([door, door.Above], fromInside.Cells);

        var fromOutside = WorldEditing.PlanWall(world, door.Offset(0, -1, 0), Direction.North)!;
        Assert.Equal([door, door.Above], fromOutside.Cells);

        var open = WorldEditing.PlanWall(world, new BlockPos(30, 30, 1), Direction.East)!;
        Assert.Equal(6, open.Cells.Count);
    }

    [Fact]
    public void Settle_drops_to_the_next_floor()
    {
        var world = Build.World();
        Build.Box(world, new(5, 5, -2), new(5, 5, 0), "base:air");

        Assert.Equal(new BlockPos(5, 5, -2), WorldEditing.Settle(world, new BlockPos(5, 5, 1)));
    }
}
