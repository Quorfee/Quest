using System.Globalization;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.World;

namespace Quest.Engine.Pictures;

/// <summary>Where the 3D view looks from: an eye in block space, a heading and a tilt.</summary>
/// <param name="X">East.</param>
/// <param name="Y">North.</param>
/// <param name="Z">Up.</param>
/// <param name="Yaw">Radians clockwise from north.</param>
/// <param name="Pitch">Radians up from level.</param>
public readonly record struct Camera(double X, double Y, double Z, double Yaw, double Pitch);

/// <summary>
/// The optional 3D view of the same block world the text describes, drawn by casting a ray through the
/// blocks for each pixel (no meshes, no graphics card), so it runs wherever the apps do and only when
/// something changes: a turn played, or the view turned. It draws only chunks already made, shades by
/// face and distance, fades into the sky, dims at night, and stands people and creatures in it as
/// simple figures.
/// </summary>
public static class VoxelView
{
    /// <summary>How far the view reaches, in blocks.</summary>
    public const int Range = 72;

    private const double EyeHeight = 1.6;

    /// <summary>The player's eye, looking along <paramref name="yaw"/>.</summary>
    public static Camera CameraFor(GameSession game, double yaw, double pitch = -0.08)
    {
        ArgumentNullException.ThrowIfNull(game);
        var p = game.Player.Position ?? new BlockPos(0, 0, 0);
        return new Camera(p.X + 0.5, p.Y + 0.5, p.Z + EyeHeight, yaw, pitch);
    }

    public static PictureRaster Render(GameSession game, Camera camera, int width, int height, double fieldOfView = 1.3)
    {
        ArgumentNullException.ThrowIfNull(game);
        var raster = new PictureRaster(width, height);
        var blocks = game.Blocks;
        var palette = blocks.Palette;
        var colours = Enumerable.Range(0, palette.Count).Select(i => Parse(palette[(ushort)i].Colour)).ToArray();
        var see = Enumerable.Range(0, palette.Count).Select(i => palette[(ushort)i] is var m && m.Id != MaterialPalette.Air && m.Id.Name != "glass").ToArray();
        var daylight = Math.Max(game.Clock.Daylight.DaylightAt(game.Clock.Now), game.CurrentPlace?.IsCovered == true ? 0.55 : 0);
        var light = 0.18 + (0.82 * daylight);
        var weather = game.Weather.Current.Id.Name;
        var dull = weather is "overcast" or "drizzle" or "rain" or "storm" or "sleet" or "snow" or "blizzard" or "mist" or "fog";
        var skyHigh = Mix(0x0A0C20, dull ? 0x7E8690 : 0x4682C8, daylight);
        var skyLow = Mix(0x1C2240, dull ? 0xA6ABB0 : 0xAACDEB, daylight);
        var range = weather is "fog" ? 18 : weather is "mist" ? 36 : Range;
        var bounds = blocks.Bounds;

        var (sinYaw, cosYaw) = Math.SinCos(camera.Yaw);
        var (sinPitch, cosPitch) = Math.SinCos(camera.Pitch);
        var forward = (X: sinYaw * cosPitch, Y: cosYaw * cosPitch, Z: sinPitch);
        var right = (X: cosYaw, Y: -sinYaw, Z: 0.0);
        var up = (X: (right.Y * forward.Z) - (right.Z * forward.Y), Y: (right.Z * forward.X) - (right.X * forward.Z), Z: (right.X * forward.Y) - (right.Y * forward.X));
        var tanH = Math.Tan(fieldOfView / 2);
        var tanV = tanH * height / width;
        var depth = new double[width * height];

        Chunk? lastChunk = null;
        var lastPos = new ChunkPos(int.MinValue, 0, 0);
        for (var py = 0; py < height; py++)
        {
            var sy = 1 - ((py + 0.5) * 2 / height);
            for (var px = 0; px < width; px++)
            {
                var sx = ((px + 0.5) * 2 / width) - 1;
                var dx = forward.X + (sx * tanH * right.X) + (sy * tanV * up.X);
                var dy = forward.Y + (sx * tanH * right.Y) + (sy * tanV * up.Y);
                var dz = forward.Z + (sx * tanH * right.Z) + (sy * tanV * up.Z);
                var length = Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
                (dx, dy, dz) = (dx / length, dy / length, dz / length);

                var sky = Mix(skyLow, skyHigh, Math.Clamp(dz * 2.5, 0, 1));
                var colour = sky;
                var distance = double.PositiveInfinity;

                // Step from block to block along the ray (Amanatides and Woo).
                int x = (int)Math.Floor(camera.X), y = (int)Math.Floor(camera.Y), z = (int)Math.Floor(camera.Z);
                int stepX = Math.Sign(dx), stepY = Math.Sign(dy), stepZ = Math.Sign(dz);
                var tDeltaX = dx == 0 ? double.MaxValue : Math.Abs(1 / dx);
                var tDeltaY = dy == 0 ? double.MaxValue : Math.Abs(1 / dy);
                var tDeltaZ = dz == 0 ? double.MaxValue : Math.Abs(1 / dz);
                var tMaxX = dx == 0 ? double.MaxValue : (dx > 0 ? x + 1 - camera.X : camera.X - x) * tDeltaX;
                var tMaxY = dy == 0 ? double.MaxValue : (dy > 0 ? y + 1 - camera.Y : camera.Y - y) * tDeltaY;
                var tMaxZ = dz == 0 ? double.MaxValue : (dz > 0 ? z + 1 - camera.Z : camera.Z - z) * tDeltaZ;
                var face = 0;
                var t = 0.0;
                while (t < range)
                {
                    if (tMaxX < tMaxY && tMaxX < tMaxZ)
                    {
                        x += stepX;
                        t = tMaxX;
                        tMaxX += tDeltaX;
                        face = 0;
                    }
                    else if (tMaxY < tMaxZ)
                    {
                        y += stepY;
                        t = tMaxY;
                        tMaxY += tDeltaY;
                        face = 1;
                    }
                    else
                    {
                        z += stepZ;
                        t = tMaxZ;
                        tMaxZ += tDeltaZ;
                        face = stepZ < 0 ? 2 : 3;
                    }

                    if (x < bounds.Min.X || y < bounds.Min.Y || z < bounds.Min.Z || x > bounds.Max.X || y > bounds.Max.Y || z > bounds.Max.Z)
                    {
                        break;
                    }

                    var at = new BlockPos(x, y, z);
                    var chunkPos = at.Chunk;
                    if (chunkPos != lastPos)
                    {
                        lastPos = chunkPos;
                        lastChunk = blocks.IsLoaded(chunkPos) ? blocks.ChunkAt(chunkPos) : null;
                    }

                    if (lastChunk is null)
                    {
                        break;
                    }

                    var (lx, ly, lz) = at.Local;
                    var material = lastChunk[lx, ly, lz];
                    if (!see[material])
                    {
                        continue;
                    }

                    // Tops lit most, then the two kinds of side, then undersides; a little grain per block.
                    var shade = face switch { 2 => 1.0, 0 => 0.82, 1 => 0.68, _ => 0.5 };
                    var grain = 0.94 + (0.12 * Grain(x, y, z));
                    var surface = Scale(colours[material], shade * grain * light);
                    colour = Mix(surface, sky, Math.Pow(t / range, 1.6));
                    distance = t;
                    break;
                }

                raster.Set(px, py, colour);
                depth[(py * width) + px] = distance;
            }
        }

        Figures(game, camera, raster, depth, (forward, right, up), tanH, tanV, light, range);
        return raster;
    }

