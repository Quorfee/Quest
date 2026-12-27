using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Quest.Engine.Parsing;
using Quest.Engine.Pictures;
using Quest.Engine.Runtime;

namespace Quest.App.Views;

/// <summary>
/// The optional 3D view: the block world seen from the player's eyes, drawn by <see cref="VoxelView"/>
/// at a chunky resolution and scaled up. It redraws when a turn is played or the view is turned;
/// dragging turns and tilts it, and it faces the way the player last went.
/// </summary>
public sealed class WorldView : Control, IDisposable
{
    public static readonly StyledProperty<GameSession?> GameProperty =
        AvaloniaProperty.Register<WorldView, GameSession?>(nameof(Game));

    public static readonly StyledProperty<double> YawProperty =
        AvaloniaProperty.Register<WorldView, double>(nameof(Yaw), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    /// <summary>Changes every turn, so the view redraws.</summary>
    public static readonly StyledProperty<int> TurnProperty =
        AvaloniaProperty.Register<WorldView, int>(nameof(Turn));

    /// <summary>Screen pixels per drawn pixel: bigger is chunkier and quicker.</summary>
    public const int PixelSize = 3;

    private double _pitch = -0.08;
    private Point? _dragFrom;
    private WriteableBitmap? _frame;

    static WorldView()
    {
        AffectsRender<WorldView>(GameProperty, YawProperty, TurnProperty);
    }

    public WorldView()
    {
        ClipToBounds = true;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
    }

    public GameSession? Game
    {
        get => GetValue(GameProperty);
        set => SetValue(GameProperty, value);
    }

    public double Yaw
    {
        get => GetValue(YawProperty);
        set => SetValue(YawProperty, value);
    }

    public int Turn
    {
        get => GetValue(TurnProperty);
        set => SetValue(TurnProperty, value);
    }

    public void Dispose()
    {
        _frame?.Dispose();
        _frame = null;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Dispose();
    }

    protected override AutomationPeer OnCreateAutomationPeer() =>
        new PictureAutomationPeer(this, () => $"3D view of where you are, facing {Directions.FromOffset((int)Math.Round(Math.Sin(Yaw) * 100), (int)Math.Round(Math.Cos(Yaw) * 100)).Name()}.");

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.FillRectangle(Brushes.Black, new Rect(Bounds.Size));
        if (Game is not { } game || Bounds.Width < PixelSize || Bounds.Height < PixelSize)
        {
            return;
        }

        var width = Math.Min(320, (int)(Bounds.Width / PixelSize));
        var height = Math.Max(1, (int)(width * Bounds.Height / Bounds.Width));
        var raster = VoxelView.Render(game, VoxelView.CameraFor(game, Yaw, _pitch), width, height);
        if (_frame is null || _frame.PixelSize.Width != width || _frame.PixelSize.Height != height)
        {
            _frame?.Dispose();
            _frame = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        }

        using (var buffer = _frame.Lock())
        {
            var row = new int[width];
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    row[x] = unchecked((int)0xFF000000) | raster[x, y];
                }

                System.Runtime.InteropServices.Marshal.Copy(row, 0, buffer.Address + (y * buffer.RowBytes), width);
            }
        }

        context.DrawImage(_frame, new Rect(0, 0, width, height), new Rect(Bounds.Size));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerPressed(e);
        _dragFrom = e.GetPosition(this);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerMoved(e);
        if (_dragFrom is not { } from)
        {
            return;
        }

        var at = e.GetPosition(this);
        Yaw += (at.X - from.X) / Math.Max(1, Bounds.Width) * 2.5;
        _pitch = Math.Clamp(_pitch - ((at.Y - from.Y) / Math.Max(1, Bounds.Height) * 1.5), -1.2, 1.2);
        _dragFrom = at;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerReleased(e);
        _dragFrom = null;
        e.Pointer.Capture(null);
    }
}
