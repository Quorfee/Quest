using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Quest.Engine.Runtime;

namespace Quest.App.Views;

/// <summary>Saved games and notes through the system's own open and save dialogs.</summary>
public sealed class StorageFiles(Control owner) : ISaveFiles
{
    // Phones go by type rather than extension, and none knows this one, so opening offers every file.
    private static readonly FilePickerFileType Save = new("Quest saved game") { Patterns = ["*" + SaveGame.Extension], MimeTypes = ["application/octet-stream"] };

    public async Task<bool> Give(string name, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (TopLevel.GetTopLevel(owner)?.StorageProvider is not { CanSave: true } storage)
        {
            return false;
        }

        var game = name.EndsWith(SaveGame.Extension, StringComparison.Ordinal);
        using var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = game ? "Save this game to a file" : "Save your notes to a file",
            SuggestedFileName = name,
            DefaultExtension = Path.GetExtension(name).TrimStart('.'),
            FileTypeChoices = [game ? Save : FilePickerFileTypes.TextPlain],
        }).ConfigureAwait(true);
        if (file is null)
        {
            return false;
        }

        await using var stream = await file.OpenWriteAsync().ConfigureAwait(true);
        await stream.WriteAsync(content).ConfigureAwait(true);
        return true;
    }

    public async Task<byte[]?> Take()
    {
        if (TopLevel.GetTopLevel(owner)?.StorageProvider is not { CanOpen: true } storage)
        {
            return null;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Open a game from a file",
            FileTypeFilter = [Save, FilePickerFileTypes.All],
        }).ConfigureAwait(true);
        if (files.Count == 0)
        {
            return null;
        }

        using var file = files[0];
        await using var stream = await file.OpenReadAsync().ConfigureAwait(true);
        using var content = new MemoryStream();
        await stream.CopyToAsync(content).ConfigureAwait(true);
        return content.ToArray();
    }
}
