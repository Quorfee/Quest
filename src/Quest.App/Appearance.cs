using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace Quest.App;

/// <summary>The colours to play in. The brand's two colours come first; the last two are for the strongest contrast.</summary>
public enum ColourChoice
{
    /// <summary>Cream or espresso, whichever suits the device's light or dark mode.</summary>
    Device,

    /// <summary>Espresso ink on cream.</summary>
    Cream,

    /// <summary>Cream ink on espresso.</summary>
    Espresso,

    BlackOnWhite,

    WhiteOnBlack,
}

/// <summary>The face the story is set in. All of them come with the game, so they look the same everywhere.</summary>
public enum FontChoice
{
    /// <summary>Literata, a book face, with Cinzel headings.</summary>
    Book,

    /// <summary>Atkinson Hyperlegible, drawn for readers with low vision to keep letters apart.</summary>
    Clear,

    /// <summary>Lexend, a wide, plain face that some readers with dyslexia find easier.</summary>
    Open,
}

/// <summary>
/// Puts the player's reading options into effect: the colours, faces and sizes the styles in
/// Theme/QuestTheme.axaml pick up, and the "still" class that stops anything moving.
/// </summary>
public static class Appearance
{
    /// <summary>Two extra colour schemes on top of Avalonia's light (cream) and dark (espresso).</summary>
    [SuppressMessage("Security", "CA2104", Justification = "ThemeVariant is immutable.")]
    public static readonly ThemeVariant BlackOnWhite = new("BlackOnWhite", ThemeVariant.Light);

    public static readonly ThemeVariant WhiteOnBlack = new("WhiteOnBlack", ThemeVariant.Dark);

    private const string Fonts = "avares://Quest.App/Assets/Fonts";

    public static ThemeVariant Variant(ColourChoice colours) => colours switch
    {
        ColourChoice.Cream => ThemeVariant.Light,
        ColourChoice.Espresso => ThemeVariant.Dark,
        ColourChoice.BlackOnWhite => BlackOnWhite,
        ColourChoice.WhiteOnBlack => WhiteOnBlack,
        _ => ThemeVariant.Default,
    };

    public static FontFamily StoryFont(FontChoice font) => new(font switch
    {
        FontChoice.Clear => $"{Fonts}#Atkinson Hyperlegible",
        FontChoice.Open => $"{Fonts}#Lexend",
        _ => $"{Fonts}#Literata",
    });

    /// <summary>Cinzel's capitals suit the book face; someone who chose a plainer one gets it throughout.</summary>
    public static FontFamily HeadingFont(FontChoice font) =>
        font == FontChoice.Book ? new($"{Fonts}#Cinzel") : StoryFont(font);

    /// <summary>
    /// The face for buttons and labels. Naming one keeps every platform alike, the browser having none
    /// of its own; Literata is there for the arrows the plainer faces lack.
    /// </summary>
    public static FontFamily LabelFont(FontChoice font) =>
        new($"{StoryFont(font == FontChoice.Open ? font : FontChoice.Clear)}, {Fonts}#Literata");

    /// <summary>Keeps <paramref name="app"/> and <paramref name="root"/> matching the model's options from now on.</summary>
    public static void Follow(Application app, Control root, GameViewModel model)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(model);
        Apply(app, root, model);

        void Changed(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(GameViewModel.Colours) or nameof(GameViewModel.Font) or nameof(GameViewModel.TextSize)
                or nameof(GameViewModel.LineHeight) or nameof(GameViewModel.ReduceMotion))
            {
                Apply(app, root, model);
            }
        }

        // The phone makes a new view when its activity is made again, while the model lives on.
        model.PropertyChanged += Changed;
        root.DetachedFromVisualTree += (_, _) => model.PropertyChanged -= Changed;
        root.AttachedToVisualTree += (_, _) =>
        {
            model.PropertyChanged -= Changed;
            model.PropertyChanged += Changed;
            Apply(app, root, model);
        };
    }

    private static void Apply(Application app, Control root, GameViewModel model)
    {
        app.RequestedThemeVariant = Variant(model.Colours);
        app.Resources["QuestStoryFont"] = StoryFont(model.Font);
        app.Resources["QuestHeadingFont"] = HeadingFont(model.Font);
        app.Resources["QuestLabelFont"] = LabelFont(model.Font);
        app.Resources["QuestTextSize"] = model.TextSize;
        app.Resources["QuestLineHeight"] = model.LineHeight;
        app.Resources["QuestTitleSize"] = model.TitleSize;
        app.Resources["QuestTitleLineHeight"] = Math.Round(model.TitleSize * 1.35);
        app.Resources["QuestHeadingSize"] = model.HeadingSize;
        app.Resources["QuestCommandSize"] = model.CommandSize;
        app.Resources["QuestStatusSize"] = model.StatusSize;
        root.Classes.Set("still", model.ReduceMotion);
    }
}
