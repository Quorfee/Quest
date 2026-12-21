using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Quest.App;

namespace Quest.Desktop;

/// <summary>
/// The story above, a plain input line below. Enter plays the line, Up and Down recall earlier
/// commands, and the story scrolls to keep the newest text in view.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly GameViewModel _model = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _model;
        CommandBox.KeyDown += OnCommandKey;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.M && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                _model.ToggleMap();
                e.Handled = true;
            }
        };
        _model.Story.CollectionChanged += (_, _) => Dispatcher.UIThread.Post(() => StoryScroller.ScrollToEnd(), DispatcherPriority.Background);
        // Sound plays through OpenAL for as long as the window is open.
        var audio = new OpenAlOutput();
        Closed += (_, _) => audio.Dispose();
        Opened += (_, _) =>
        {
            var args = Environment.GetCommandLineArgs();
            _model.Start(debug: args.Contains("--debug", StringComparer.Ordinal), noMainQuest: args.Contains("--no-quest", StringComparer.Ordinal));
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
