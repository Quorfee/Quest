using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;

namespace Quest.Desktop;

/// <summary>One paragraph of the story as the window shows it.</summary>
public sealed record StoryBlock(string Text, string Kind)
{
    public bool IsCommand => Kind == "Command";
}

/// <summary>
/// The window's state: the story so far, the status line and the command history. All game logic
/// stays in the engine; this only turns its output into something to bind to.
/// </summary>
public sealed class GameViewModel : INotifyPropertyChanged
{
    private readonly List<string> _history = [];
    private GameSession? _game;
    private int _recall;
    private string _status = string.Empty;
    private string _input = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<StoryBlock> Story { get; } = [];

    public string Title { get; private set; } = "Quest";

    public string Status
    {
        get => _status;
        private set => Set(ref _status, value);
    }

    public string Input
    {
        get => _input;
        set => Set(ref _input, value);
    }

    public bool IsOver => _game?.Over ?? false;

    /// <summary>Starts the only installed story (or the one named) from the packs next to the program. Debug mode allows slash commands.</summary>
    public void Start(string? story = null, int seed = 1, bool debug = false)
    {
        var packsFolder = FindPacks();
        if (packsFolder is null)
        {
            Show("Can't find the packs folder next to the program.", "Error");
            return;
        }

        var packs = DirectoryPackSource.FindAll(packsFolder);
        story ??= packs.Select(PackLoader.ReadManifest).FirstOrDefault(m => m?.Settings.ContainsKey("title") == true)?.Id;
        if (story is null)
        {
            Show("No story is installed.", "Error");
            return;
        }

        try
        {
            _game = GameSession.Start(new GameOptions
            {
                Packs = packs,
                Story = story,
                Seed = seed,
                SaveDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
                    "Quest",
                    "saves",
                    story),
            });
        }
        catch (PackLoadException e)
        {
            Show(e.Message, "Error");
            return;
        }

        _game.DebugMode = debug;
        Title = _game.Title;
        OnPropertyChanged(nameof(Title));
        Show(_game.Begin());
    }

    /// <summary>Plays what's in the input line. Returns false when the player quits.</summary>
    public bool Submit()
    {
        var line = Input.Trim();
        Input = string.Empty;
        if (_game is null || line.Length == 0)
        {
            return true;
        }

        if (_history.Count == 0 || _history[^1] != line)
        {
            _history.Add(line);
        }

        _recall = _history.Count;
        Show($"> {line}", "Command");
        var result = _game.Submit(line);
        Show(result);
        return !result.Quit;
    }

    /// <summary>Steps back (-1) or forward (+1) through earlier commands.</summary>
    public void Recall(int step)
    {
        if (_history.Count == 0)
        {
            return;
        }

        _recall = Math.Clamp(_recall + step, 0, _history.Count);
        Input = _recall < _history.Count ? _history[_recall] : string.Empty;
    }

    private void Show(GameOutput output)
    {
        foreach (var block in output.Blocks.Where(b => b.Text.Length > 0))
        {
            Show(block.Text, block.Kind.ToString());
        }

        if (_game is not null)
        {
            var status = _game.Status;
            var score = status.MaxScore > 0 ? $"Score {status.Score}/{status.MaxScore}" : $"Score {status.Score}";
            Status = $"{status.Place}   ·   {char.ToUpperInvariant(status.Time[0])}{status.Time[1..]}   ·   {score}   ·   Turns {status.Turns}";
        }

        OnPropertyChanged(nameof(IsOver));
    }

    private void Show(string text, string kind) => Story.Add(new StoryBlock(text, kind));

    private static string? FindPacks()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "packs");
                if (File.Exists(Path.Combine(candidate, "base", "pack.yaml")))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            OnPropertyChanged(name);
        }
    }

    private void OnPropertyChanged(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
