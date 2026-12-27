using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Quest.App;
using Quest.App.Views;

namespace Quest.Android;

/// <summary>The phone app: one story view over the shared game model.</summary>
public sealed partial class App : Avalonia.Application
{
    private static bool _opened;

    /// <summary>The game, kept for the life of the process so pausing and resuming the activity keeps it.</summary>
    public static GameViewModel Model { get; } = new() { DeviceReducesMotion = AnimationsAreOff() };

    /// <summary>Where the packs were copied out to and where saves go; set by the activity before the view is made.</summary>
    public static string? PacksFolder { get; set; }

    public static string? DataFolder { get; set; }

    /// <summary>Raised when the player quits, so the activity can finish.</summary>
    public static event EventHandler? Quit;

    /// <summary>Raised once a view is in its window.</summary>
    public static event EventHandler? Shown;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IActivityApplicationLifetime activity)
        {
            activity.MainViewFactory = CreateView;
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime single)
        {
            single.MainView = CreateView();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private MobileView CreateView()
    {
        var view = new MobileView { DataContext = Model };
        view.AttachedToVisualTree += (_, _) => Shown?.Invoke(null, EventArgs.Empty);
        view.Quit += (_, _) => Quit?.Invoke(null, EventArgs.Empty);
        if (Model.Game is null)
        {
            Model.LoadSettings(DataFolder);
            Model.FollowDeviceTextScale(global::Android.App.Application.Context.Resources?.Configuration?.FontScale ?? 1);
            view.AttachedToVisualTree += OpenOnce;
        }

        Appearance.Follow(this, view, Model);
        return view;

        // Builds the island behind the splash. If Android makes a second view meanwhile, both wait for one game.
        async void OpenOnce(object? sender, VisualTreeAttachmentEventArgs e)
        {
            view.AttachedToVisualTree -= OpenOnce;
            var first = !_opened;
            _opened = true;
            if (first)
            {
                Model.UseAudio(new AudioTrackOutput());
            }

            await view.ShowSplashWhile(() => Model.StartAsync(packsFolder: PacksFolder, dataFolder: DataFolder));
        }
    }

    /// <summary>"Remove animations" in Android's accessibility settings turns the animator scale down to nothing.</summary>
    private static bool AnimationsAreOff() =>
        global::Android.Provider.Settings.Global.GetFloat(
            global::Android.App.Application.Context.ContentResolver, global::Android.Provider.Settings.Global.AnimatorDurationScale, 1f) == 0f;
}
