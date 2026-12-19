using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace Quest.Desktop;

public sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? [];
            var debug = args.Contains("--debug", StringComparer.Ordinal);
            desktop.MainWindow = args.Contains("--touch", StringComparer.Ordinal) ? new TouchWindow(debug) : new MainWindow();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
