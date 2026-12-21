namespace Quest.App.Audio;

/// <summary>
/// Somewhere to play sound: OpenAL on the desktop, AudioTrack on Android. It pulls 16-bit mono samples
/// from the fill callback given to <see cref="Open"/>, on its own thread, for as long as it runs. One that can't open a sound
/// device says so by returning false, and the game carries on silent.
/// </summary>
public interface IAudioOutput : IDisposable
{
    bool Open(Action<short[]> fill, int sampleRate);

    void Close();
}
