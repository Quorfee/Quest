using System.Globalization;
using Quest.Engine.Parsing;

namespace Quest.Engine.World;

/// <summary>A block position. X runs east, Y north and Z up; one block is one metre.</summary>
public readonly record struct BlockPos(int X, int Y, int Z)
{
    public ChunkPos Chunk => new(FloorDiv(X), FloorDiv(Y), FloorDiv(Z));

    /// <summary>Position inside its chunk, 0 to 15 on each axis.</summary>
    public (int X, int Y, int Z) Local => (Mod(X), Mod(Y), Mod(Z));

    public BlockPos Offset(int dx, int dy, int dz) => new(X + dx, Y + dy, Z + dz);

    public BlockPos Step(Direction direction, int distance = 1)
    {
        var (dx, dy, dz) = direction.Step();
        return new(X + (dx * distance), Y + (dy * distance), Z + (dz * distance));
    }

    public BlockPos Above => new(X, Y, Z + 1);

    public BlockPos Below => new(X, Y, Z - 1);

    public double DistanceTo(BlockPos other)
    {
        double dx = other.X - X, dy = other.Y - Y, dz = other.Z - Z;
        return Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
    }

    public double HorizontalDistanceTo(BlockPos other)
    {
        double dx = other.X - X, dy = other.Y - Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{X},{Y},{Z}");

    public static BlockPos Parse(string text)
    {
        var parts = text.Split(',');
        return parts.Length == 3
            ? new(Int(parts[0]), Int(parts[1]), Int(parts[2]))
            : throw new FormatException($"'{text}' is not a block position (x,y,z).");

        static int Int(string s) => int.Parse(s.Trim(), CultureInfo.InvariantCulture);
    }

    internal static int FloorDiv(int v) => v >> 4;

    internal static int Mod(int v) => v & 15;
}

/// <summary>A chunk position: a 16×16×16 cube of blocks.</summary>
public readonly record struct ChunkPos(int X, int Y, int Z)
{
    public const int Size = 16;

    public BlockPos Origin => new(X * Size, Y * Size, Z * Size);

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{X},{Y},{Z}");
}

/// <summary>An axis-aligned box of blocks, inclusive at both ends.</summary>
public readonly record struct BlockBounds(BlockPos Min, BlockPos Max)
{
    public int Width => Max.X - Min.X + 1;

    public int Depth => Max.Y - Min.Y + 1;

    public int Height => Max.Z - Min.Z + 1;

    public BlockPos Centre => new((Min.X + Max.X) / 2, (Min.Y + Max.Y) / 2, (Min.Z + Max.Z) / 2);

    public bool Contains(BlockPos p) =>
        p.X >= Min.X && p.X <= Max.X && p.Y >= Min.Y && p.Y <= Max.Y && p.Z >= Min.Z && p.Z <= Max.Z;

    public bool ContainsColumn(int x, int y) => x >= Min.X && x <= Max.X && y >= Min.Y && y <= Max.Y;

    public static BlockBounds Of(IEnumerable<BlockPos> positions)
    {
        int minX = int.MaxValue, minY = int.MaxValue, minZ = int.MaxValue;
        int maxX = int.MinValue, maxY = int.MinValue, maxZ = int.MinValue;
        foreach (var p in positions)
        {
            minX = Math.Min(minX, p.X);
            minY = Math.Min(minY, p.Y);
            minZ = Math.Min(minZ, p.Z);
            maxX = Math.Max(maxX, p.X);
            maxY = Math.Max(maxY, p.Y);
            maxZ = Math.Max(maxZ, p.Z);
        }

        return minX == int.MaxValue
            ? throw new ArgumentException("No positions.", nameof(positions))
            : new(new(minX, minY, minZ), new(maxX, maxY, maxZ));
    }

    public IEnumerable<ChunkPos> Chunks()
    {
        var a = Min.Chunk;
        var b = Max.Chunk;
        for (var z = a.Z; z <= b.Z; z++)
        {
            for (var y = a.Y; y <= b.Y; y++)
            {
                for (var x = a.X; x <= b.X; x++)
                {
                    yield return new ChunkPos(x, y, z);
                }
            }
        }
    }
}
