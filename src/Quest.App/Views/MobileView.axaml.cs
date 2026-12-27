using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Quest.Engine.Runtime;

namespace Quest.App.Views;

/// <summary>
/// The touch layout: status, story, chips and an input line. It keeps itself clear of the system bars
/// and the on-screen keyboard, and scrolls the story to its end whenever it is resized, so opening the
/// keyboard never hides the latest text.
/// </summary>
public sealed partial class MobileView : UserControl
{
    private IInputPane? _inputPane;

    public MobileView()
    {
        InitializeComponent();
        CommandBox.KeyDown += OnCommandKey;
        StoryScroller.SizeChanged += (_, _) => ScrollToEnd();
    }

    /// <summary>Raised when the player quits, so the host can close the app.</summary>
    public event EventHandler? Quit;

    /// <summary>Covers the view with the splash until <paramref name="loading"/> is done.</summary>
    public Task ShowSplashWhile(Func<Task> loading) => Splash.ShowWhile(loading, Model?.ReduceMotion ?? false);

    /// <summary>How saved games leave and arrive, where the system's own dialogs won't do. Set it before the model.</summary>
    public ISaveFiles? SaveFiles { get; init; }

    private GameViewModel? Model => DataContext as GameViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Model is { } model)
        {
            model.Files = SaveFiles ?? new StorageFiles(this);
            model.Curtain = ShowSplashWhile;
            model.Story.CollectionChanged += (_, _) => ScrollToEnd();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        var top = TopLevel.GetTopLevel(this);
        _inputPane = top?.InputPane;
        if (_inputPane is not null)
        {
            _inputPane.StateChanged += OnInputPaneChanged;
        }

        if (top?.InsetsManager is { } insets)
        {
            insets.DisplayEdgeToEdgePreference = true;
        }

        Pad();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_inputPane is not null)
        {
            _inputPane.StateChanged -= OnInputPaneChanged;
        }

        base.OnDetachedFromVisualTree(e);
    }

    private void OnInputPaneChanged(object? sender, InputPaneStateEventArgs e) => Pad();

    /// <summary>
    /// Lifts the view clear of the keyboard when it is up. Avalonia already pads the page by the system
    /// bars (TopLevel.AutoSafeAreaPadding), and the keyboard's height is measured from above the bottom one.
    /// </summary>
    private void Pad()
    {
        var keyboard = _inputPane is { State: InputPaneState.Open } pane ? pane.OccludedRect.Height : 0;
        Root.Margin = new Thickness(0, 0, 0, keyboard);
        ScrollToEnd();
    }

    private void ScrollToEnd() => Dispatcher.UIThread.Post(() => StoryScroller.ScrollToEnd(), DispatcherPriority.Background);

    private void OnCommandKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Send();
            e.Handled = true;
        }
    }

    private void Send()
    {
        if (Model?.Submit() == false)
        {
            Quit?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnSend(object? sender, RoutedEventArgs e) => Send();

    private void OnChip(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: Chip chip } button)
        {
            var focused = button.IsFocused;
            if (Model?.Tap(chip) == false)
            {
                Quit?.Invoke(this, EventArgs.Empty);
            }
            else if (focused)
            {
                FocusChips();
            }
        }
    }

    private void OnBack(object? sender, RoutedEventArgs e)
    {
        Model?.Back();
        FocusChips();
    }

    /// <summary>
    /// The chip just used has gone, and focus with it. Put it on what replaced the chips, so a keyboard
    /// or screen reader carries on from there instead of from the top of the page.
    /// </summary>
    private void FocusChips() => Dispatcher.UIThread.Post(() =>
    {
        if (Model?.CanGoBack == true)
        {
            BackChip.Focus();
        }
        else
        {
            ChipList.ContainerFromIndex(0)?.GetVisualDescendants().OfType<Button>().FirstOrDefault()?.Focus();
        }
    }, DispatcherPriority.Background);

    private void OnEarlier(object? sender, RoutedEventArgs e) => Recall(-1);

    private void OnLater(object? sender, RoutedEventArgs e) => Recall(1);

    private void Recall(int step)
    {
        Model?.Recall(step);
        CommandBox.CaretIndex = Model?.Input.Length ?? 0;
    }

    private void OnMapScale(object? sender, RoutedEventArgs e) => Model?.SwitchMapScale();
}
