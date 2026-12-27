using System.ComponentModel;
using Android.App;
using Android.Content.PM;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Avalonia.Android;
using Quest.App;

namespace Quest.Android;

/// <summary>
/// The one activity. The window resizes for the keyboard (and the view pads itself clear of it), the
/// game is suspended to a file whenever the activity pauses, and that file is dropped again when the
/// activity comes back with the game still in memory, so it only matters if Android ended the process.
/// </summary>
[Activity(
    Label = "Quest",
    Theme = "@style/QuestTheme",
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
        App.Shown += OnShown;
        App.Model.PropertyChanged += OnModelChanged;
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
        App.Shown -= OnShown;
        App.Model.PropertyChanged -= OnModelChanged;
        base.OnDestroy();
    }

    private void OnQuit(object? sender, EventArgs e) => FinishAndRemoveTask();

    /// <summary>
    /// The page's colour runs on under the status and navigation bars. Avalonia asks for see-through bars
    /// in a way that Android before 15 answers with a grey wash, so ask for clear ones. Android 8 is the
    /// first that can draw dark buttons on a light navigation bar.
    /// </summary>
    private void OnShown(object? sender, EventArgs e)
    {
        if (Window is not { } window || !OperatingSystem.IsAndroidVersionAtLeast(26) || OperatingSystem.IsAndroidVersionAtLeast(35))
        {
            return;
        }

        window.ClearFlags(WindowManagerFlags.TranslucentStatus | WindowManagerFlags.TranslucentNavigation);
        window.AddFlags(WindowManagerFlags.DrawsSystemBarBackgrounds);
        window.SetStatusBarColor(Color.Transparent);
        window.SetNavigationBarColor(Color.Transparent);
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
            window.NavigationBarContrastEnforced = false;
        }
    }

    /// <summary>TalkBack speaks each reply as it arrives; without it running this does nothing.</summary>
    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GameViewModel.Latest))
        {
            // Android 16 would rather have live regions, which Avalonia's Android views don't offer yet.
#pragma warning disable CA1422, CS0618
            Window?.DecorView.AnnounceForAccessibility(App.Model.Latest);
#pragma warning restore CA1422, CS0618
        }
    }
}
