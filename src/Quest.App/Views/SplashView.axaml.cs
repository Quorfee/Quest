using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;

namespace Quest.App.Views;

/// <summary>
/// The splash: Quest's mark on the page colour, covering the view while the world is built. It stays
/// at least long enough to be seen rather than flicker; a tap or a key drops it as soon as the game is ready.
/// </summary>
public sealed partial class SplashView : UserControl
{
    private static readonly TimeSpan ShortestShown = TimeSpan.FromMilliseconds(1200);

    private readonly TaskCompletionSource _skipped = new();

    public SplashView()
    {
        InitializeComponent();
        Focusable = true;
        ActualThemeVariantChanged += (_, _) => Ink();
        AttachedToVisualTree += (_, _) => Ink();
    }

    // The mark comes in both of the brand's inks: cream for the dark schemes, espresso for the light.
    // A view being taken out of its window is told its colours have changed to none at all.
    private void Ink()
    {
        if (ActualThemeVariant is not { } variant)
        {
            return;
        }

        var dark = variant == ThemeVariant.Dark || variant.InheritVariant == ThemeVariant.Dark;
        using var file = AssetLoader.Open(new Uri($"avares://Quest.App/Assets/lockup-{(dark ? "cream" : "espresso")}.png"));
        Mark.Source = new Bitmap(file);
    }

    /// <summary>Shows the splash until <paramref name="loading"/> is done, then takes it away.</summary>
    public async Task ShowWhile(Func<Task> loading, bool still)
    {
        ArgumentNullException.ThrowIfNull(loading);
        IsVisible = true;
        Lockup.Classes.Set("beating", !still);
        Focus();
        var shown = Task.Delay(ShortestShown);
        try
        {
            // Let the splash be drawn before anything heavy starts.
            await Task.Delay(30).ConfigureAwait(true);
            await loading().ConfigureAwait(true);
            await Task.WhenAny(shown, _skipped.Task).ConfigureAwait(true);
        }
        finally
        {
            Lockup.Classes.Remove("beating");
            IsVisible = false;
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        _skipped.TrySetResult();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        _skipped.TrySetResult();
    }
}
