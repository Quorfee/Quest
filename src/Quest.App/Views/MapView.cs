using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using Quest.Engine.Mapping;
using Quest.Engine.Parsing;
using Quest.Engine.World;

namespace Quest.App.Views;

/// <summary>
/// Draws a <see cref="GameMap"/> with shapes: the local map as named boxes joined by lines, the island
/// as coloured terrain with settlements marked. It scales the map to fit, so it works as a desktop side
/// panel and as a phone overlay alike.
/// </summary>
public sealed class MapView : Control
{
    public static readonly StyledProperty<GameMap?> MapProperty =
        AvaloniaProperty.Register<MapView, GameMap?>(nameof(Map));

    // Set by the theme, so the map is drawn in the same ink and paper as the story.
    public static readonly StyledProperty<IBrush> PaperProperty =
        AvaloniaProperty.Register<MapView, IBrush>(nameof(Paper), Brushes.White);

    public static readonly StyledProperty<IBrush> InkProperty =
        AvaloniaProperty.Register<MapView, IBrush>(nameof(Ink), Brushes.Black);

    public static readonly StyledProperty<IBrush> QuietInkProperty =
        AvaloniaProperty.Register<MapView, IBrush>(nameof(QuietInk), Brushes.Black);

    public static readonly StyledProperty<IBrush> PanelProperty =
        AvaloniaProperty.Register<MapView, IBrush>(nameof(Panel), Brushes.White);

    public static readonly StyledProperty<FontFamily> StoryFontProperty =
        AvaloniaProperty.Register<MapView, FontFamily>(nameof(StoryFont), FontFamily.Default);

    static MapView()
    {
        AffectsRender<MapView>(MapProperty, PaperProperty, InkProperty, QuietInkProperty, PanelProperty, StoryFontProperty);
    }

    public MapView()
    {
        ClipToBounds = true;
    }

    public GameMap? Map
    {
        get => GetValue(MapProperty);
        set => SetValue(MapProperty, value);
    }

    public IBrush Paper
    {
        get => GetValue(PaperProperty);
        set => SetValue(PaperProperty, value);
    }

    public IBrush Ink
    {
        get => GetValue(InkProperty);
        set => SetValue(InkProperty, value);
    }

    public IBrush QuietInk
    {
        get => GetValue(QuietInkProperty);
        set => SetValue(QuietInkProperty, value);
    }

    public IBrush Panel
    {
        get => GetValue(PanelProperty);
        set => SetValue(PanelProperty, value);
    }

    public FontFamily StoryFont
    {
        get => GetValue(StoryFontProperty);
        set => SetValue(StoryFontProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() =>
        new PictureAutomationPeer(this, () => Map is { } map ? "Map. " + MapText.Describe(map) : "Map.");

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == MapProperty)
        {
            (ControlAutomationPeer.FromElement(this) as PictureAutomationPeer)?.Changed();
        }
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.FillRectangle(Paper, new Rect(Bounds.Size));
        if (Map is not { } map)
        {
            return;
        }

        if (map.Scale == MapScale.Overland && map.Overland is { } overland)
        {
            DrawOverland(context, overland);
        }
        else if (map.Local is { } local)
        {
            DrawLocal(context, local);
        }
    }

    // ---- The local map ----------------------------------------------------------------------------

