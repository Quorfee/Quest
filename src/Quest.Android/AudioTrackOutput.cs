using Android.Media;
using Quest.App.Audio;

namespace Quest.Android;

/// <summary>Plays the mixer's stream through an Android AudioTrack, written from a background thread.</summary>
public sealed class AudioTrackOutput : IAudioOutput
{
    private AudioTrack? _track;
    private Thread? _thread;
    private volatile bool _running;

    public bool Open(Action<short[]> fill, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(fill);
        if (_running)
        {
            return true;
        }

        try
        {
            var minimum = AudioTrack.GetMinBufferSize(sampleRate, ChannelOut.Mono, Encoding.Pcm16bit);
            _track = new AudioTrack.Builder()
                .SetAudioAttributes(new AudioAttributes.Builder()
                    .SetUsage(AudioUsageKind.Game)!
                    .SetContentType(AudioContentType.Sonification)!
                    .Build()!)
                .SetAudioFormat(new AudioFormat.Builder()
                    .SetEncoding(Encoding.Pcm16bit)!
                    .SetSampleRate(sampleRate)!
                    .SetChannelMask(ChannelOut.Mono)!
                    .Build()!)
                .SetBufferSizeInBytes(Math.Max(minimum, 4096) * 2)
                .SetTransferMode(AudioTrackMode.Stream)
                .Build();
            _track.Play();
        }
        catch (Java.Lang.Exception)
        {
            _track = null;
            return false;
        }

        _running = true;
        var track = _track;
        _thread = new Thread(() =>
        {
            var samples = new short[1024];
            while (_running)
            {
                fill(samples);
                track.Write(samples, 0, samples.Length);
            }
        })
        { IsBackground = true, Name = "Quest sound" };
        _thread.Start();
        return true;
    }

    public void Close()
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        _thread?.Join();
        _track?.Stop();
        _track?.Release();
        _track = null;
    }

    public void Dispose() => Close();
}
