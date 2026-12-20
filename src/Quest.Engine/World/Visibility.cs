namespace Quest.Engine.World;

/// <summary>
/// What can be seen from where you stand. Doors and openings act as portals into the next place;
/// per-chunk face connectivity (the cave-culling flood fill block games use) skips hidden areas
/// cheaply; short voxel raycasts confirm line of sight; landmarks are seen from far off; and
/// darkness, fog and weather shorten the sight range the caller passes in.
/// </summary>
public sealed class Visibility(VoxelWorld world)
{
    private readonly Dictionary<ChunkPos, (int Version, ulong Mask)> _connectivity = [];

    /// <summary>Eye height above the standing cell's floor, in blocks.</summary>
    public const double EyeHeight = 1.6;

    /// <summary>True if nothing opaque lies strictly between the two points (block centres plus offsets).</summary>
    public bool LineOfSight(BlockPos from, BlockPos to, double fromHeight = EyeHeight, double toHeight = 0.5)
    {
        // Amanatides & Woo voxel traversal.
        double ox = from.X + 0.5, oy = from.Y + 0.5, oz = from.Z + fromHeight;
        double tx = to.X + 0.5, ty = to.Y + 0.5, tz = to.Z + toHeight;
        double dx = tx - ox, dy = ty - oy, dz = tz - oz;
        var length = Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
        if (length < 1e-6)
        {
            return true;
        }

        dx /= length;
        dy /= length;
        dz /= length;
        int x = (int)Math.Floor(ox), y = (int)Math.Floor(oy), z = (int)Math.Floor(oz);
        int endX = (int)Math.Floor(tx), endY = (int)Math.Floor(ty), endZ = (int)Math.Floor(tz);
        int stepX = Math.Sign(dx), stepY = Math.Sign(dy), stepZ = Math.Sign(dz);
        var tMaxX = Boundary(ox, dx);
        var tMaxY = Boundary(oy, dy);
        var tMaxZ = Boundary(oz, dz);
        var tDeltaX = stepX == 0 ? double.PositiveInfinity : Math.Abs(1 / dx);
        var tDeltaY = stepY == 0 ? double.PositiveInfinity : Math.Abs(1 / dy);
        var tDeltaZ = stepZ == 0 ? double.PositiveInfinity : Math.Abs(1 / dz);

        while (true)
        {
            if (tMaxX < tMaxY && tMaxX < tMaxZ)
            {
                if (tMaxX > length)
                {
                    return true;
                }

                x += stepX;
                tMaxX += tDeltaX;
            }
            else if (tMaxY < tMaxZ)
            {
                if (tMaxY > length)
                {
                    return true;
                }

                y += stepY;
                tMaxY += tDeltaY;
            }
            else
            {
                if (tMaxZ > length)
                {
                    return true;
                }

                z += stepZ;
                tMaxZ += tDeltaZ;
            }

            if (x == endX && y == endY && z == endZ)
            {
                return true;
            }

            var p = new BlockPos(x, y, z);
            if (world.Bounds.Contains(p) && world.IsOpaque(p))
            {
                return false;
            }
        }
    }

    /// <summary>True if any face of a chunk connects to another face through see-through blocks.</summary>
    public bool FacesConnect(ChunkPos chunk, int faceA, int faceB) => (Connectivity(chunk) & Bit(faceA, faceB)) != 0;

