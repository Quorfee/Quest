using System.Runtime.InteropServices.JavaScript;
using Quest.App;

namespace Quest.Web;

/// <summary>Saved games as ordinary downloads and uploads, which every browser has; the newer file dialogs aren't everywhere.</summary>
internal sealed partial class PageFiles : ISaveFiles
{
    public Task<bool> Give(string name, byte[] content)
    {
        Download(name, content);
        return Task.FromResult(true);
    }

    public async Task<byte[]?> Take() => await Choose() is { } content ? Convert.FromBase64String(content) : null;

    [JSImport("download", "quest")]
    private static partial void Download(string name, byte[] content);

    /// <summary>The chosen file in base64, or null.</summary>
    [JSImport("choose", "quest")]
    private static partial Task<string?> Choose();
}
