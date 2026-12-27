using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Quest.App.Views;

/// <summary>The reading options, shown in a flyout by every front end.</summary>
public sealed partial class ReadingPanel : UserControl
{
    public ReadingPanel()
    {
        InitializeComponent();
    }

    private GameViewModel? Model => DataContext as GameViewModel;

    private void OnBigger(object? sender, RoutedEventArgs e) => Model?.Bigger();

    private void OnSmaller(object? sender, RoutedEventArgs e) => Model?.Smaller();
}
