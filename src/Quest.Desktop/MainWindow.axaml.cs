using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Quest.App;
using Quest.App.Views;

namespace Quest.Desktop;

/// <summary>
/// The story above, a plain input line below. Enter plays the line, Up and Down recall earlier
/// commands, and the story scrolls to keep the newest text in view.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly GameViewModel _model = new() { DeviceReducesMotion = DeviceMotion.IsReduced };

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _model;
        _model.Files = new StorageFiles(this);
        _model.Curtain = async load =>
        {
            await Splash.ShowWhile(load, _model.ReduceMotion);
            CommandBox.Focus();
        };
        Appearance.Follow(Application.Current!, this, _model);
        CommandBox.KeyDown += OnCommandKey;
        KeyDown += (_, e) =>
        {
            var control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            switch (e.Key)
            {
                case Key.M when control:
                    _model.ToggleMap();
                    break;
                case Key.OemPlus or Key.Add when control:
                    _model.Bigger();
                    break;
                case Key.OemMinus or Key.Subtract when control:
                    _model.Smaller();
                    break;
                case Key.Escape:
                    // From anywhere in the window, back to where commands are typed.
                    CommandBox.Focus();
                    break;
                default:
                    return;
            }

            e.Handled = true;
        };
        _model.Story.CollectionChanged += (_, _) => Dispatcher.UIThread.Post(() => StoryScroller.ScrollToEnd(), DispatcherPriority.Background);
        // Sound plays through OpenAL for as long as the window is open.
        var audio = new OpenAlOutput();
        Closed += (_, _) => audio.Dispose();
        // Closing the window isn't quitting: the game is there next time. Typing QUIT ends it.
        Closing += (_, _) => _model.Suspend();
        Opened += async (_, _) =>
        {
            var args = Environment.GetCommandLineArgs();
            _model.LoadSettings();
            await Splash.ShowWhile(() => _model.StartAsync(debug: args.Contains("--debug", StringComparer.Ordinal), noMainQuest: args.Contains("--no-quest", StringComparer.Ordinal)), _model.ReduceMotion);
            _model.UseAudio(audio);
            CommandBox.Focus();
        };
    }

    private void OnTurnLeft(object? sender, RoutedEventArgs e) => _model.TurnView(-1);

    private void OnTurnRight(object? sender, RoutedEventArgs e) => _model.TurnView(1);

    private void OnMapScale(object? sender, RoutedEventArgs e) => _model.SwitchMapScale();

    private void OnCloseMap(object? sender, RoutedEventArgs e)
    {
        _model.ShowMap = false;
        CommandBox.Focus();
    }

    private void OnCommandKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                if (!_model.Submit())
                {
                    Close();
                }

                e.Handled = true;
                break;
            case Key.Up:
                _model.Recall(-1);
                CommandBox.CaretIndex = _model.Input.Length;
                e.Handled = true;
                break;
            case Key.Down:
                _model.Recall(1);
                CommandBox.CaretIndex = _model.Input.Length;
                e.Handled = true;
                break;
        }
    }
}
