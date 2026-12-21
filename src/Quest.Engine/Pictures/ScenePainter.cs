namespace Quest.Engine.Pictures;

/// <summary>A small picture as rows of 24-bit colours, (0, 0) top left.</summary>
public sealed class PictureRaster
{
    public PictureRaster(int width, int height)
    {
        Width = width;
        Height = height;
        Pixels = new int[width * height];
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>0xRRGGBB for each pixel, row by row.</summary>
    public int[] Pixels { get; }

    public int this[int x, int y] => Pixels[(y * Width) + x];

    internal void Set(int x, int y, int rgb)
    {
        if (x >= 0 && y >= 0 && x < Width && y < Height)
        {
            Pixels[(y * Width) + x] = rgb;
        }
    }

    internal int Get(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height ? Pixels[(y * Width) + x] : 0;
}

/// <summary>
/// Paints a <see cref="Scene"/> as a little pixel picture in the spirit of the illustrated adventures
/// of the 1980s: sky by time and weather, the lie of the land, water, trees in their season, cottages,
/// and rooms with their hearths and beds. Deterministic for a scene, so a place always looks the same
/// at the same time and weather. Front ends scale it up with hard pixel edges, or draw it in coloured
/// half-blocks in a terminal.
/// </summary>
public static class ScenePainter
{
    public const int Width = 96;
    public const int Height = 48;

    public static PictureRaster Paint(Scene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var canvas = new Canvas(new PictureRaster(Width, Height), scene.Seed);
        switch (scene.Setting)
        {
            case SceneSetting.Indoor:
                Indoor(canvas, scene);
                break;
            case SceneSetting.Cave:
                Cave(canvas, scene);
                break;
            default:
                Outdoor(canvas, scene);
                break;
        }

        return canvas.Raster;
    }

    // ---- Outdoors ---------------------------------------------------------------------------------

    private static bool IsAny(string weather, params string[] ids) => ids.Contains(weather);

    private static void Outdoor(Canvas c, Scene s)
    {
        var d = s.Daylight;
        var overcast = IsAny(s.Weather, "overcast", "drizzle", "rain", "sleet", "snow", "blizzard");
        var storm = s.Weather == "storm";
        var horizon = s.Mountains ? 24 : s.Hills ? 23 : 22;

        // Sky.
        var (dayTop, dayLow) = storm ? (0x464B55, 0x6A707A) : overcast ? (0x828A94, 0xAAAFB4) : (0x4682C8, 0xAACDEB);
        const int NightTop = 0x080A1E, NightLow = 0x1C2240;
        for (var y = 0; y < horizon + 2; y++)
        {
            var t = y / (double)horizon;
            var colour = Mix(Mix(NightTop, NightLow, t), Mix(dayTop, dayLow, t), d);
            if (d is > 0.05 and < 0.7 && !overcast && !storm)
            {
                // Sunrise and sunset warm the lower sky.
                colour = Mix(colour, 0xE68C50, Math.Max(0, t - 0.4) * (1 - (Math.Abs(d - 0.35) / 0.35)) * 0.9);
            }

            c.Row(y, colour);
        }

        if (!overcast && !storm)
        {
            if (d < 0.25)
            {
                for (var i = 0; i < 40; i++)
                {
                    c.Dot(c.Next(Width), c.Next(horizon - 4), Mix(0x606080, 0xFFFFFF, c.NextDouble()));
                }

                c.Disc(14 + c.Next(60), 6, 2.2, 0xE6E6D2);
            }
            else if (d > 0.3)
            {
                c.Disc(66 + c.Next(20), 6 + (int)((1 - d) * 10), 3.2, 0xFFE98A);
            }
        }

        // Far hills, blue with distance; mountains with snow on their tops.
        var far = Mix(0x5A7896, dayLow, 0.35);
        for (var x = 0; x < Width; x++)
        {
            var lift = s.Mountains ? (c.Noise(x * 0.09) * 14) + (c.Noise(x * 0.3) * 4)
                : s.Hills ? (c.Noise(x * 0.07) * 8) + 1
                : (c.Noise(x * 0.06) * 3) + 1;
            var top = horizon - (int)lift;
            for (var y = top; y <= horizon; y++)
            {
                var snowy = s.Mountains && y < top + 2 && lift > 10;
                c.Dot(x, y, snowy ? 0xE8ECF0 : Mix(far, 0x2E4630, (y - top) / Math.Max(1.0, lift)));
            }
        }

        // The ground, in its season, speckled.
        var snow = IsAny(s.Weather, "snow", "blizzard");
        var ground = snow ? 0xE1E6EB : s.Ground switch
        {
            SceneGround.Heath => 0x7A6450,
            SceneGround.Moor => 0x69595F,
            SceneGround.Marsh => 0x506E55,
            SceneGround.Sand => 0xD2BE8C,
            SceneGround.Rock => 0x78736E,
            _ => s.Season switch { "spring" => 0x5AA046, "autumn" => 0x827D3C, "winter" => 0x6E7860, _ => 0x508C37 },
        };
        for (var y = horizon + 1; y < Height; y++)
        {
            var t = (y - horizon) / (double)(Height - horizon);
            for (var x = 0; x < Width; x++)
            {
                c.Dot(x, y, Speckle(c, Mix(Mix(ground, far, 0.25), ground, t), 10));
            }
        }

        if (s.Sea)
        {
            for (var y = horizon + 1; y < horizon + 7; y++)
            {
                for (var x = 0; x < Width; x++)
                {
                    c.Dot(x, y, c.Next(9) == 0 ? 0xC8DCF0 : Speckle(c, 0x325A8C, 6));
                }
            }

            for (var x = 0; x < Width; x++)
            {
                c.Dot(x, horizon + 7, 0xE6DCB4);
            }

            if (s.Boat)
            {
                Boat(c, 60, horizon + 4);
            }
        }

        if (s.Wood)
        {
            // A line of woodland along the horizon.
            for (var x = -2; x < Width; x += 3)
            {
                c.Disc(x + c.Next(2), horizon + 1 - c.Next(3), 2.6 + c.NextDouble(), Mix(Leaf(s.Season), 0x14281E, 0.45));
            }
        }

        var riverAt = (double y) => 30 + (10 * Math.Sin((y * 0.22) + (s.Seed % 7)));
        if (s.River)
        {
            for (var y = horizon + 1; y < Height; y++)
            {
                var half = 0.5 + ((y - horizon) * 0.22);
                var mid = riverAt(y);
                for (var x = (int)(mid - half); x <= (int)(mid + half); x++)
                {
                    c.Dot(x, y, snow && s.Season == "winter" ? 0xB4C8DC : c.Next(12) == 0 ? 0x9CC4E4 : Speckle(c, 0x3C6EA0, 6));
                }
            }

            if (s.Bridge)
            {
                var y = horizon + 12;
                var half = (int)(0.5 + ((y - horizon) * 0.22)) + 3;
                var mid = (int)riverAt(y);
                c.Box(mid - half, y, (half * 2) + 1, 3, 0x7A5532);
                for (var x = mid - half; x <= mid + half; x += 2)
                {
                    c.Dot(x, y - 1, 0x5A3C22);
                }
            }
            else if (s.Boat && !s.Sea)
            {
                Boat(c, (int)riverAt(horizon + 14) - 3, horizon + 14);
            }
        }

        if (s.Pond)
        {
            c.Ellipse(64, horizon + 15, 11, 3.5, snow ? 0xB4C8DC : 0x3C6EA0);
            c.Ellipse(62, horizon + 14, 4, 1, 0x82AAD2);
        }

        // Buildings stand in the middle distance; a tower behind them; a well before them.
        if (s.Tower)
        {
            c.Box(10, horizon - 12, 7, 18, 0x8C8782);
            for (var x = 10; x < 17; x += 2)
            {
                c.Dot(x, horizon - 13, 0x8C8782);
            }

            c.Box(12, horizon - 7, 2, 3, 0x1E1E28);
        }

        var cottages = Math.Min(s.Buildings, 4);
        for (var i = 0; i < cottages; i++)
        {
            var x = 8 + (i * 22) + c.Next(6);
            if (s.River && Math.Abs(x + 5 - riverAt(horizon + 8)) < 9)
            {
                x += 14;
            }

            Cottage(c, x, horizon + 8 + c.Next(3) - (i % 2), s.Daylight < 0.35);
        }

        if (s.Well)
        {
            c.Ellipse(50, horizon + 20, 3, 1.5, 0x8C8782);
            c.Box(47, horizon + 15, 1, 5, 0x5A3C22);
            c.Box(53, horizon + 15, 1, 5, 0x5A3C22);
            c.Box(46, horizon + 14, 9, 1, 0x825A32);
        }

        // Trees in the foreground, keeping out of the river.
        for (var i = 0; i < s.Trees + (s.Wood ? 4 : 0); i++)
        {
            var x = c.Next(Width);
            var y = horizon + 10 + c.Next(Height - horizon - 12);
            if (s.River && Math.Abs(x - riverAt(y)) < 8)
            {
                continue;
            }

            Tree(c, x, y, s.Season, 2.5 + ((y - horizon) * 0.12));
        }

        // Weather over everything, then the dark.
        Weather(c, s.Weather);
        c.Darken(0.22 + (0.78 * d), protect: Lit);
    }

    private const int Lit = 0xFFD764;

    private static void Cottage(Canvas c, int x, int y, bool night)
    {
        c.Box(x, y, 11, 6, 0xDCD2B4);
        for (var row = 0; row < 5; row++)
        {
            c.Box(x - 1 + row, y - 1 - row, 13 - (row * 2), 1, row == 0 ? 0x8C6E3C : 0xBE9F5A);
        }

        c.Box(x + 2, y + 2, 2, 4, 0x5A3C28);
        c.Box(x + 6, y + 2, 3, 2, night ? Lit : 0x323C46);
    }

    private static void Boat(Canvas c, int x, int y)
    {
        c.Box(x, y, 8, 2, 0x6E4628);
        c.Box(x + 1, y + 2, 6, 1, 0x5A3C22);
        c.Box(x + 4, y - 6, 1, 6, 0x5A3C22);
        for (var i = 0; i < 4; i++)
        {
            c.Box(x + 5, y - 6 + i, 3 - i, 1, 0xE6E1D2);
        }
    }

    private static int Leaf(string season) => season switch
    {
        "spring" => 0x50A03C,
        "autumn" => 0xC36E28,
        "winter" => 0x5A4632,
        _ => 0x2D6E2D,
    };

    private static void Tree(Canvas c, int x, int y, string season, double size)
    {
        c.Box(x, y - (int)size, 1, (int)size + 1, 0x4B3220);
        if (season == "winter")
        {
            for (var i = 0; i < 3; i++)
            {
                c.Dot(x - 1 - i, y - (int)size - i, 0x4B3220);
                c.Dot(x + 1 + i, y - (int)size - i, 0x4B3220);
            }

            return;
        }

        c.Disc(x, y - (int)(size * 1.8), size, Leaf(season));
        c.Disc(x - 1, y - (int)(size * 2), size * 0.5, Mix(Leaf(season), 0xFFFFFF, 0.2));
    }

    private static void Weather(Canvas c, string weather)
    {
        switch (weather)
        {
            case "drizzle" or "rain" or "storm":
                var drops = weather == "drizzle" ? 60 : weather == "rain" ? 140 : 220;
                for (var i = 0; i < drops; i++)
                {
                    var (x, y) = (c.Next(Width), c.Next(Height));
                    c.Blend(x, y, 0xB4C3D2, 0.7);
                    c.Blend(x - 1, y + 1, 0xB4C3D2, 0.5);
                }

                break;
            case "snow" or "blizzard" or "sleet":
                for (var i = 0; i < (weather == "blizzard" ? 260 : 110); i++)
                {
                    c.Blend(c.Next(Width), c.Next(Height), 0xFFFFFF, weather == "sleet" ? 0.55 : 0.9);
                }

                break;
            case "mist" or "fog":
                c.Haze(0xC8C8CD, weather == "fog" ? 0.6 : 0.35);
                break;
        }
    }

    // ---- Indoors ----------------------------------------------------------------------------------

    private static void Indoor(Canvas c, Scene s)
    {
        const int Floor = 32;
        var hearth = s.Furnishings.Contains("hearth");
        for (var y = 0; y < Floor; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                c.Dot(x, y, Speckle(c, 0x968264, 8));
            }
        }

        // Beams and boards.
        c.Box(0, 3, Width, 2, 0x4B3223);
        for (var x = 0; x < Width; x += 24)
        {
            c.Box(x, 0, 2, Floor, 0x4B3223);
        }

        for (var y = Floor; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                c.Dot(x, y, (y - Floor) % 4 == 0 ? 0x553A24 : Speckle(c, 0x785537, 6));
            }
        }

        // A window onto the sky, and a door.
        var sky = Mix(0x101428, IsAny(s.Weather, "overcast", "rain", "storm", "drizzle", "fog", "mist") ? 0x9AA0A8 : 0x8CBEE6, s.Daylight);
        c.Box(64, 8, 14, 11, 0x4B3223);
        c.Box(65, 9, 12, 9, sky);
        c.Box(70, 9, 1, 9, 0x4B3223);
        c.Box(65, 13, 12, 1, 0x4B3223);
        c.Box(6, 11, 11, Floor - 11, 0x5A3C28);
        c.Dot(15, 22, 0xC8B464);

        if (hearth)
        {
            c.Box(30, 12, 20, Floor - 12, 0x6E6964);
            c.Box(34, 18, 12, Floor - 18, 0x1E1A18);
            for (var i = 0; i < 14; i++)
            {
                c.Dot(36 + c.Next(8), Floor - 1 - c.Next(6), c.Next(2) == 0 ? 0xFF9628 : 0xFFDC50);
            }
        }

        if (s.Furnishings.Contains("bed"))
        {
            c.Box(70, 34, 22, 6, 0x6E4B2D);
            c.Box(71, 32, 20, 3, 0xA0372D);
            c.Box(72, 31, 5, 2, 0xE6E1D2);
        }

        if (s.Furnishings.Contains("barrels"))
        {
            for (var i = 0; i < 3; i++)
            {
                c.Ellipse(54 + (i * 7), 38, 3, 4, 0x8C5A32);
                c.Box(51 + (i * 7), 37, 7, 1, 0x3C3C3C);
            }
        }

        if (s.Furnishings.Contains("anvil"))
        {
            c.Box(22, 36, 10, 3, 0x3C3C41);
            c.Box(25, 39, 4, 4, 0x3C3C41);
            c.Box(20, 36, 2, 1, 0x3C3C41);
        }

        if (s.Furnishings.Contains("altar"))
        {
            c.Box(40, 26, 16, 8, 0xB4AFA5);
            c.Box(47, 22, 2, 4, 0xF0E6C8);
            c.Dot(47, 21, 0xFFDC50);
        }

        if (s.Furnishings.Contains("shelves"))
        {
            for (var y = 10; y < 28; y += 6)
            {
                c.Box(82, y, 12, 1, 0x4B3223);
                for (var x = 83; x < 93; x += 2)
                {
                    c.Box(x, y - 3, 1, 3, Mix(0x8C3C3C, 0x3C6E8C, c.NextDouble()));
                }
            }
        }

        if (!hearth && s.Furnishings.Count == 0)
        {
            // A plain table and stool, so an empty room isn't bare.
            c.Box(40, 34, 18, 2, 0x6E4B2D);
            c.Box(42, 36, 2, 6, 0x5A3C28);
            c.Box(54, 36, 2, 6, 0x5A3C28);
        }

        c.Darken(Math.Max(hearth ? 0.75 : 0.4, 0.45 + (0.5 * s.Daylight)), protect: 0xFFDC50);
    }

