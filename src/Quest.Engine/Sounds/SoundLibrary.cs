using System.Collections.Concurrent;
using Quest.Engine.Packs;

namespace Quest.Engine.Sounds;

/// <summary>
/// Finds each sound by name: a pack's own recording, <c>sounds/&lt;name&gt;.wav</c> in the story's pack
/// or the packs under it, else the one <see cref="SoundSynth"/> makes. Everything comes back as 16-bit
/// mono at <see cref="SoundSynth.SampleRate"/>, made once and kept.
/// </summary>
public sealed class SoundLibrary(IEnumerable<PackManifest> packs)
{
    private readonly IReadOnlyList<string> _folders = [.. packs.Reverse().Select(p => p.Folder).OfType<string>()];
    private readonly ConcurrentDictionary<string, short[]?> _cache = new(StringComparer.Ordinal);

    public short[]? Get(string name) => _cache.GetOrAdd(name, Load);

    /// <summary>The pack recording for a sound, if any pack has one.</summary>
    public string? FileFor(string name)
    {
        if (name.Any(ch => !char.IsAsciiLetterOrDigit(ch) && ch != '-'))
        {
            return null;
        }

        return _folders.Select(f => Path.Combine(f, "sounds", name + ".wav")).FirstOrDefault(File.Exists);
    }

    private short[]? Load(string name)
    {
        if (FileFor(name) is { } file)
        {
            try
            {
                return WaveFile.Read(File.ReadAllBytes(file), SoundSynth.SampleRate);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // A recording that won't read falls back to the made one.
            }
        }

        return SoundSynth.Make(name);
    }
}

/// <summary>Reads uncompressed WAV files (8- or 16-bit PCM, any rate, mono or stereo).</summary>
public static class WaveFile
{
    public static short[] Read(byte[] data, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length < 12 || !Tag(data, 0, "RIFF") || !Tag(data, 8, "WAVE"))
        {
            throw new InvalidDataException("Not a WAV file.");
        }

        int channels = 0, rate = 0, bits = 0, format = 0;
        for (var at = 12; at + 8 <= data.Length;)
        {
            var size = BitConverter.ToInt32(data, at + 4);
            var body = at + 8;
            if (size < 0 || body + size > data.Length)
            {
                size = data.Length - body;
            }

            if (Tag(data, at, "fmt ") && size >= 16)
            {
                format = BitConverter.ToInt16(data, body);
                channels = BitConverter.ToInt16(data, body + 2);
                rate = BitConverter.ToInt32(data, body + 4);
                bits = BitConverter.ToInt16(data, body + 14);
            }
            else if (Tag(data, at, "data"))
            {
                if (format != 1 || channels is < 1 or > 2 || bits is not (8 or 16) || rate <= 0)
                {
                    throw new InvalidDataException("Only 8- or 16-bit PCM WAV files can be read.");
                }

                var bytes = bits / 8;
                var frames = size / (bytes * channels);
                var mono = new double[frames];
                for (var f = 0; f < frames; f++)
                {
                    double sum = 0;
                    for (var c = 0; c < channels; c++)
                    {
                        var i = body + (((f * channels) + c) * bytes);
                        sum += bits == 16 ? BitConverter.ToInt16(data, i) : (data[i] - 128) * 256;
                    }

                    mono[f] = sum / channels;
                }

                // Linear resampling is plenty for ambience and effects.
                var length = (int)((long)frames * sampleRate / rate);
                var output = new short[length];
                for (var i = 0; i < length; i++)
                {
                    var position = i * (double)rate / sampleRate;
                    var j = (int)position;
                    var t = position - j;
                    var a = mono[Math.Min(j, frames - 1)];
                    var b = mono[Math.Min(j + 1, frames - 1)];
                    output[i] = (short)Math.Clamp(a + ((b - a) * t), short.MinValue, short.MaxValue);
                }

                return output;
            }

            at = body + size + (size & 1);
        }

        throw new InvalidDataException("The WAV file has no sound in it.");
    }

    private static bool Tag(byte[] data, int at, string tag) =>
        at + 4 <= data.Length && data[at] == tag[0] && data[at + 1] == tag[1] && data[at + 2] == tag[2] && data[at + 3] == tag[3];
}
