using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Quest.App.Views;

namespace Quest.App.Tests;

/// <summary>An application with Quest's theme and no window system, drawn with the real text renderer.</summary>
public sealed class HeadlessApp : Application
{
    public override void Initialize() =>
        Styles.Add(new StyleInclude((Uri?)null) { Source = new Uri("avares://Quest.App/Theme/QuestTheme.axaml") });

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<HeadlessApp>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

/// <summary>What players see and what screen readers are told, checked on the real touch layout.</summary>
public sealed class AppearanceTests : IDisposable
{
    private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(HeadlessApp));

    private static readonly string[] TextBrushes = ["QuestInk", "QuestQuietInk"];

    private readonly string _data = Path.Combine(Path.GetTempPath(), "quest-look-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    private static Task OnScreen(Action test) => Session.Dispatch(test, TestContext.Current.CancellationToken);

    private (Window Window, GameViewModel Model) Open()
    {
        var model = new GameViewModel();
        model.Start(story: "brackenford", packsFolder: GameViewModelTests.Packs, dataFolder: _data);
        var window = new Window { Width = 412, Height = 860, Content = new MobileView { DataContext = model } };
        Appearance.Follow(Application.Current!, window, model);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, model);
    }

    [Theory]
    [InlineData(ColourChoice.Cream, "#F2E8D8", "#2B1D14")]
    [InlineData(ColourChoice.Espresso, "#2B1D14", "#F2E8D8")]
    [InlineData(ColourChoice.BlackOnWhite, "#FFFFFF", "#000000")]
    [InlineData(ColourChoice.WhiteOnBlack, "#000000", "#FFFFFF")]
    public Task Every_colour_scheme_is_easy_to_read(ColourChoice colours, string paper, string ink) => OnScreen(() =>
    {
        var (window, model) = Open();
        model.Colours = colours;
        Dispatcher.UIThread.RunJobs();

        Color Of(string key) => ((ISolidColorBrush)window.FindResource(window.ActualThemeVariant, key)!).Color;
        Assert.Equal(Color.Parse(paper), Of("QuestPaper"));
        Assert.Equal(Color.Parse(ink), Of("QuestInk"));
        Assert.Equal(Of("QuestPaper"), ((ISolidColorBrush)window.Background!).Color);

        // WCAG AAA for text (7:1), and 3:1 for the edges of buttons.
        foreach (var words in TextBrushes)
        {
            Assert.True(Contrast(Of(words), Of("QuestPaper")) >= 7, $"{words} on paper");
            Assert.True(Contrast(Of(words), Of("QuestPanel")) >= 7, $"{words} on panel");
        }

        Assert.True(Contrast(Of("QuestLine"), Of("QuestPaper")) >= 3, "lines on paper");
        window.Close();
    });

    [Fact]
    public Task The_story_is_set_in_the_chosen_bundled_face_and_size() => OnScreen(() =>
    {
        var (window, model) = Open();
        foreach (var font in Enum.GetValues<FontChoice>())
        {
            model.Font = font;
            Dispatcher.UIThread.RunJobs();
            var paragraph = window.GetVisualDescendants().OfType<SelectableTextBlock>().First(t => t.Classes.Contains("Prose"));
            Assert.Equal(Appearance.StoryFont(font), paragraph.FontFamily);
            Assert.True(FontManager.Current.TryGetGlyphTypeface(new Typeface(paragraph.FontFamily), out var face));
            Assert.Equal(paragraph.FontFamily.Name, face.FamilyName);
        }

        model.Bigger();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(model.TextSize, window.GetVisualDescendants().OfType<SelectableTextBlock>().First(t => t.Classes.Contains("Prose")).FontSize);
        window.Close();
    });

    [Fact]
    public Task Everything_you_can_press_or_look_at_has_a_name_for_screen_readers() => OnScreen(() =>
    {
        var (window, model) = Open();
        model.ShowMap = true;
        Dispatcher.UIThread.RunJobs();

        var controls = window.GetVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible && c.TemplatedParent is null && c is Button or ToggleButton or TextBox or MapView or SceneView).ToList();
        Assert.Contains(controls, c => c is MapView);
        Assert.Contains(controls, c => c is SceneView);
        Assert.All(controls, c =>
        {
            var name = ControlAutomationPeer.CreatePeerForElement(c).GetName();
            Assert.False(string.IsNullOrWhiteSpace(name), $"{c.GetType().Name} has no name");
        });

        var map = ControlAutomationPeer.CreatePeerForElement(controls.OfType<MapView>().Single());
        Assert.Contains("Ways out", map.GetName(), StringComparison.Ordinal);
        Assert.Equal(AutomationControlType.Image, map.GetAutomationControlType());
        window.Close();
    });

    [Fact]
    public Task The_story_has_headings_to_jump_between_and_tab_skips_its_paragraphs() => OnScreen(() =>
    {
        var (window, _) = Open();
        var story = window.GetVisualDescendants().OfType<SelectableTextBlock>().Where(t => t.Classes.Contains("story")).ToList();

        Assert.Equal(1, ControlAutomationPeer.CreatePeerForElement(story.First(t => t.Classes.Contains("Title"))).GetHeadingLevel());
        Assert.Equal(2, ControlAutomationPeer.CreatePeerForElement(story.First(t => t.Classes.Contains("Heading"))).GetHeadingLevel());
        Assert.All(story, t => Assert.False(t.IsTabStop));
        window.Close();
    });

    [Fact]
    public Task Focus_stays_with_the_chips_when_one_is_used() => OnScreen(() =>
    {
        var (window, model) = Open();
        var thing = window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("Thing"));
        thing.Focus();
        thing.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();

        Assert.True(model.CanGoBack);
        Assert.Equal("Back", AutomationProperties.GetName((Control)window.FocusManager!.GetFocusedElement()!));
        window.Close();
    });

    [Fact]
    public Task Reduce_motion_stops_buttons_moving() => OnScreen(() =>
    {
        var (window, model) = Open();
        var button = window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("tool"));
        model.ReduceMotion = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(button.Transitions is null || button.Transitions.Count == 0);
        window.Close();
    });

    private static double Contrast(Color a, Color b)
    {
        static double Light(Color c)
        {
            static double Part(byte v) => v / 255.0 is var s && s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            return (0.2126 * Part(c.R)) + (0.7152 * Part(c.G)) + (0.0722 * Part(c.B));
        }

        var (x, y) = (Light(a), Light(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    /// <summary>Android takes the view out of its window when it makes the activity again, as for a new system font size.</summary>
    [Fact]
    public Task The_view_can_be_taken_out_of_its_window_and_a_new_one_put_in() => OnScreen(() =>
    {
        var (window, model) = Open();

        window.Content = null;
        var next = new MobileView { DataContext = model };
        window.Content = next;
        Dispatcher.UIThread.RunJobs();

        Assert.True(next.IsAttachedToVisualTree());
        window.Close();
    });
}
