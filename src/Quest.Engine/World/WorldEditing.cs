using Quest.Engine.Parsing;

namespace Quest.Engine.World;

/// <summary>A planned dig: where you end up standing to do it, and which blocks come out.</summary>
public sealed record DigPlan(BlockPos StandAt, IReadOnlyList<BlockPos> Blocks);

/// <summary>A planned build: where you stand, and which open cells get filled.</summary>
public sealed record BuildPlan(BlockPos StandAt, IReadOnlyList<BlockPos> Cells);

/// <summary>Works out which blocks a dig or build touches. Carrying it out is a matter of ledger entries.</summary>
public static class WorldEditing
{
    /// <summary>How far you will walk across a place to reach the face you asked to dig or build at.</summary>
    public const int Reach = 24;

    /// <summary>
    /// Plans digging in a direction. Sideways, you walk until a solid face is in front of you, then
    /// clear a passage two blocks high. Down removes the floor; up removes the block over your head.
    /// Returns null if there is nothing diggable that way.
    /// </summary>
    public static DigPlan? PlanDig(VoxelWorld world, BlockPos standing, Direction direction)
    {
        switch (direction)
        {
            case Direction.Down:
                return Diggable(world, standing.Below) ? new DigPlan(standing, [standing.Below]) : null;
            case Direction.Up:
                var overhead = standing.Offset(0, 0, 2);
                return Diggable(world, overhead) ? new DigPlan(standing, [overhead]) : null;
            case Direction.In or Direction.Out:
                return null;
        }

        var at = WalkToFace(world, standing, direction);
        var foot = at.Step(direction);
        var blocks = new[] { foot, foot.Above }.Where(p => world.IsSolid(p)).ToList();
        if (blocks.Count == 0 || !blocks.All(p => Diggable(world, p)))
        {
            return null;
        }

        return new DigPlan(at, blocks);
    }

    /// <summary>
    /// Plans a wall in a direction: fills the opening in front of you (a doorway or gap), or outdoors
    /// raises a section three wide and two high across your way. Only open cells are filled.
    /// </summary>
    public static BuildPlan? PlanWall(VoxelWorld world, BlockPos standing, Direction direction)
    {
        if (!Directions.IsCompass(direction))
        {
            return null;
        }

        // Indoors you cross the room to the wall or doorway; outdoors the wall goes up in front of you.
        var at = IsCovered(world, standing) ? WalkToFace(world, standing, direction, 8) : standing;
        var front = at.Step(direction);
        var (sx, sy, _) = direction.Step();
        var side = (X: -sy, Y: sx); // perpendicular on the ground
        var cells = new List<BlockPos>();
        var narrow = world.IsSolid(front.Offset(side.X, side.Y, 0)) && world.IsSolid(front.Offset(-side.X, -side.Y, 0));
        var width = narrow ? 0 : 1;
        for (var w = -width; w <= width; w++)
        {
            var column = front.Offset(side.X * w, side.Y * w, 0);
            foreach (var cell in new[] { column, column.Above })
            {
                if (world.IsOpen(cell) && world.Bounds.Contains(cell))
                {
                    cells.Add(cell);
                }
            }
        }

        return cells.Count == 0 ? null : new BuildPlan(at, cells);
    }

    /// <summary>Where you land after the floor goes: the first standing cell below.</summary>
    public static BlockPos Settle(VoxelWorld world, BlockPos position)
    {
        var p = position;
        while (p.Z > world.Bounds.Min.Z && !world.IsSolid(p.Below))
        {
            p = p.Below;
        }

        return p;
    }

    private static bool IsCovered(VoxelWorld world, BlockPos standing) =>
        Enumerable.Range(2, 7).Any(dz => world.IsSolid(standing.Offset(0, 0, dz)));

    private static BlockPos WalkToFace(VoxelWorld world, BlockPos standing, Direction direction, int reach = Reach)
    {
        var at = standing;
        for (var i = 0; i < reach; i++)
        {
            var next = at.Step(direction);
            var canStep = world.IsOpen(next) && world.IsOpen(next.Above) && world.IsSolid(next.Below);
            if (!canStep || IsGap(world, next, direction) || !world.Bounds.Contains(next))
            {
                break;
            }

            at = next;
        }

        return at;
    }

    /// <summary>A doorway-like gap: solid on both sides across the way you are going.</summary>
    private static bool IsGap(VoxelWorld world, BlockPos cell, Direction direction)
    {
        var (sx, sy, _) = direction.Step();
        return world.IsSolid(cell.Offset(-sy, sx, 0)) && world.IsSolid(cell.Offset(sy, -sx, 0));
    }

    private static bool Diggable(VoxelWorld world, BlockPos p) =>
        world.Bounds.Contains(p) && world.MaterialAt(p) is { Solid: true, Diggable: true };
}
