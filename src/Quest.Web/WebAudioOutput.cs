using System.Runtime.InteropServices.JavaScript;
using Avalonia.Threading;
using Quest.App.Audio;

namespace Quest.Web;

/// <summary>
/// Plays the mixer's stream through Web Audio. A browser page has one thread, so a timer tops up what
/// is queued to play. Browsers keep a page silent until the first tap or key; quest.js waits for it.
/// </summary>
internal sealed partial class WebAudioOutput : IAudioOutput
{
    private const double Ahead = 0.35;

    private readonly short[] _samples = new short[2048];
    private readonly byte[] _bytes = new byte[4096];
    private DispatcherTimer? _timer;

    public bool Open(Action<short[]> fill, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(fill);
        if (_timer is not null)
        {
            return true;
        }

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(60), DispatcherPriority.Normal, (_, _) =>
        {
            // Nothing is queued, and so nothing is mixed, until the page is allowed to play.
            for (var queued = Queued(); queued >= 0 && queued < Ahead; queued = Queued())
            {
                fill(_samples);
                Buffer.BlockCopy(_samples, 0, _bytes, 0, _bytes.Length);
                Queue(_bytes, sampleRate);
            }
        });
        _timer.Start();
        return true;
    }

    public void Close()
    {
        _timer?.Stop();
        _timer = null;
    }

    public void Dispose() => Close();

    /// <summary>Seconds of sound waiting to play, or -1 while the page may not play any.</summary>
    [JSImport("queuedSound", "quest")]
    private static partial double Queued();

    [JSImport("queueSound", "quest")]
    private static partial void Queue(byte[] samples, int sampleRate);
}
