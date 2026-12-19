using System.Collections.Concurrent;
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
/// A generated world the game can be played in: where to start, which areas to name, which doors to
/// fit, and whether it is too big to hold at once.
/// </summary>
public interface IWorldLayout : IWorldGenerator
{
    /// <summary>The standing cell where a story starts if it names no place.</summary>
    BlockPos Start { get; }

    /// <summary>Buildings' front doorways, for fitting doors and locks.</summary>
    IReadOnlyList<(BuildingDefinition Building, BlockPos Cell)> Doorways { get; }

    /// <summary>Areas the generator names itself (settlements on an island), besides authored places.</summary>
    IReadOnlyList<AreaDefinition> Areas { get; }

    /// <summary>Too big to hold at once: the place graph covers a window round the player instead.</summary>
    bool Streamed { get; }

    /// <summary>The lowest and highest ground (or water surface) in a rectangle of columns.</summary>
    (int Low, int High) GroundRange(int x0, int y0, int x1, int y1);
}

/// <summary>
/// The truth layer: one continuous, sparse block grid in 16³ chunks. Chunks are generated on
/// demand; only chunks that change are kept as modified and saved.
/// </summary>
public sealed class VoxelWorld(MaterialPalette palette, IWorldGenerator generator)
{
    private readonly Dictionary<ChunkPos, Chunk> _chunks = [];
    private readonly ConcurrentDictionary<ChunkPos, Chunk> _prefetched = new();
    private Task _prefetch = Task.CompletedTask;

    public MaterialPalette Palette { get; } = palette;

    public IWorldGenerator Generator { get; } = generator;

    public BlockBounds Bounds => Generator.Bounds;

    /// <summary>Chunks that differ from the generated world.</summary>
    public IEnumerable<Chunk> ModifiedChunks => _chunks.Values.Where(c => c.Modified);

    /// <summary>Chunks held in memory, generated or changed.</summary>
    public int LoadedCount => _chunks.Count;

    public bool IsLoaded(ChunkPos position) => _chunks.ContainsKey(position);

    public Chunk ChunkAt(ChunkPos position)
    {
        if (!_chunks.TryGetValue(position, out var chunk))
        {
            if (!_prefetched.TryRemove(position, out chunk))
            {
                chunk = Generate(position);
            }

            _chunks[position] = chunk;
        }

        return chunk;
    }

    /// <summary>
    /// Generates chunks on a background thread so they are ready when the player gets there.
    /// Generation depends only on the seed, so a chunk made early is the same as one made late.
    /// </summary>
    public Task Prefetch(IEnumerable<ChunkPos> positions)
    {
        var wanted = positions.Where(p => !_chunks.ContainsKey(p) && !_prefetched.ContainsKey(p)).ToList();
        if (wanted.Count > 0)
        {
            _prefetch = _prefetch.ContinueWith(
                _ =>
                {
                    foreach (var position in wanted)
                    {
                        _prefetched.TryAdd(position, Generate(position));
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.Default);
        }

        return _prefetch;
    }

    /// <summary>
    /// Forgets generated chunks that are not wanted, to stay within a memory budget. Changed chunks
    /// are always kept: they are the player's mark on the world and go into the save.
    /// </summary>
    public int Unload(Func<ChunkPos, bool> keep)
    {
        var gone = _chunks.Where(c => !c.Value.Modified && !keep(c.Key)).Select(c => c.Key).ToList();
        foreach (var position in gone)
        {
            _chunks.Remove(position);
        }

        foreach (var position in _prefetched.Keys.Where(p => !keep(p)))
        {
            _prefetched.TryRemove(position, out _);
        }

        return gone.Count;
    }

    private Chunk Generate(ChunkPos position)
    {
        var chunk = new Chunk(position);
        Generator.Generate(chunk, Palette);
        chunk.Modified = false;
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
    public void Load(Chunk chunk)
    {
        _prefetched.TryRemove(chunk.Position, out _);
        _chunks[chunk.Position] = chunk;
    }

    /// <summary>Drops every loaded chunk; they regenerate on demand.</summary>
    public void Reset()
    {
        _chunks.Clear();
        _prefetched.Clear();
    }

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