    /// <summary>
    /// Chunks that could be seen from the eye: a breadth-first walk that only crosses from one
    /// chunk face to another when see-through blocks join them inside the chunk.
    /// </summary>
    public IReadOnlySet<ChunkPos> PotentiallyVisible(BlockPos eye, int radiusChunks, BlockBounds? within = null)
    {
        var (low, high) = within is { } w ? (w.Min.Chunk, w.Max.Chunk) : (default(ChunkPos), default(ChunkPos));
        var start = eye.Chunk;
        var visible = new HashSet<ChunkPos> { start };
        var queue = new Queue<(ChunkPos Chunk, int EnteredBy)>();
        for (var face = 0; face < 6; face++)
        {
            Enqueue(start, face);
        }

        while (queue.TryDequeue(out var item))
        {
            for (var face = 0; face < 6; face++)
            {
                if (face == item.EnteredBy || !FacesConnect(item.Chunk, item.EnteredBy, face))
                {
                    continue;
                }

                Enqueue(item.Chunk, face);
            }
        }

        return visible;

        void Enqueue(ChunkPos from, int face)
        {
            var (fx, fy, fz) = FaceStep[face];
            var next = new ChunkPos(from.X + fx, from.Y + fy, from.Z + fz);
            if (Math.Abs(next.X - start.X) > radiusChunks || Math.Abs(next.Y - start.Y) > radiusChunks || Math.Abs(next.Z - start.Z) > radiusChunks)
            {
                return;
            }

            if (within is not null && (next.X < low.X || next.Y < low.Y || next.Z < low.Z || next.X > high.X || next.Y > high.Y || next.Z > high.Z))
            {
                return;
            }

            if (!InWorld(next) || !visible.Add(next))
            {
                return;
            }

            queue.Enqueue((next, Opposite(face)));
        }
    }

    /// <summary>
    /// The places you can see from <paramref name="here"/>: through its portals into neighbours and,
    /// outdoors, any open ground within <paramref name="sightRange"/> with a clear line of sight.
    /// </summary>
    public IReadOnlyList<Place> VisiblePlaces(PlaceGraph graph, Place here, BlockPos eye, double sightRange, Func<Portal, bool>? closed = null)
    {
        var seen = new List<Place>();
        foreach (var portal in here.Portals)
        {
            if (seen.Contains(portal.To) || closed?.Invoke(portal) == true)
            {
                continue;
            }

            // Through a door or opening you see the place beyond, if it is lit enough to see at all.
            var near = portal.Kind == PortalKind.Path ? NearestCell(portal.To, eye) : portal.Arrival;
            if (eye.DistanceTo(near) <= Math.Max(sightRange, 2) && (portal.Kind != PortalKind.Path || LineOfSight(eye, near, EyeHeight, EyeHeight)))
            {
                seen.Add(portal.To);
            }
        }

        if (!here.IsCovered && sightRange > 0)
        {
            // Only the graph's window can hold places, so the walk need not leave it.
            var chunks = PotentiallyVisible(eye, (int)Math.Ceiling(sightRange / ChunkPos.Size) + 1, graph.Window);
            foreach (var place in graph.Places)
            {
                if (place == here || seen.Contains(place) || place.Cells.Count == 0 || place.IsCovered)
                {
                    continue;
                }

                var target = NearestCell(place, eye);
                if (eye.DistanceTo(target) <= sightRange && chunks.Contains(target.Chunk) && LineOfSight(eye, target, EyeHeight, EyeHeight))
                {
                    seen.Add(place);
                }
            }
        }

        return seen;
    }

    /// <summary>Landmarks you can see: tall things whose top is in line of sight within the range.</summary>
    public IReadOnlyList<Feature> VisibleLandmarks(IEnumerable<Feature> landmarks, BlockPos eye, double range) =>
        [.. landmarks.Where(f => f.Landmark
            && eye.DistanceTo(f.Bounds.Centre) <= range
            && TopPoints(f.Bounds).Any(top => LineOfSight(eye, top, EyeHeight, 0.5)))];

    /// <summary>The top centre and top corners: a landmark shows if any of them does.</summary>
    private static IEnumerable<BlockPos> TopPoints(BlockBounds b)
    {
        var z = b.Max.Z + 1;
        yield return b.Centre with { Z = z };
        yield return new BlockPos(b.Min.X, b.Min.Y, z);
        yield return new BlockPos(b.Max.X, b.Min.Y, z);
        yield return new BlockPos(b.Min.X, b.Max.Y, z);
        yield return new BlockPos(b.Max.X, b.Max.Y, z);
    }