    private void DrawLocal(DrawingContext context, LocalMap map)
    {
        const double BoxW = 120, BoxH = 54, Gap = 36;
        int minX = map.Rooms.Min(r => r.X), maxX = map.Rooms.Max(r => r.X);
        int minY = map.Rooms.Min(r => r.Y), maxY = map.Rooms.Max(r => r.Y);
        var width = ((maxX - minX + 1) * (BoxW + Gap)) + Gap;
        var height = ((maxY - minY + 1) * (BoxH + Gap)) + Gap;
        var scale = Math.Min(1.4, Math.Min(Bounds.Width / width, Bounds.Height / height));
        var offset = new Point((Bounds.Width - (width * scale)) / 2, (Bounds.Height - (height * scale)) / 2);

        Point Centre(MapRoom r) => new(
            offset.X + ((Gap + ((r.X - minX) * (BoxW + Gap)) + (BoxW / 2)) * scale),
            offset.Y + ((Gap + ((maxY - r.Y) * (BoxH + Gap)) + (BoxH / 2)) * scale));

        Point Edge(MapRoom r, Direction d)
        {
            var (dx, dy, _) = d.Step();
            var c = Centre(r);
            return new Point(c.X + (dx * BoxW / 2 * scale), c.Y - (dy * BoxH / 2 * scale));
        }

        var line = new Pen(Ink, 2);
        foreach (var link in map.Links)
        {
            if (map.Find(link.From) is { } a && map.Find(link.To) is { } b)
            {
                context.DrawLine(line, Edge(a, link.Direction), Edge(b, link.Direction.Opposite()));
            }
        }

        foreach (var room in map.Rooms.Where(r => r.Visited))
        {
            foreach (var d in room.Stubs)
            {
                var (dx, dy, _) = d.Step();
                var from = Edge(room, d);
                context.DrawLine(line, from, new Point(from.X + (dx * Gap * 0.4 * scale), from.Y - (dy * Gap * 0.4 * scale)));
            }
        }

        foreach (var room in map.Rooms)
        {
            var c = Centre(room);
            var rect = new Rect(c.X - (BoxW / 2 * scale), c.Y - (BoxH / 2 * scale), BoxW * scale, BoxH * scale);
            // Here is filled in, places you've been are outlined, and places only heard of are dashed.
            var outline = new Pen(room.Visited ? Ink : QuietInk, 1.5, room.Visited ? null : new DashStyle([3, 3], 0));
            context.DrawRectangle(room.Here ? Ink : room.Visited ? Panel : null, outline, rect, 8 * scale, 8 * scale);
            var text = Text(room.Label, 13 * scale, room.Here ? Paper : room.Visited ? Ink : QuietInk, (BoxW - 10) * scale);
            text.MaxLineCount = 2;
            text.TextAlignment = TextAlignment.Center;
            context.DrawText(text, new Point(rect.X + (5 * scale), c.Y - (text.Height / 2)));
            if (room.Up || room.Down)
            {
                var arrows = Text((room.Up ? "↑" : string.Empty) + (room.Down ? "↓" : string.Empty), 12 * scale, room.Here ? Paper : QuietInk);
                context.DrawText(arrows, new Point(rect.Right - arrows.Width - (4 * scale), rect.Y + (2 * scale)));
            }
        }
    }

    // ---- The island -------------------------------------------------------------------------------

    private static readonly Dictionary<MapTerrain, IBrush> Terrain = new()
    {
        [MapTerrain.Sea] = Brush("#1D3B57"),
        [MapTerrain.Lake] = Brush("#2C5D80"),
        [MapTerrain.Coast] = Brush("#BDAE7E"),
        [MapTerrain.Grass] = Brush("#6E9A4E"),
        [MapTerrain.Forest] = Brush("#2F5E2E"),
        [MapTerrain.Heath] = Brush("#8C7A5A"),
        [MapTerrain.Moor] = Brush("#7A6A7E"),
        [MapTerrain.Marsh] = Brush("#55705F"),
        [MapTerrain.Hills] = Brush("#9C8B55"),
        [MapTerrain.Mountains] = Brush("#C9C6C0"),
        [MapTerrain.River] = Brush("#3E7BA8"),
        [MapTerrain.Road] = Brush("#C8A15A"),
        [MapTerrain.Bridge] = Brush("#E0C080"),
        [MapTerrain.Ford] = Brush("#7FA6C0"),
        [MapTerrain.Ferry] = Brush("#E0C080"),
    };