    // ---- Underground ------------------------------------------------------------------------------

    private static void Cave(Canvas c, Scene s)
    {
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var dx = (x - (Width / 2.0)) / (Width * 0.42);
                var dy = (y - (Height * 0.62)) / (Height * 0.55);
                var inside = (dx * dx) + (dy * dy);
                c.Dot(x, y, inside < 1 ? Mix(0x0C0B0A, 0x3C3732, Math.Clamp(inside, 0, 1)) : Speckle(c, 0x5A534B, 12));
            }
        }

        for (var i = 0; i < 9; i++)
        {
            var x = 14 + c.Next(Width - 28);
            var length = 3 + c.Next(7);
            for (var y = 0; y < length; y++)
            {
                c.Box(x - ((length - y) / 4), 6 + y, Math.Max(1, (length - y) / 2), 1, 0x5A534B);
            }
        }

        for (var x = 0; x < Width; x++)
        {
            for (var y = Height - 6 + (int)(c.Noise(x * 0.2) * 3); y < Height; y++)
            {
                c.Dot(x, y, Speckle(c, 0x46403A, 10));
            }
        }

        if (s.Pond || s.River)
        {
            c.Ellipse(Width / 2, Height - 4, 14, 2, 0x1E3246);
        }
    }

    // ---- Drawing ----------------------------------------------------------------------------------

    private static int Mix(int a, int b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        int Channel(int shift) => (int)Math.Round((((a >> shift) & 0xFF) * (1 - t)) + (((b >> shift) & 0xFF) * t));
        return (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
    }

    private static int Speckle(Canvas c, int colour, int amount)
    {
        var delta = c.Next((amount * 2) + 1) - amount;
        int Channel(int shift) => Math.Clamp(((colour >> shift) & 0xFF) + delta, 0, 255);
        return (Channel(16) << 16) | (Channel(8) << 8) | Channel(0);
    }

    private sealed class Canvas(PictureRaster raster, int seed)
    {
        private readonly Random _random = new(seed);

        public PictureRaster Raster { get; } = raster;

        public int Next(int max) => _random.Next(Math.Max(1, max));

        public double NextDouble() => _random.NextDouble();

        /// <summary>Smooth noise from 0 to 1 along a line, the same for the same seed.</summary>
        public double Noise(double x)
        {
            var i = (int)Math.Floor(x);
            var f = x - i;
            var u = f * f * (3 - (2 * f));
            return (Hash(i) * (1 - u)) + (Hash(i + 1) * u);
        }

        private double Hash(int i)
        {
            unchecked
            {
                var h = (uint)((i * 374761393) + (seed * 668265263));
                h = (h ^ (h >> 13)) * 1274126177;
                return (h ^ (h >> 16)) / (double)uint.MaxValue;
            }
        }

        public void Dot(int x, int y, int colour) => Raster.Set(x, y, colour);

        public void Row(int y, int colour)
        {
            for (var x = 0; x < Raster.Width; x++)
            {
                Raster.Set(x, y, colour);
            }
        }

        public void Box(int x, int y, int w, int h, int colour)
        {
            for (var j = 0; j < h; j++)
            {
                for (var i = 0; i < w; i++)
                {
                    Raster.Set(x + i, y + j, colour);
                }
            }
        }

        public void Disc(int cx, int cy, double r, int colour) => Ellipse(cx, cy, r, r, colour);

        public void Ellipse(int cx, int cy, double rx, double ry, int colour)
        {
            for (var y = (int)(cy - ry - 1); y <= cy + ry + 1; y++)
            {
                for (var x = (int)(cx - rx - 1); x <= cx + rx + 1; x++)
                {
                    var dx = (x - cx) / rx;
                    var dy = (y - cy) / ry;
                    if ((dx * dx) + (dy * dy) <= 1)
                    {
                        Raster.Set(x, y, colour);
                    }
                }
            }
        }

        public void Blend(int x, int y, int colour, double t) => Raster.Set(x, y, Mix(Raster.Get(x, y), colour, t));

        public void Haze(int colour, double strength)
        {
            for (var y = 0; y < Raster.Height; y++)
            {
                for (var x = 0; x < Raster.Width; x++)
                {
                    // Thicker in the distance, thinner close by.
                    Blend(x, y, colour, strength * (1.15 - (0.5 * y / Raster.Height)));
                }
            }
        }

        /// <summary>Dims everything to <paramref name="light"/>, except pixels of the protected colour (lit windows, flames).</summary>
        public void Darken(double light, int protect)
        {
            for (var i = 0; i < Raster.Pixels.Length; i++)
            {
                var p = Raster.Pixels[i];
                if (p != protect && p != Lit && p is not 0xFF9628)
                {
                    Raster.Pixels[i] = Mix(0, p, light);
                }
            }
        }
    }
}
