using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;

namespace Quest.Engine.World;

/// <summary>Makes the original blocks of a chunk, deterministically, from the world's seed and plan.</summary>
public interface IWorldGenerator
{
    /// <summary>The playable extent. Outside it, the generator decides (ocean, rock or air).</summary>
    BlockBounds Bounds { get; }

    void Generate(Chunk chunk, MaterialPalette palette);
}

/// <summary>
/// The truth layer: one continuous, sparse block grid in 16³ chunks. Chunks are generated on
/// demand; only chunks that change are kept as modified and saved.
/// </summary>
public sealed class VoxelWorld(MaterialPalette palette, IWorldGenerator generator)
{
    private readonly Dictionary<ChunkPos, Chunk> _chunks = [];

    public MaterialPalette Palette { get; } = palette;

    public IWorldGenerator Generator { get; } = generator;

    public BlockBounds Bounds => Generator.Bounds;

    /// <summary>Chunks that differ from the generated world.</summary>
    public IEnumerable<Chunk> ModifiedChunks => _chunks.Values.Where(c => c.Modified);

    public Chunk ChunkAt(ChunkPos position)
    {
        if (!_chunks.TryGetValue(position, out var chunk))
        {
            chunk = new Chunk(position);
            Generator.Generate(chunk, Palette);
            chunk.Modified = false;
            _chunks[position] = chunk;
        }

        return chunk;
    }

    public ushort this[BlockPos p]
    {
        get
        {
            var (x, y, z) = p.Local;
            return ChunkAt(p.Chunk)[x, y, z];
        }
    }

    public MaterialDefinition MaterialAt(BlockPos p) => Palette[this[p]];

    public bool IsSolid(BlockPos p) => Palette.IsSolid(this[p]);

    public bool IsOpaque(BlockPos p) => Palette.IsOpaque(this[p]);

    public bool IsOpen(BlockPos p) => Palette.IsOpen(this[p]);

    /// <summary>Replaces a generated or loaded chunk, as when a save is restored.</summary>
    public void Load(Chunk chunk) => _chunks[chunk.Position] = chunk;

    /// <summary>Drops every loaded chunk; they regenerate on demand.</summary>
    public void Reset() => _chunks.Clear();

    /// <summary>The highest solid block in a column at or below <paramref name="fromZ"/>, or null.</summary>
    public int? GroundLevel(int x, int y, int fromZ)
    {
        for (var z = fromZ; z >= Bounds.Min.Z; z--)
        {
            if (IsSolid(new BlockPos(x, y, z)))
            {
                return z;
            }
        }

        return null;
    }

    internal void SetRaw(BlockPos p, ushort material)
    {
        var chunk = ChunkAt(p.Chunk);
        var (x, y, z) = p.Local;
        if (chunk[x, y, z] != material)
        {
            chunk.Set(x, y, z, material);
            chunk.Modified = true;
        }
    }
}

/// <summary>A block changed. Raised for the place graph, recogniser and describer.</summary>
public sealed record BlocksChanged(IReadOnlyCollection<BlockPos> Positions) : GameEvent;

/// <summary>A ledger change that sets one block, remembering the old one for undo.</summary>
public sealed class SetBlock(BlockPos position, Id material) : IChange
{
    private ushort _previous;
    private bool _wasModified;

    public BlockPos Position { get; } = position;

    public Id Material { get; } = material;

    public void Apply(WorldState world)
    {
        var blocks = Blocks(world);
        var chunk = blocks.ChunkAt(Position.Chunk);
        _wasModified = chunk.Modified;
        _previous = blocks[Position];
        blocks.SetRaw(Position, blocks.Palette.IndexOf(Material));
        world.Events.Publish(new BlocksChanged([Position]));
    }

    public void Revert(WorldState world)
    {
        var blocks = Blocks(world);
        blocks.SetRaw(Position, _previous);
        blocks.ChunkAt(Position.Chunk).Modified = _wasModified;
        world.Events.Publish(new BlocksChanged([Position]));
    }

    private static VoxelWorld Blocks(WorldState world) =>
        world.Blocks ?? throw new InvalidOperationException("This world has no block grid.");
}