    /// <summary>People and creatures as upright figures, hidden behind whatever is nearer.</summary>
    private static void Figures(GameSession game, Camera camera, PictureRaster raster, double[] depth,
        ((double X, double Y, double Z) F, (double X, double Y, double Z) R, (double X, double Y, double Z) U) axes, double tanH, double tanV, double light, int range)
    {
        var (f, r, u) = axes;
        foreach (var being in game.World.Entities)
        {
            if (being.Kind is not (EntityKind.Npc or EntityKind.Creature) || !being.Location.IsNone || being.Position is not { } p)
            {
                continue;
            }

            double ox = p.X + 0.5 - camera.X, oy = p.Y + 0.5 - camera.Y;
            var forwardDistance = (ox * f.X) + (oy * f.Y) + ((p.Z - camera.Z) * f.Z);
            if (forwardDistance < 0.5 || forwardDistance > range)
            {
                continue;
            }

            var tall = being.Kind == EntityKind.Npc ? 1.8 : 0.9;
            var wide = being.Kind == EntityKind.Npc ? 0.6 : 0.9;
            var body = Scale(being.Kind == EntityKind.Npc ? Tunic(being.Id.Value) : 0x6E5034, light);
            var head = Scale(0xD2A582, light);
            (double X, double Y) Project(double z)
            {
                var oz = z - camera.Z;
                var depthAlong = (ox * f.X) + (oy * f.Y) + (oz * f.Z);
                var across = ((ox * r.X) + (oy * r.Y) + (oz * r.Z)) / depthAlong / tanH;
                var upward = ((ox * u.X) + (oy * u.Y) + (oz * u.Z)) / depthAlong / tanV;
                return ((across + 1) * raster.Width / 2, (1 - upward) * raster.Height / 2);
            }

            var feet = Project(p.Z);
            var top = Project(p.Z + tall);
            var halfWidth = wide / 2 / forwardDistance / tanH * raster.Width / 2;
            for (var y = (int)Math.Max(0, top.Y); y < Math.Min(raster.Height, feet.Y); y++)
            {
                var isHead = being.Kind == EntityKind.Npc && y < top.Y + ((feet.Y - top.Y) * 0.18);
                var half = isHead ? halfWidth * 0.6 : halfWidth;
                for (var x = (int)Math.Max(0, feet.X - half); x < Math.Min(raster.Width, feet.X + half); x++)
                {
                    var i = (y * raster.Width) + x;
                    if (forwardDistance < depth[i])
                    {
                        raster.Set(x, y, isHead ? head : body);
                        depth[i] = forwardDistance;
                    }
                }
            }
        }
    }

    private static int Tunic(long id) => (id % 5) switch
    {
        0 => 0x8C3C32,
        1 => 0x3C5A8C,
        2 => 0x5A7A3C,
        3 => 0x8C7A3C,
        _ => 0x6E4B78,
    };

    private static double Grain(int x, int y, int z)
    {
        unchecked
        {
            var h = (uint)((x * 73856093) ^ (y * 19349663) ^ (z * 83492791));
            h = (h ^ (h >> 13)) * 1274126177;
            return (h & 0xFFFF) / 65535.0;
        }
    }

    private static int Parse(string? colour) =>
        colour is { Length: 7 } && colour[0] == '#' && int.TryParse(colour.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb) ? rgb : 0x8C8C8C;

    private static int Scale(int colour, double factor)
    {
        int Channel(int shift) => Math.Clamp((int)(((colour >> shift) & 0xFF) * factor), 0, 255);
        return (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
    }

    private static int Mix(int a, int b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        int Channel(int shift) => (int)Math.Round((((a >> shift) & 0xFF) * (1 - t)) + (((b >> shift) & 0xFF) * t));
        return (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
    }
}
