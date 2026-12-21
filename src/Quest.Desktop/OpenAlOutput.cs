using Quest.App.Audio;
using Silk.NET.OpenAL;

namespace Quest.Desktop;

/// <summary>
/// Plays the mixer's stream through OpenAL (OpenAL Soft ships with the app): a few short buffers kept
/// queued on one source by a background thread. With no sound device it reports failure and the game
/// stays silent.
/// </summary>
public sealed unsafe class OpenAlOutput : IAudioOutput
{
    private const int BufferCount = 4;
    private const int BufferSamples = 2048;

    private ALContext? _alc;
    private AL? _al;
    private Device* _device;
    private Context* _context;
    private uint _source;
    private uint[] _buffers = [];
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
            if (_al is null)
            {
                _alc = ALContext.GetApi(true);
                _al = AL.GetApi(true);
                _device = _alc.OpenDevice(string.Empty);
                if (_device == null)
                {
                    return false;
                }

                _context = _alc.CreateContext(_device, null);
                _alc.MakeContextCurrent(_context);
                _source = _al.GenSource();
                _buffers = _al.GenBuffers(BufferCount);
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException or FileNotFoundException)
        {
            return false;
        }

        var al = _al!;
        var samples = new short[BufferSamples];
        foreach (var buffer in _buffers)
        {
            fill(samples);
            al.BufferData(buffer, BufferFormat.Mono16, samples, sampleRate);
        }

        al.SourceQueueBuffers(_source, _buffers);
        al.SourcePlay(_source);
        _running = true;
        _thread = new Thread(() => Pump(fill, sampleRate)) { IsBackground = true, Name = "Quest sound" };
        _thread.Start();
        return true;
    }

    private void Pump(Action<short[]> fill, int sampleRate)
    {
        var al = _al!;
        var samples = new short[BufferSamples];
        var done = new uint[1];
        while (_running)
        {
            al.GetSourceProperty(_source, GetSourceInteger.BuffersProcessed, out var processed);
            for (; processed > 0; processed--)
            {
                al.SourceUnqueueBuffers(_source, done);
                fill(samples);
                al.BufferData(done[0], BufferFormat.Mono16, samples, sampleRate);
                al.SourceQueueBuffers(_source, done);
            }

            al.GetSourceProperty(_source, GetSourceInteger.SourceState, out var state);
            if (state != (int)SourceState.Playing)
            {
                al.SourcePlay(_source);
            }

            Thread.Sleep(15);
        }
    }

    public void Close()
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        _thread?.Join();
        _al!.SourceStop(_source);
        _al.GetSourceProperty(_source, GetSourceInteger.BuffersQueued, out var queued);
        var drop = new uint[queued];
        if (queued > 0)
        {
            _al.SourceUnqueueBuffers(_source, drop);
        }
    }

    public void Dispose()
    {
        Close();
        if (_al is not null)
        {
            _al.DeleteSource(_source);
            _al.DeleteBuffers(_buffers);
            _alc!.MakeContextCurrent(null);
            _alc.DestroyContext(_context);
            _alc.CloseDevice(_device);
            _al.Dispose();
            _alc.Dispose();
            _al = null;
        }
    }
}
