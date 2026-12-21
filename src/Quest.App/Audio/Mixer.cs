using Quest.Engine.Sounds;

namespace Quest.App.Audio;

/// <summary>
/// Mixes the ambient loops and the effects into one stream. Ambient layers fade towards their new
/// loudness over a second or two when the scene changes, so walking from the green into the inn
/// sounds like it. Thread-safe: the game sets what plays, the audio thread pulls samples.
/// </summary>
public sealed class Mixer(Func<string, short[]?> sounds)
{
    private const double FadeSeconds = 1.5;

    private readonly object _gate = new();
    private readonly Dictionary<string, Loop> _loops = new(StringComparer.Ordinal);
    private readonly List<Shot> _shots = [];
    private readonly Random _random = new();

    public double Master { get; set; } = 0.8;

    public double Ambience { get; set; } = 0.7;

    public double Effects { get; set; } = 0.8;

    public bool Enabled { get; set; } = true;

    /// <summary>The ambient layers and how loud each is heading for, for tests and a sound panel.</summary>
    public IReadOnlyDictionary<string, double> Targets
    {
        get
        {
            lock (_gate)
            {
                return _loops.Where(l => l.Value.Target > 0).ToDictionary(l => l.Key, l => l.Value.Target, StringComparer.Ordinal);
            }
        }
    }

    public int Playing
    {
        get
        {
            lock (_gate)
            {
                return _shots.Count;
            }
        }
    }

    public void SetAmbience(IEnumerable<AmbientLayer> layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        var wanted = layers.ToDictionary(l => l.Sound, l => l.Volume, StringComparer.Ordinal);
        lock (_gate)
        {
            foreach (var loop in _loops.Values)
            {
                loop.Target = 0;
            }

            foreach (var (name, volume) in wanted)
            {
                if (!_loops.TryGetValue(name, out var loop))
                {
                    if (sounds(name) is not { Length: > 0 } samples)
                    {
                        continue;
                    }

                    // Start part-way through, so two loops never line up the same way twice.
                    loop = new Loop(samples) { Position = _random.Next(samples.Length) };
                    _loops[name] = loop;
                }

                loop.Target = volume;
            }
        }
    }

    public void Play(string effect)
    {
        if (!Enabled || sounds(effect) is not { Length: > 0 } samples)
        {
            return;
        }

        lock (_gate)
        {
            _shots.Add(new Shot(samples));
        }
    }

    /// <summary>Fills a buffer with the next samples. Called from the audio thread.</summary>
    public void Fill(short[] buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        var mix = new float[buffer.Length];
        lock (_gate)
        {
            if (Enabled)
            {
                var step = 1.0 / (FadeSeconds * SoundSynth.SampleRate);
                foreach (var loop in _loops.Values)
                {
                    for (var i = 0; i < mix.Length; i++)
                    {
                        loop.Gain += Math.Clamp(loop.Target - loop.Gain, -step, step);
                        if (loop.Gain > 0)
                        {
                            mix[i] += (float)(loop.Samples[loop.Position] * loop.Gain * Ambience);
                        }

                        loop.Position = (loop.Position + 1) % loop.Samples.Length;
                    }
                }

                // Now and then, thunder in a storm.
                if (_loops.TryGetValue("storm", out var storm) && storm.Gain > 0.3 && _random.NextDouble() < buffer.Length / (18.0 * SoundSynth.SampleRate) &&
                    sounds("thunder") is { } thunder)
                {
                    _shots.Add(new Shot(thunder) { Gain = storm.Gain / Math.Max(0.01, Effects) * Ambience });
                }

                foreach (var shot in _shots)
                {
                    for (var i = 0; i < mix.Length && shot.Position < shot.Samples.Length; i++)
                    {
                        mix[i] += (float)(shot.Samples[shot.Position++] * shot.Gain * Effects);
                    }
                }

                _shots.RemoveAll(s => s.Position >= s.Samples.Length);
            }
        }

        for (var i = 0; i < buffer.Length; i++)
        {
            buffer[i] = (short)Math.Clamp(mix[i] * Master, short.MinValue, short.MaxValue);
        }
    }

    private sealed class Loop(short[] samples)
    {
        public short[] Samples { get; } = samples;

        public int Position { get; set; }

        public double Gain { get; set; }

        public double Target { get; set; }
    }

    private sealed class Shot(short[] samples)
    {
        public short[] Samples { get; } = samples;

        public int Position { get; set; }

        public double Gain { get; init; } = 1;
    }
}