    private static BlockPos NearestCell(Place place, BlockPos eye) =>
        place.Cells.Count < 400 ? Place.NearestTo(place.Cells, eye) : ClampTo(place.Bounds, eye, place);

    private static BlockPos ClampTo(BlockBounds bounds, BlockPos eye, Place place)
    {
        var clamped = new BlockPos(Math.Clamp(eye.X, bounds.Min.X, bounds.Max.X), Math.Clamp(eye.Y, bounds.Min.Y, bounds.Max.Y), place.Anchor.Z);
        return place.Contains(clamped) ? clamped : place.Anchor;
    }

    private bool InWorld(ChunkPos chunk)
    {
        var b = world.Bounds;
        return chunk.X >= b.Min.Chunk.X && chunk.X <= b.Max.Chunk.X
            && chunk.Y >= b.Min.Chunk.Y && chunk.Y <= b.Max.Chunk.Y
            && chunk.Z >= b.Min.Chunk.Z && chunk.Z <= b.Max.Chunk.Z;
    }

    private ulong Connectivity(ChunkPos position)
    {
        var chunk = world.ChunkAt(position);
        if (_connectivity.TryGetValue(position, out var cached) && cached.Version == chunk.Version)
        {
            return cached.Mask;
        }

        ulong mask = 0;
        const int n = ChunkPos.Size;
        if (chunk.IsUniform)
        {
            mask = world.Palette.IsOpaque(chunk[0, 0, 0]) ? 0 : ulong.MaxValue;
        }
        else
        {
            var seen = new bool[Chunk.Volume];
            var queue = new Queue<(int X, int Y, int Z)>();
            for (var start = 0; start < Chunk.Volume; start++)
            {
                int sx = start % n, sy = start / n % n, sz = start / (n * n);
                if (seen[start] || world.Palette.IsOpaque(chunk[sx, sy, sz]))
                {
                    continue;
                }

                var faces = 0;
                seen[start] = true;
                queue.Enqueue((sx, sy, sz));
                while (queue.TryDequeue(out var c))
                {
                    faces |= FacesOf(c.X, c.Y, c.Z);
                    foreach (var (dx, dy, dz) in FaceStep)
                    {
                        int x = c.X + dx, y = c.Y + dy, z = c.Z + dz;
                        if (x is < 0 or >= n || y is < 0 or >= n || z is < 0 or >= n)
                        {
                            continue;
                        }

                        var i = x + (n * (y + (n * z)));
                        if (!seen[i] && !world.Palette.IsOpaque(chunk[x, y, z]))
                        {
                            seen[i] = true;
                            queue.Enqueue((x, y, z));
                        }
                    }
                }

                for (var a = 0; a < 6; a++)
                {
                    for (var b = 0; b < 6; b++)
                    {
                        if ((faces & (1 << a)) != 0 && (faces & (1 << b)) != 0)
                        {
                            mask |= Bit(a, b);
                        }
                    }
                }
            }
        }

        _connectivity[position] = (chunk.Version, mask);
        return mask;
    }

    private static int FacesOf(int x, int y, int z)
    {
        const int last = ChunkPos.Size - 1;
        var faces = 0;
        if (x == last) faces |= 1 << 0;
        if (x == 0) faces |= 1 << 1;
        if (y == last) faces |= 1 << 2;
        if (y == 0) faces |= 1 << 3;
        if (z == last) faces |= 1 << 4;
        if (z == 0) faces |= 1 << 5;
        return faces;
    }

    private static ulong Bit(int a, int b) => 1UL << ((a * 6) + b);

    private static int Opposite(int face) => face ^ 1;

    /// <summary>Faces: +X, -X, +Y, -Y, +Z, -Z.</summary>
    private static readonly (int X, int Y, int Z)[] FaceStep = [(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)];

    private static double Boundary(double origin, double direction)
    {
        if (direction > 0)
        {
            return (Math.Floor(origin) + 1 - origin) / direction;
        }

        if (direction < 0)
        {
            return (origin - Math.Floor(origin)) / -direction;
        }

        return double.PositiveInfinity;
    }
}
