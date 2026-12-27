using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Quest.Engine.Pictures;

namespace Quest.App.Views;

/// <summary>
/// The picture of where the player is: the pack's own picture if it has one, otherwise the painted
/// scene, scaled up with hard pixel edges like an 8-bit screen. Keeps its aspect and centres itself.
/// </summary>
public sealed class SceneView : Control
{
    public static readonly StyledProperty<Scene?> SceneProperty =
        AvaloniaProperty.Register<SceneView, Scene?>(nameof(Scene));

    /// <summary>What fills the room either side of the picture; the theme sets it.</summary>
    public static readonly StyledProperty<IBrush> SurroundProperty =
        AvaloniaProperty.Register<SceneView, IBrush>(nameof(Surround), Brushes.Black);

    private Bitmap? _bitmap;
    private Scene? _painted;

    static SceneView()
    {
        AffectsRender<SceneView>(SceneProperty, SurroundProperty);
    }

    public SceneView()
    {
        ClipToBounds = true;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
    }

    public Scene? Scene
    {
        get => GetValue(SceneProperty);
        set => SetValue(SceneProperty, value);
    }

    public IBrush Surround
    {
        get => GetValue(SurroundProperty);
        set => SetValue(SurroundProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() =>
        new PictureAutomationPeer(this, () => Scene is { } scene ? SceneText.Describe(scene) : "Picture of this place.");

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == SceneProperty)
        {
            (ControlAutomationPeer.FromElement(this) as PictureAutomationPeer)?.Changed();
        }
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.FillRectangle(Surround, new Rect(Bounds.Size));
        if (Scene is not { } scene)
        {
            return;
        }

        if (!ReferenceEquals(scene, _painted))
        {
            _bitmap?.Dispose();
            _bitmap = Load(scene);
            _painted = scene;
        }

        var size = _bitmap!.Size;
        var scale = Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height);
        var target = new Rect(
            (Bounds.Width - (size.Width * scale)) / 2,
            (Bounds.Height - (size.Height * scale)) / 2,
            size.Width * scale,
            size.Height * scale);
        context.DrawImage(_bitmap, new Rect(size), target);
    }

    /// <summary>The pack's picture, or the painted scene if there's none or it won't load.</summary>
    public static Bitmap Load(Scene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (scene.Picture is { } path)
        {
            try
            {
                return new Bitmap(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // Fall back to painting it.
            }
        }

        return Paint(ScenePainter.Paint(scene));
    }

    private static WriteableBitmap Paint(PictureRaster raster)
    {
        var bitmap = new WriteableBitmap(new PixelSize(raster.Width, raster.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var buffer = bitmap.Lock();
        var row = new int[raster.Width];
        for (var y = 0; y < raster.Height; y++)
        {
            for (var x = 0; x < raster.Width; x++)
            {
                row[x] = unchecked((int)0xFF000000) | raster[x, y];
            }

            System.Runtime.InteropServices.Marshal.Copy(row, 0, buffer.Address + (y * buffer.RowBytes), raster.Width);
        }

        return bitmap;
    }
}
