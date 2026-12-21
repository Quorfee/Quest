namespace Quest.Engine.Sounds;

/// <summary>
/// Makes every ambient loop and effect from scratch, so the game has sound without shipping any
/// recordings: filtered noise for wind, rain, rivers and the sea, little sine sweeps for birds and
/// pings for coins. 16-bit mono at <see cref="SampleRate"/>. Loops join without a click. A pack can
/// replace any of them with its own recording (see <see cref="SoundLibrary"/>).
/// </summary>
public static class SoundSynth
{
    public const int SampleRate = 22050;

    /// <summary>Length of each ambient loop, in seconds.</summary>
    public const double LoopSeconds = 4;

    private static readonly double[] Chord = [523.25, 659.25, 783.99];
    private static readonly double[] Lullaby = [392.0, 329.63, 261.63];

    public static bool IsAmbient(string name) => Soundscape.Ambient.Contains(name);

    /// <summary>The sound by name, or null if there is no such sound.</summary>
    public static short[]? Make(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var s = new Sketch(name);
        if (IsAmbient(name))
        {
            // Make a little more than a loop, then fold the extra over the start so the ends meet.
            var length = (int)(LoopSeconds * SampleRate);
            var fold = SampleRate / 2;
            var raw = Ambience(s, name, length + fold);
            for (var i = 0; i < fold; i++)
            {
                var t = i / (double)fold;
                raw[i] = (float)((raw[i] * t) + (raw[length + i] * (1 - t)));
            }

            return Pcm(raw.AsSpan(0, length));
        }

        return Effect(s, name) is { } effect ? Pcm(effect) : null;
    }

    private static float[] Ambience(Sketch s, string name, int length)
    {
        var o = new float[length];
        switch (name)
        {
            case "wind":
            {
                var low = s.Filtered(length, 0.015);
                for (var i = 0; i < length; i++)
                {
                    var t = i / (double)SampleRate;
                    var gust = 0.55 + (0.3 * Math.Sin(2 * Math.PI * t / LoopSeconds)) + (0.15 * Math.Sin(2 * Math.PI * t * 3 / LoopSeconds));
                    o[i] = (float)(low[i] * gust * 6);
                }

                break;
            }

            case "rain" or "storm":
            {
                var hiss = s.Band(length, 0.05, 0.6);
                for (var i = 0; i < length; i++)
                {
                    o[i] = hiss[i] * (name == "storm" ? 0.9f : 0.55f);
                }

                s.Scatter(o, name == "storm" ? 160 : 90, (start, a) => s.Click(o, start, 0.002, a * 0.5));
                if (name == "storm")
                {
                    var rumble = s.Filtered(length, 0.004);
                    for (var i = 0; i < length; i++)
                    {
                        o[i] += rumble[i] * 9;
                    }
                }

                break;
            }

            case "river":
            {
                var flow = s.Band(length, 0.02, 0.15);
                for (var i = 0; i < length; i++)
                {
                    o[i] = flow[i] * (float)(1.6 + (0.3 * Math.Sin(i * 2 * Math.PI * 2 / length)));
                }

                s.Scatter(o, 40, (start, a) => s.Tone(o, start, 0.04, 400 + (s.Next() * 500), 900 + (s.Next() * 500), a * 0.12, 30));
                break;
            }

            case "sea":
            {
                var surf = s.Filtered(length, 0.08);
                for (var i = 0; i < length; i++)
                {
                    var swell = Math.Pow(Math.Sin(Math.PI * i / length), 2);
                    o[i] = (float)(surf[i] * (0.3 + (2.2 * swell)));
                }

                break;
            }

            case "birds":
                s.Scatter(o, 7, (start, a) =>
                {
                    var notes = 2 + (int)(s.Next() * 3);
                    var pitch = 2400 + (s.Next() * 1600);
                    for (var n = 0; n < notes; n++)
                    {
                        s.Tone(o, start + (n * SampleRate * 0.13), 0.08 + (s.Next() * 0.05), pitch, pitch * (1.2 + (s.Next() * 0.3)), 0.25 * a, 20);
                    }
                });
                break;
            case "night":
                for (var burst = 0.0; burst < length / (double)SampleRate; burst += 0.55 + (s.Next() * 0.3))
                {
                    for (var p = 0; p < 4; p++)
                    {
                        s.Tone(o, (burst + (p * 0.035)) * SampleRate, 0.02, 4400, 4400, 0.12, 200);
                    }
                }

                break;
            case "fire":
            {
                var roar = s.Filtered(length, 0.03);
                for (var i = 0; i < length; i++)
                {
                    o[i] = roar[i] * 2.5f;
                }

                s.Scatter(o, 120, (start, a) => s.Click(o, start, 0.004 + (s.Next() * 0.01), a * 0.6));
                break;
            }

            case "crowd":
                for (var voice = 0; voice < 4; voice++)
                {
                    var speech = s.Band(length, 0.03, 0.12);
                    var rate = 3 + (s.Next() * 2);
                    var phase = s.Next() * 10;
                    for (var i = 0; i < length; i++)
                    {
                        var syllables = Math.Max(0, Math.Sin((i / (double)SampleRate * rate * 2 * Math.PI) + phase) + Math.Sin((i / (double)SampleRate * rate * 0.37 * 2 * Math.PI) + phase) - 0.3);
                        o[i] += (float)(speech[i] * syllables * 1.1);
                    }
                }

                break;
            case "drips":
                s.Scatter(o, 9, (start, a) =>
                {
                    var f = 900 + (s.Next() * 900);
                    for (var echo = 0; echo < 3; echo++)
                    {
                        s.Tone(o, start + (echo * SampleRate * 0.12), 0.18, f, f * 0.8, a * 0.3 * Math.Pow(0.4, echo), 0);
                    }
                });
                break;
        }

        return o;
    }

