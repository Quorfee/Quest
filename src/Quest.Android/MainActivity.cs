using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Avalonia.Android;

namespace Quest.Android;

/// <summary>
/// The one activity. The window resizes for the keyboard (and the view pads itself clear of it), the
/// game is suspended to a file whenever the activity pauses, and that file is dropped again when the
/// activity comes back with the game still in memory, so it only matters if Android ended the process.
/// </summary>
[Activity(
    Label = "Quest",
    Theme = "@android:style/Theme.Material.NoActionBar",
    MainLauncher = true,
    WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.UiMode | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden)]
public sealed class MainActivity : AvaloniaMainActivity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        App.DataFolder ??= FilesDir!.AbsolutePath;
        App.PacksFolder ??= PackAssets.CopyOut(this);
        App.Quit += OnQuit;
        base.OnCreate(savedInstanceState);
    }

    protected override void OnPause()
    {
        App.Model.Suspend();
        App.Model.PauseAudio();
        base.OnPause();
    }

    protected override void OnResume()
    {
        base.OnResume();
        App.Model.Unsuspend();
        App.Model.ResumeAudio();
    }

    protected override void OnDestroy()
    {
        App.Quit -= OnQuit;
        base.OnDestroy();
    }

    private void OnQuit(object? sender, EventArgs e) => FinishAndRemoveTask();
}
