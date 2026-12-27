using System.Globalization;
using Quest.Engine.Runtime;

namespace Quest.App;

/// <summary>A story that can be played, for the game menu.</summary>
public sealed record StoryChoice(string Id, string Title, string About)
{
    // Drop-downs and screen readers use this.
    public override string ToString() => Title;
}

/// <summary>A saved game on this device, for the game menu.</summary>
public sealed record SavedGame(string Path, string Name, string Story, SaveInfo Info)
{
    public string Detail => $"{Story}, {Info.Time}";

    public override string ToString() => $"{Name}. {Detail}";
}

/// <summary>Gets saved games off this device and onto it, in whatever way it has.</summary>
public interface ISaveFiles
{
    /// <summary>Hands the player a file to keep. False if they thought better of it.</summary>
    Task<bool> Give(string name, byte[] content);

    /// <summary>A file the player chooses, or null if they didn't.</summary>
    Task<byte[]?> Take();
}

/// <summary>The game menu: choosing a story, saved games, and moving them between devices.</summary>
public sealed partial class GameViewModel
{
    /// <summary>The save kept when a running game is left for another one.</summary>
    private const string LeftBehind = "last-game";

    /// <summary>The largest file taken for a saved game. Real ones are well under a megabyte.</summary>
    private const int LargestSave = 64 * 1024 * 1024;

    /// <summary>Every story installed.</summary>
    public IReadOnlyList<StoryChoice> Stories { get; private set; } = [];

    /// <summary>The story being played.</summary>
    public StoryChoice? CurrentStory => Stories.FirstOrDefault(s => s.Id == _game?.StoryId);

    /// <summary>Hides the view while a world is built, if the front end has something to hide it with.</summary>
    public Func<Func<Task>, Task> Curtain { get; set; } = load => load();

    /// <summary>How saved games get to and from other devices; the front end's view says.</summary>
    public ISaveFiles? Files { get; set; }

    /// <summary>Every saved game on this device, whichever story it's from, newest first.</summary>
    public IReadOnlyList<SavedGame> SavedGames()
    {
        var folder = _dataFolder is null ? null : Path.Combine(_dataFolder, "saves");
        if (folder is null || !Directory.Exists(folder))
        {
            return [];
        }

        var saves = new List<SavedGame>();
        foreach (var path in Directory.EnumerateFiles(folder, "*" + SaveGame.Extension, SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc))
        {
            var name = Path.GetFileNameWithoutExtension(path);
            if (name == "suspended")
            {
                continue;
            }

            try
            {
                var info = SaveGame.Inspect(path);
                if (Stories.FirstOrDefault(s => s.Id == info.Story) is { } story)
                {
                    saves.Add(new SavedGame(path, name == LeftBehind ? "Last game" : name, story.Title, info));
                }
            }
            catch (SaveGameException)
            {
                // Damaged, or from another version: not one that can be offered.
            }
        }

        return saves;
    }

    /// <summary>Starts <paramref name="story"/> from the beginning, in the world <paramref name="seed"/> makes or one picked at random.</summary>
    public Task NewGame(string story, int? seed = null) =>
        Switch(Options(story, seed ?? Random.Shared.Next(1, 100_000)), null);

    /// <summary>Goes to a saved game, whichever story it's from.</summary>
    public Task OpenSaved(SavedGame saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        return Switch(Options(saved.Info.Story, saved.Info.Seed), saved.Path);
    }

    /// <summary>Gives the player the game as it stands, as a file.</summary>
    public async Task Export(ISaveFiles files)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (_game is null || _game.Over || _dataFolder is null)
        {
            Tell("There's no game in progress to save.", OutputKind.Error);
            return;
        }

