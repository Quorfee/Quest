using Avalonia.Controls;
using Avalonia.Input;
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
        _model.Story.CollectionChanged += (_, _) => Dispatcher.UIThread.Post(() => StoryScroller.ScrollToEnd(), DispatcherPriority.Background);
        Opened += (_, _) =>
        {
            var args = Environment.GetCommandLineArgs();
            _model.Start(debug: args.Contains("--debug", StringComparer.Ordinal), noMainQuest: args.Contains("--no-quest", StringComparer.Ordinal));
            CommandBox.Focus();
        };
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
