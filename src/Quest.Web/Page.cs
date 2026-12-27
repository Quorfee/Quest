using System.Runtime.InteropServices.JavaScript;

namespace Quest.Web;

/// <summary>The page round the game: wwwroot/quest.js.</summary>
internal static partial class Page
{
    /// <summary>Raised when the tab is hidden or closed.</summary>
    public static event Action? Hidden;

    [JSImport("reducesMotion", "quest")]
    public static partial bool ReducesMotion();

    /// <summary>The game is drawing, so the page's own splash can go.</summary>
    [JSImport("ready", "quest")]
    public static partial void Ready();

    /// <summary>The player quit: a page can't close itself, so it offers to start again.</summary>
    [JSImport("ended", "quest")]
    public static partial void Ended();

    /// <summary>Has screen readers speak the text. The game itself is a drawing, which they can't read.</summary>
    [JSImport("announce", "quest")]
    public static partial void Announce(string text);

    [JSExport]
    internal static void OnHidden() => Hidden?.Invoke();
}
