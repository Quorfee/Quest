using Avalonia;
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
    private readonly GameViewModel _model = new() { DeviceReducesMotion = DeviceMotion.IsReduced };

    public TouchWindow(bool debug)
    {
        Width = 412;
        Height = 860;
        MinWidth = 320;
        MinHeight = 480;
        var view = new MobileView { DataContext = _model };
        Appearance.Follow(Application.Current!, this, _model);
        view.Quit += (_, _) => Close();
        Content = view;
        Opened += async (_, _) =>
        {
            _model.LoadSettings();
            await view.ShowSplashWhile(() => _model.StartAsync(debug: debug));
            Title = _model.Title;
        };
    }
}