    private void DrawOverland(DrawingContext context, OverlandMap map)
    {
        var (minX, minY, maxX, maxY) = map.KnownBounds();
        // Some room round what's known, so a little explored island isn't blown up to fill the view.
        var span = Math.Max(Math.Max(maxX - minX, maxY - minY) + 1, 24);
        var midX = (minX + maxX) / 2.0;
        var midY = (minY + maxY) / 2.0;
        var cell = (Math.Min(Bounds.Width, Bounds.Height) - 24) / span;
        Point At(double x, double y) => new(
            (Bounds.Width / 2) + ((x - midX) * cell),
            (Bounds.Height / 2) - ((y - midY) * cell));

        for (var y = 0; y < map.Size; y++)
        {
            for (var x = 0; x < map.Size; x++)
            {
                if (Terrain.TryGetValue(map.At(x, y), out var brush))
                {
                    var p = At(x - 0.5, y + 0.5);
                    context.FillRectangle(brush, new Rect(p.X, p.Y, cell + 0.5, cell + 0.5));
                }
            }
        }

        // Names beside their settlements: to the right, else the left, else below, never over another.
        var taken = new List<Rect>();
        foreach (var s in map.Settlements.OrderByDescending(s => s.Kind))
        {
            var p = At(s.X, s.Y);
            var radius = cell * s.Kind switch { SettlementKind.City => 0.9, SettlementKind.Town => 0.7, SettlementKind.Village => 0.55, _ => 0.4 };
            radius = Math.Max(radius, 3);
            context.DrawEllipse(s.Visited ? Ink : Paper, new Pen(s.Visited ? Paper : Ink, 1.5), p, radius, radius);
            taken.Add(new Rect(p.X - radius, p.Y - radius, radius * 2, radius * 2));
        }

        var you = At(map.PlayerX, map.PlayerY);
        // You, ringed; names keep clear of it.
        var ring = Math.Max(6, cell * 0.9);
        context.DrawEllipse(null, new Pen(Paper, 7), you, ring, ring);
        context.DrawEllipse(null, new Pen(Ink, 3), you, ring, ring);
        taken.Add(new Rect(you.X - ring - 4, you.Y - ring - 4, (ring + 4) * 2, (ring + 4) * 2));

        foreach (var s in map.Settlements.OrderByDescending(s => s.Kind).ThenBy(s => s.Name, StringComparer.Ordinal))
        {
            var p = At(s.X, s.Y);
            var label = Text(s.Name, Math.Clamp(cell * 1.4, 11, 16), s.Visited ? Ink : QuietInk);
            var gap = Math.Max(cell, 6) + (s.X == map.PlayerX && s.Y == map.PlayerY ? 6 : 0);
            var spots = new[]
            {
                new Point(p.X + gap, p.Y - (label.Height / 2)),
                new Point(p.X - gap - label.Width, p.Y - (label.Height / 2)),
                new Point(p.X - (label.Width / 2), p.Y + gap),
                new Point(p.X - (label.Width / 2), p.Y - gap - label.Height),
            };
            foreach (var spot in spots)
            {
                var rect = new Rect(spot, new Size(label.Width, label.Height));
                if (rect.X >= 0 && rect.Right <= Bounds.Width && rect.Y >= 0 && rect.Bottom <= Bounds.Height && !taken.Any(t => t.Intersects(rect)))
                {
                    // Edged in paper, so a name reads whatever ground it falls on.
                    if (label.BuildGeometry(spot) is { } shape)
                    {
                        context.DrawGeometry(null, new Pen(Paper, 4, lineJoin: PenLineJoin.Round), shape);
                    }

                    context.DrawText(label, spot);
                    taken.Add(rect);
                    break;
                }
            }
        }

        var north = Text("N ↑", 13, QuietInk);
        context.DrawText(north, new Point(Bounds.Width - north.Width - 8, 6));
    }

    private static SolidColorBrush Brush(string colour) => new(Color.Parse(colour));

    private FormattedText Text(string text, double size, IBrush brush, double? width = null)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(StoryFont), Math.Max(6, size), brush);
        if (width is { } w)
        {
            formatted.MaxTextWidth = Math.Max(10, w);
            formatted.Trimming = TextTrimming.CharacterEllipsis;
        }

        return formatted;
    }
}
