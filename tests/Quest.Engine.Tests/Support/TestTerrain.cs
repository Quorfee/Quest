using Quest.Engine.Core;
using Quest.Engine.World;

namespace Quest.Engine.Tests.Support;

/// <summary>Flat ground for world tests: stone below, earth, then turf at z = 0; you stand at z = 1.</summary>
internal sealed class TestTerrain(int size = 48) : IWorldGenerator
{
    public BlockBounds Bounds { get; } = new(new BlockPos(0, 0, -4), new BlockPos(size - 1, size - 1, 15));

    public void Generate(Chunk chunk, MaterialPalette palette)
    {
        var stone = palette.IndexOf(Id.Parse("base:stone"));
        var earth = palette.IndexOf(Id.Parse("base:earth"));
        var grass = palette.IndexOf(Id.Parse("base:grass"));
        var origin = chunk.Position.Origin;
        for (var z = 0; z < 16; z++)
        {
            var wz = origin.Z + z;
            var material = wz switch
            {
                > 0 => (ushort)0,
                0 => grass,
                >= -2 => earth,
                _ => stone,
            };
            if (material == 0)
            {
                continue;
            }

            for (var y = 0; y < 16; y++)
            {
                for (var x = 0; x < 16; x++)
                {
                    chunk.Set(x, y, z, material);
                }
            }
        }
    }
}

/// <summary>Builds little structures into a voxel world for tests.</summary>
internal static class Build
{
    public static VoxelWorld World(int size = 48) =>
        new(new MaterialPalette(BasePack.Content.Materials.Values), new TestTerrain(size));

    public static void Box(VoxelWorld world, BlockPos min, BlockPos max, string material)
    {
        var index = world.Palette.IndexOf(Id.Parse(material));
        for (var z = min.Z; z <= max.Z; z++)
        {
            for (var y = min.Y; y <= max.Y; y++)
            {
                for (var x = min.X; x <= max.X; x++)
                {
                    world.SetRaw(new BlockPos(x, y, z), index);
                }
            }
        }
    }

    /// <summary>
    /// A hut with masonry walls (z 1-3) and a thatch roof (z 4) over the rectangle, with a
    /// one-wide door gap in the middle of the south wall.
    /// </summary>
    public static BlockPos Hut(VoxelWorld world, int x0, int y0, int x1, int y1)
    {
        Box(world, new(x0, y0, 1), new(x1, y1, 3), "base:masonry");
        Box(world, new(x0 + 1, y0 + 1, 1), new(x1 - 1, y1 - 1, 3), "base:air");
        Box(world, new(x0, y0, 4), new(x1, y1, 4), "base:thatch");
        var door = new BlockPos((x0 + x1) / 2, y0, 1);
        Box(world, door, door.Above, "base:air");
        return door;
    }
}
