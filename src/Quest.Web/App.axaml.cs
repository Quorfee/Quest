using System.ComponentModel;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Quest.App;
using Quest.App.Views;

namespace Quest.Web;

/// <summary>
/// The game in a browser tab: the touch layout over the shared model. The game lives in memory, so it
/// is kept a moment after each turn, ready for the tab to be closed or reloaded at any time.
/// </summary>
public sealed partial class App : Application
{
    public const string PacksFolder = "/packs";

    private static readonly TimeSpan KeepAfter = TimeSpan.FromSeconds(1.5);

    private readonly GameViewModel _model = new() { DeviceReducesMotion = Page.ReducesMotion() };
    private DispatcherTimer? _keep;
    private bool _ended;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is ISingleViewApplicationLifetime single)
        {
            _model.LoadSettings(BrowserFiles.Root);
            var view = new MobileView { SaveFiles = new PageFiles(), DataContext = _model };
            view.AttachedToVisualTree += Open;
            view.Quit += (_, _) =>
            {
                _ended = true;
                Keep();
                Page.Ended();
            };
            Appearance.Follow(this, view, _model);
            single.MainView = view;

            async void Open(object? sender, VisualTreeAttachmentEventArgs e)
            {
                view.AttachedToVisualTree -= Open;
                _model.PropertyChanged += OnModelChanged;
                _keep = new DispatcherTimer(KeepAfter, DispatcherPriority.Background, (_, _) => Keep()) { IsEnabled = false };
                Page.Hidden += Keep;
                _model.UseAudio(new WebAudioOutput());
                Page.Ready();
                await view.ShowSplashWhile(() => _model.StartAsync(packsFolder: PacksFolder, dataFolder: BrowserFiles.Root));
            }
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(GameViewModel.Latest))
        {
            Page.Announce(_model.Latest);
        }

        // Any change may be a turn or a setting; both are kept once things go quiet.
        _keep?.Stop();
        _keep?.Start();
    }

    private void Keep()
    {
        _keep?.Stop();
        if (_ended || _model.IsOver)
        {
            // Or the next visit would go back to before the end.
            _model.Unsuspend();
        }
        else
        {
            _model.Suspend();
        }

        BrowserFiles.Keep();
    }
}