        var path = Path.Combine(_dataFolder, "export.tmp");
        try
        {
            Directory.CreateDirectory(_dataFolder);
            SaveGame.Write(_game, path);
            var name = string.Create(CultureInfo.InvariantCulture, $"{_game.Title} day {_game.Clock.Now.Day}{SaveGame.Extension}");
            if (await files.Give(name, await File.ReadAllBytesAsync(path).ConfigureAwait(true)).ConfigureAwait(true))
            {
                Tell($"Saved a copy of your game as \"{name}\". Open it from the Game menu here or on another device.", OutputKind.Notice);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Tell("The game couldn't be saved there.", OutputKind.Error);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>Opens a game from a file the player chooses and goes to it.</summary>
    public async Task Import(ISaveFiles files)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (_dataFolder is null)
        {
            return;
        }

        var path = Path.Combine(_dataFolder, "import.tmp");
        try
        {
            if (await files.Take().ConfigureAwait(true) is not { } content)
            {
                return;
            }

            if (content.Length > LargestSave)
            {
                Tell("That file is too big to be a saved game.", OutputKind.Error);
                return;
            }

            Directory.CreateDirectory(_dataFolder);
            await File.WriteAllBytesAsync(path, content).ConfigureAwait(true);
            var info = SaveGame.Inspect(path);
            if (Stories.All(s => s.Id != info.Story))
            {
                Tell($"That game is from a story that isn't installed here: {info.Story}.", OutputKind.Error);
                return;
            }

            await Switch(Options(info.Story, info.Seed), path).ConfigureAwait(true);
        }
        catch (SaveGameException e)
        {
            Tell(e.Message, OutputKind.Error);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Tell("That file couldn't be read.", OutputKind.Error);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private string? NotesPath => _dataFolder is null ? null : Path.Combine(_dataFolder, Feedback.FileName);

    /// <summary>How many playtesting notes are kept on this device.</summary>
    public int Notes => NotesPath is { } path ? Feedback.Count(path) : 0;

    /// <summary>Keeps a playtesting note about the game as it stands. False if there was nothing to keep.</summary>
    public bool AddNote(string? note)
    {
        if (_game is null || string.IsNullOrWhiteSpace(note))
        {
            return false;
        }

        var problem = _game.Feedback.Add(note);
        Tell(problem ?? "Noted, thank you.", problem is null ? OutputKind.Notice : OutputKind.Error);
        return problem is null;
    }

    /// <summary>Gives the player their notes as a file to send on, if they choose to.</summary>
    public async Task ExportNotes(ISaveFiles files)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (NotesPath is not { } path || !File.Exists(path))
        {
            Tell("You haven't made any notes yet.", OutputKind.Error);
            return;
        }

        try
        {
            if (await files.Give(Feedback.FileName, await File.ReadAllBytesAsync(path).ConfigureAwait(true)).ConfigureAwait(true))
            {
                Tell($"Saved your notes as \"{Feedback.FileName}\". It has what you wrote, and what was going on in the game each time.", OutputKind.Notice);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Tell("Your notes couldn't be saved there.", OutputKind.Error);
        }
    }

    private Task Switch(GameOptions options, string? save) => Curtain(async () =>
    {
        // Read the save before the running game is kept, in case it's the very one being replaced.
        var built = await Task.Run(() => Build(options, save)).ConfigureAwait(true);
        if (built.Game is not null)
        {
            LeaveBehind();
        }

        Begin(built, save is null ? StartFrom.Beginning : StartFrom.Save);
    });

    /// <summary>Keeps the running game, so choosing another never loses one.</summary>
    private void LeaveBehind()
    {
        if (_game is not { Over: false, SaveDirectory: { } folder } || _game.Status.Turns == 0)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(folder);
            SaveGame.Write(_game, Path.Combine(folder, LeftBehind + SaveGame.Extension));
            Unsuspend();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // No room to keep it: going ahead is what the player asked for.
        }
    }

    /// <summary>A word from the app rather than the story, spoken like the rest.</summary>
    private void Tell(string text, OutputKind kind)
    {
        Show(text, kind.ToString());
        Latest = text;
    }
}
