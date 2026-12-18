using System.IO.Compression;
using Quest.Engine.Core;

namespace Quest.Engine.World;

/// <summary>
/// A 16×16×16 cube of blocks. A chunk of one material stores no array at all, so empty air and
/// solid rock cost almost nothing until something changes.
/// </summary>
public sealed class Chunk
{
    public const int Volume = ChunkPos.Size * ChunkPos.Size * ChunkPos.Size;

    private ushort[]? _blocks;
    private ushort _uniform;

    public Chunk(ChunkPos position, ushort fill = 0)
    {
        Position = position;
        _uniform = fill;
    }

    public ChunkPos Position { get; }

    /// <summary>True once anything differs from what the generator made. Only these are saved.</summary>
    public bool Modified { get; internal set; }

    /// <summary>Bumped on every change, so caches know when to recompute.</summary>
    public int Version { get; private set; }

    public bool IsUniform => _blocks is null;

    public ushort this[int x, int y, int z]
    {
        get => _blocks is null ? _uniform : _blocks[Index(x, y, z)];
        set => Set(x, y, z, value);
    }

    public ushort Get(int x, int y, int z) => this[x, y, z];

    public void Set(int x, int y, int z, ushort material)
    {
        if (_blocks is null)
        {
            if (material == _uniform)
            {
                return;
            }

            _blocks = new ushort[Volume];
            Array.Fill(_blocks, _uniform);
        }

        _blocks[Index(x, y, z)] = material;
        Version++;
    }

    /// <summary>Fills the whole chunk with one material, dropping the array.</summary>
    public void Fill(ushort material)
    {
        _blocks = null;
        _uniform = material;
        Version++;
    }

    /// <summary>
    /// Encodes the chunk as a compressed blob: a list of the material ids it uses, then one local
    /// index per block. Storing ids keeps saves valid when packs add materials.
    /// </summary>
    public byte[] Encode(MaterialPalette palette)
    {
        var used = new List<ushort>();
        var local = new Dictionary<ushort, ushort>();
        var cells = new ushort[Volume];
        for (var i = 0; i < Volume; i++)
        {
            var m = _blocks?[i] ?? _uniform;
            if (!local.TryGetValue(m, out var l))
            {
                l = (ushort)used.Count;
                local[m] = l;
                used.Add(m);
            }

            cells[i] = l;
        }

        using var buffer = new MemoryStream();
        using (var deflate = new DeflateStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
        using (var writer = new BinaryWriter(deflate))
        {
            writer.Write((byte)1); // format version
            writer.Write((ushort)used.Count);
            foreach (var m in used)
            {
                writer.Write(palette[m].Id.ToString());
            }

            foreach (var c in cells)
            {
                writer.Write(c);
            }
        }

        return buffer.ToArray();
    }

    public static Chunk Decode(ChunkPos position, byte[] blob, MaterialPalette palette)
    {
        using var deflate = new DeflateStream(new MemoryStream(blob), CompressionMode.Decompress);
        using var reader = new BinaryReader(deflate);
        var version = reader.ReadByte();
        if (version != 1)
        {
            throw new InvalidDataException($"Unknown chunk format {version}.");
        }

        var count = reader.ReadUInt16();
        var map = new ushort[count];
        for (var i = 0; i < count; i++)
        {
            var id = Id.Parse(reader.ReadString());

            // A material from a pack that is no longer loaded becomes air rather than breaking the save.
            map[i] = palette.Contains(id) ? palette.IndexOf(id) : (ushort)0;
        }

        var chunk = new Chunk(position, map[0]);
        if (count > 1)
        {
            chunk._blocks = new ushort[Volume];
            for (var i = 0; i < Volume; i++)
            {
                chunk._blocks[i] = map[reader.ReadUInt16()];
            }
        }

        chunk.Modified = true;
        return chunk;
    }

    private static int Index(int x, int y, int z) => x + (ChunkPos.Size * (y + (ChunkPos.Size * z)));
}