    private static float[]? Effect(Sketch s, string name)
    {
        float[] Make(double seconds) => new float[(int)(seconds * SampleRate)];
        switch (name)
        {
            case "steps":
            {
                var o = Make(0.8);
                for (var n = 0; n < 2; n++)
                {
                    s.Thud(o, n * 0.35 * SampleRate, 0.07, 0.03, 0.7);
                }

                return o;
            }

            case "hooves":
            {
                var o = Make(1.0);
                foreach (var at in new[] { 0.0, 0.12, 0.45, 0.57 })
                {
                    s.Thud(o, at * SampleRate, 0.05, 0.12, 0.6);
                }

                return o;
            }

            case "pickup":
            {
                var o = Make(0.15);
                s.Tone(o, 0, 0.1, 600, 950, 0.35, 0);
                return o;
            }

            case "door":
            {
                var o = Make(0.9);
                s.Tone(o, 0, 0.55, 150, 230, 0.3, 9);
                s.Band(o, 0, 0.55, 0.05, 0.2, 0.15);
                s.Thud(o, 0.62 * SampleRate, 0.12, 0.02, 0.9);
                return o;
            }

            case "lock":
            {
                var o = Make(0.3);
                s.Click(o, 0, 0.01, 0.7);
                s.Click(o, 0.12 * SampleRate, 0.015, 0.8);
                return o;
            }

            case "eat":
            {
                var o = Make(0.8);
                for (var n = 0; n < 3; n++)
                {
                    s.Band(o, n * 0.22 * SampleRate, 0.08, 0.1, 0.5, 0.45);
                }

                return o;
            }

            case "drink":
            {
                var o = Make(0.9);
                for (var n = 0; n < 3; n++)
                {
                    s.Tone(o, n * 0.25 * SampleRate, 0.12, 220, 120, 0.4, 0);
                }

                return o;
            }

            case "fire":
            {
                var o = Make(0.7);
                s.Band(o, 0, 0.7, 0.01, 0.2, 0.5, swell: true);
                return o;
            }

            case "dig" or "chop":
            {
                var o = Make(0.9);
                for (var n = 0; n < 2; n++)
                {
                    s.Thud(o, n * 0.4 * SampleRate, 0.1, name == "dig" ? 0.02 : 0.08, 0.9);
                    s.Tone(o, n * 0.4 * SampleRate, 0.12, name == "dig" ? 90 : 180, name == "dig" ? 70 : 140, 0.4, 0);
                }

                return o;
            }

            case "craft" or "parry":
            {
                var o = Make(0.8);
                var times = name == "craft" ? new[] { 0.0, 0.28 } : new[] { 0.0 };
                foreach (var at in times)
                {
                    s.Tone(o, at * SampleRate, 0.4, 1800, 1790, 0.25, 0);
                    s.Tone(o, at * SampleRate, 0.3, 2710, 2700, 0.15, 0);
                    s.Click(o, at * SampleRate, 0.004, 0.6);
                }

                return o;
            }

            case "hit":
            {
                var o = Make(0.3);
                s.Band(o, 0, 0.12, 0.05, 0.5, 0.8);
                s.Thud(o, 0, 0.1, 0.02, 0.9);
                return o;
            }

            case "spell":
            {
                var o = Make(1.2);
                for (var n = 0; n < 5; n++)
                {
                    var f = 700 + (n * 260);
                    s.Tone(o, n * 0.08 * SampleRate, 0.9, f, f * 1.5, 0.12, 7);
                }

                return o;
            }

            case "coins":
            {
                var o = Make(0.6);
                for (var n = 0; n < 4; n++)
                {
                    var f = 3000 + (s.Next() * 1200);
                    s.Tone(o, (n * 0.07 + (s.Next() * 0.04)) * SampleRate, 0.12, f, f, 0.18, 0);
                }

                return o;
            }

            case "chime":
            {
                var o = Make(0.9);
                foreach (var (f, n) in Chord.Select((f, n) => (f, n)))
                {
                    s.Tone(o, n * 0.14 * SampleRate, 0.5, f, f, 0.3, 0);
                }

                return o;
            }

            case "sleep":
            {
                var o = Make(1.3);
                foreach (var (f, n) in Lullaby.Select((f, n) => (f, n)))
                {
                    s.Tone(o, n * 0.35 * SampleRate, 0.5, f, f, 0.2, 0);
                }

                return o;
            }

            case "thunder":
            {
                var o = Make(3.2);
                var rumble = s.Filtered(o.Length, 0.004);
                for (var i = 0; i < o.Length; i++)
                {
                    var t = i / (double)SampleRate;
                    o[i] = (float)(rumble[i] * 30 * Math.Min(1, t / 0.08) * Math.Exp(-t * 1.2));
                }

                return o;
            }

            default:
                return null;
        }
    }

