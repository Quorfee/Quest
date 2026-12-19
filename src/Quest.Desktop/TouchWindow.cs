using Avalonia.Controls;
using Quest.App;
using Quest.App.Views;

namespace Quest.Desktop;

/// <summary>
/// The phone layout in a phone-sized window (<c>--touch</c>), for trying the chips and topic tiles
/// without a device. Resize it to try other screen sizes and orientations.
/// </summary>
public sealed class TouchWindow : Window
{
    private readonly GameViewModel _model = new();

    public TouchWindow(bool debug)
    {
        Width = 412;
        Height = 860;
        MinWidth = 320;
        MinHeight = 480;
        var view = new MobileView { DataContext = _model };
        view.Quit += (_, _) => Close();
        Content = view;
        Opened += (_, _) =>
        {
            _model.Start(debug: debug);
            Title = _model.Title;
        };
    }
}
