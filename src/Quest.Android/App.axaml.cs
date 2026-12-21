using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Quest.App;
using Quest.App.Views;

namespace Quest.Android;

/// <summary>The phone app: one story view over the shared game model.</summary>
public sealed partial class App : Avalonia.Application
{
    /// <summary>The game, kept for the life of the process so pausing and resuming the activity keeps it.</summary>
    public static GameViewModel Model { get; } = new();

    /// <summary>Where the packs were copied out to and where saves go; set by the activity before the view is made.</summary>
    public static string? PacksFolder { get; set; }

    public static string? DataFolder { get; set; }

    /// <summary>Raised when the player quits, so the activity can finish.</summary>
    public static event EventHandler? Quit;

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

    private static MobileView CreateView()
    {
        if (Model.Game is null)
        {
            Model.Start(packsFolder: PacksFolder, dataFolder: DataFolder);
            Model.UseAudio(new AudioTrackOutput());
        }

        var view = new MobileView { DataContext = Model };
        view.Quit += (_, _) => Quit?.Invoke(null, EventArgs.Empty);
        return view;
    }
}