    /// <summary>Scales to the loudest sample and converts to 16-bit.</summary>
    private static short[] Pcm(ReadOnlySpan<float> samples)
    {
        var peak = 0f;
        foreach (var v in samples)
        {
            peak = Math.Max(peak, Math.Abs(v));
        }

        var gain = peak > 0 ? 0.6f * short.MaxValue / Math.Max(peak, 0.4f) : 0;
        var pcm = new short[samples.Length];
        for (var i = 0; i < samples.Length; i++)
        {
            pcm[i] = (short)Math.Clamp(samples[i] * gain, short.MinValue, short.MaxValue);
        }

        return pcm;
    }

    /// <summary>Drawing tools for sound: noise, filters, tones, thuds and clicks, all from one seed.</summary>
    private sealed class Sketch(string name)
    {
        private readonly Random _random = new(Seed(name));

        public double Next() => _random.NextDouble();

        private float Noise() => (float)((_random.NextDouble() * 2) - 1);

        /// <summary>White noise through a one-pole low-pass: smaller <paramref name="a"/> is darker.</summary>
        public float[] Filtered(int length, double a)
        {
            var o = new float[length];
            var y = 0f;
            for (var i = 0; i < length; i++)
            {
                y += (float)a * (Noise() - y);
                o[i] = y;
            }

            return o;
        }

        /// <summary>Noise between two low-pass corners: a rough band-pass.</summary>
        public float[] Band(int length, double low, double high)
        {
            var o = new float[length];
            float a = 0, b = 0;
            for (var i = 0; i < length; i++)
            {
                var n = Noise();
                a += (float)high * (n - a);
                b += (float)low * (n - b);
                o[i] = a - b;
            }

            return o;
        }

        /// <summary>A burst of band-passed noise added into <paramref name="o"/>.</summary>
        public void Band(float[] o, double start, double seconds, double low, double high, double amplitude, bool swell = false)
        {
            var length = (int)(seconds * SampleRate);
            var band = Band(length, low, high);
            for (var i = 0; i < length && (int)start + i < o.Length; i++)
            {
                var t = i / (double)length;
                var envelope = swell ? Math.Sin(Math.PI * t) : Math.Min(1, t * 20) * (1 - t);
                o[(int)start + i] += (float)(band[i] * amplitude * envelope * 4);
            }
        }

        /// <summary>A sine sweeping from one pitch to another, with a quick attack and fade, and optional vibrato.</summary>
        public void Tone(float[] o, double start, double seconds, double from, double to, double amplitude, double vibrato)
        {
            var length = (int)(seconds * SampleRate);
            var phase = 0.0;
            for (var i = 0; i < length; i++)
            {
                var index = (int)start + i;
                if (index < 0 || index >= o.Length)
                {
                    continue;
                }

                var t = i / (double)length;
                var f = from + ((to - from) * t);
                if (vibrato > 0)
                {
                    f *= 1 + (0.03 * Math.Sin(2 * Math.PI * vibrato * i / SampleRate));
                }

                phase += 2 * Math.PI * f / SampleRate;
                var envelope = Math.Min(1, t * 30) * Math.Pow(1 - t, 2);
                o[index] += (float)(Math.Sin(phase) * amplitude * envelope);
            }
        }

        /// <summary>A dull knock: dark noise with a fast fall.</summary>
        public void Thud(float[] o, double start, double seconds, double brightness, double amplitude)
        {
            var length = (int)(seconds * SampleRate);
            var y = 0f;
            for (var i = 0; i < length && (int)start + i < o.Length; i++)
            {
                y += (float)brightness * (Noise() - y);
                o[(int)start + i] += (float)(y * amplitude * 12 * Math.Exp(-6.0 * i / length));
            }
        }

        /// <summary>A sharp tick.</summary>
        public void Click(float[] o, double start, double seconds, double amplitude)
        {
            var length = Math.Max(1, (int)(seconds * SampleRate));
            for (var i = 0; i < length && (int)start + i < o.Length; i++)
            {
                o[(int)start + i] += (float)(Noise() * amplitude * Math.Exp(-5.0 * i / length));
            }
        }

        /// <summary>Calls <paramref name="place"/> at random moments through <paramref name="o"/>, with a random loudness.</summary>
        public void Scatter(float[] o, int count, Action<double, double> place)
        {
            for (var n = 0; n < count; n++)
            {
                place(Next() * (o.Length - (SampleRate * 0.3)), 0.5 + (Next() * 0.5));
            }
        }

        private static int Seed(string text)
        {
            unchecked
            {
                var hash = (int)2166136261;
                foreach (var ch in text)
                {
                    hash = (hash ^ ch) * 16777619;
                }

                return hash & 0x7fffffff;
            }
        }
    }
}
