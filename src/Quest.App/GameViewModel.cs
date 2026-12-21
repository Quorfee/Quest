using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Quest.Engine.Mapping;
using Quest.Engine.Packs;
using Quest.App.Audio;
using Quest.Engine.Pictures;
using Quest.Engine.Sounds;
using Quest.Engine.Runtime;

namespace Quest.App;

/// <summary>One paragraph of the story as the window shows it.</summary>
public sealed record StoryBlock(string Text, string Kind)
{
    public bool IsCommand => Kind == "Command";
}

/// <summary>
/// The front ends' shared state: the story so far, the status line, the command history, the chips
/// and the text size. All game logic stays in the engine; this only turns its output into something
/// to bind to.
/// </summary>
public sealed class GameViewModel : INotifyPropertyChanged
{
    public const double SmallestText = 13;
    public const double LargestText = 30;

    private readonly List<string> _history = [];
    private GameSession? _game;
    private string? _dataFolder;
    private int _recall;
    private bool _quit;
    private string _status = string.Empty;
    private string _input = string.Empty;
    private string _chipHeading = string.Empty;
    private double _textSize = 17;
    private GameMap? _map;
    private bool _showMap;
    private MapScale _mapScale;
    private Scene? _picture;
    private bool _showPictures = true;
    private bool _show3D;
    private double _facing;
    private int _turn;
    private SoundLibrary? _sounds;
    private IAudioOutput? _audio;
    private bool _soundOn = true;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<StoryBlock> Story { get; } = [];

    /// <summary>The chips showing now: the actions and things, or what can be done with one thing.</summary>
    public ObservableCollection<Chip> Chips { get; } = [];

    /// <summary>Topic tiles for the person whose chips are showing.</summary>
    public ObservableCollection<Chip> Topics { get; } = [];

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

    /// <summary>What the chips are about ("Brannagh"), or empty at the top level.</summary>
    public string ChipHeading
    {
        get => _chipHeading;
        private set
        {
            Set(ref _chipHeading, value);
            OnPropertyChanged(nameof(CanGoBack));
        }
    }

    public bool CanGoBack => ChipHeading.Length > 0;

    public bool HasTopics => Topics.Count > 0;

    /// <summary>The story's text size in points; the front ends scale headings and commands from it.</summary>
    public double TextSize
    {
        get => _textSize;
        set
        {
            Set(ref _textSize, Math.Clamp(Math.Round(value), SmallestText, LargestText));
            OnPropertyChanged(nameof(LineHeight));
            OnPropertyChanged(nameof(TitleSize));
            OnPropertyChanged(nameof(CommandSize));
        }
    }

    public double LineHeight => Math.Round(TextSize * 1.5);

    public double TitleSize => Math.Round(TextSize * 1.75);

    public double CommandSize => Math.Max(SmallestText, TextSize - 2);

    public bool IsOver => _game?.Over ?? false;

    /// <summary>The picture of the place the player last came to, while pictures are on.</summary>
    public Scene? Picture
    {
        get => _picture;
        private set
        {
            Set(ref _picture, value);
            OnPropertyChanged(nameof(HasPicture));
            OnPropertyChanged(nameof(ShowScene));
        }
    }

    public bool HasPicture => Picture is not null;

    /// <summary>Location pictures on or off: a setting, kept between runs, and the PICTURES command.</summary>
    public bool ShowPictures
    {
        get => _showPictures;
        set
        {
            Set(ref _showPictures, value);
            if (_game is not null)
            {
                _game.Pictures.Enabled = value;
            }

            Picture = value ? _game?.Pictures.Current() : null;
            SaveSettings();
        }
    }

    /// <summary>Ambience and effects, mixed for whichever audio output the front end gives it.</summary>
    public Mixer Mixer { get; private set; } = new(_ => null);

    /// <summary>Sound on or off, remembered between runs.</summary>
    public bool SoundOn
    {
        get => _soundOn;
        set
        {
            Set(ref _soundOn, value);
            Mixer.Enabled = value;
            SaveSettings();
        }
    }

    /// <summary>Overall loudness, 0 to 1.</summary>
    public double Volume
    {
        get => Mixer.Master;
        set
        {
            Mixer.Master = Math.Clamp(value, 0, 1);
            OnPropertyChanged(nameof(Volume));
            SaveSettings();
        }
    }

    /// <summary>Loudness of the weather, water, birds and voices around you, 0 to 1.</summary>
    public double AmbienceVolume
    {
        get => Mixer.Ambience;
        set
        {
            Mixer.Ambience = Math.Clamp(value, 0, 1);
            OnPropertyChanged(nameof(AmbienceVolume));
            SaveSettings();
        }
    }

    /// <summary>Loudness of doors, footsteps, coins and blows, 0 to 1.</summary>
    public double EffectsVolume
    {
        get => Mixer.Effects;
        set
        {
            Mixer.Effects = Math.Clamp(value, 0, 1);
            OnPropertyChanged(nameof(EffectsVolume));
            SaveSettings();
        }
    }

    /// <summary>Plays sound through <paramref name="output"/> (the front end's), starting now if a game is running.</summary>
    public void UseAudio(IAudioOutput output)
    {
        _audio = output;
        _audio.Open(buffer => Mixer.Fill(buffer), SoundSynth.SampleRate);
    }

    /// <summary>Stops sound, as when the app goes into the background; <see cref="ResumeAudio"/> starts it again.</summary>
    public void PauseAudio() => _audio?.Close();

    public void ResumeAudio() => _audio?.Open(buffer => Mixer.Fill(buffer), SoundSynth.SampleRate);

    /// <summary>The optional 3D view of the block world, in place of the picture while it is on.</summary>
    public bool Show3D
    {
        get => _show3D;
        set
        {
            Set(ref _show3D, value);
            OnPropertyChanged(nameof(ShowScene));
        }
    }

    /// <summary>The picture shows when pictures are on, there is one, and the 3D view is off.</summary>
    public bool ShowScene => HasPicture && !Show3D;

    /// <summary>Where the 3D view faces, radians clockwise from north: the way the player last went.</summary>
    public double Facing
    {
        get => _facing;
        set => Set(ref _facing, value);
    }

    /// <summary>Goes up each turn so the 3D view redraws.</summary>
    public int Turn
    {
        get => _turn;
        private set => Set(ref _turn, value);
    }

    /// <summary>Turns the 3D view by an eighth of a circle: -1 left, +1 right.</summary>
    public void TurnView(int eighths) => Facing += eighths * Math.PI / 4;

    /// <summary>The map as it stands, kept up to date while it is showing.</summary>
    public GameMap? Map
    {
        get => _map;
        private set => Set(ref _map, value);
    }

    /// <summary>Whether the map panel is open. MAP opens it; the front ends can toggle it too.</summary>
    public bool ShowMap
    {
        get => _showMap;
        set
        {
            Set(ref _showMap, value);
            RefreshMap();
        }
    }

    /// <summary>The story has an island, so the map can switch between here and the whole island.</summary>
    public bool HasIsland => Map?.Overland is not null;

    public void ToggleMap() => ShowMap = !ShowMap;

    /// <summary>Shows the whole island, or (if it is showing) the places around the player.</summary>
    public void SwitchMapScale()
    {
        _mapScale = _mapScale == MapScale.Local ? MapScale.Overland : MapScale.Local;
        RefreshMap();
    }

    private void RefreshMap()
    {
        Map = _showMap ? _game?.Maps.Build(_mapScale) : null;
        OnPropertyChanged(nameof(HasIsland));
    }

    /// <summary>The running game, for front ends and tests that need more than the bindings.</summary>
    public GameSession? Game => _game;

    /// <summary>
    /// Starts the only installed story (or the one named). The packs come from <paramref name="packsFolder"/>,
    /// or are looked for next to the program; saves and settings go under <paramref name="dataFolder"/>, or
    /// the user's local app data. A suspended game is picked up where it was left. Debug mode allows slash commands.
    /// </summary>
    public void Start(string? story = null, int seed = 1, bool debug = false, string? packsFolder = null, string? dataFolder = null, bool noMainQuest = false)
    {
        _dataFolder = dataFolder ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
            "Quest");
        LoadSettings();
        packsFolder ??= FindPacks();
        if (packsFolder is null)
        {
            Show("Can't find the packs folder next to the program.", "Error");
            return;
        }

        var packs = DirectoryPackSource.FindAll(packsFolder);
        // The only story installed, else the bundled sandbox, else the first story.
        var stories = packs.Select(PackLoader.ReadManifest).Where(m => m?.Settings.ContainsKey("title") == true).Select(m => m!).OrderBy(m => m.Id, StringComparer.Ordinal).ToList();
        story ??= (stories.Count == 1 ? stories[0] : stories.FirstOrDefault(m => m.Settings.GetValueOrDefault("sandbox") == "true") ?? stories.FirstOrDefault())?.Id;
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
                SaveDirectory = Path.Combine(_dataFolder, "saves", story),
                AiDialogue = AiDialogueSettings.FromEnvironment(),
                NoMainQuest = noMainQuest,
            });
        }
        catch (PackLoadException e)
        {
            Show(e.Message, "Error");
            return;
        }

        _game.DebugMode = debug;
        OnPropertyChanged(nameof(Game));
        _sounds = new SoundLibrary(_game.Content.Packs);
        var library = _sounds;
        Mixer = new Mixer(library.Get) { Master = Mixer.Master, Ambience = Mixer.Ambience, Effects = Mixer.Effects, Enabled = _soundOn };
        _game.Pictures.Enabled = _showPictures;
        Title = _game.Title;
        OnPropertyChanged(nameof(Title));
        Show(_game.Resume() ?? _game.Begin());
    }

    /// <summary>Plays what's in the input line. Returns false when the player quits.</summary>
    public bool Submit()
    {
        var line = Input.Trim();
        Input = string.Empty;
        return Play(line);
    }

    /// <summary>
    /// A chip was tapped. A thing opens what can be done with it (and, for a person, what to ask them
    /// about); a command that wants a second thing offers those; anything else is played. Returns
    /// false when the player quits.
    /// </summary>
    public bool Tap(Chip chip)
    {
        ArgumentNullException.ThrowIfNull(chip);
        if (_game is null)
        {
            return true;
        }

        if (chip.Kind == ChipKind.Thing && chip.Key is { } key)
        {
            ShowChips(chip.Label, _game.Chips.VerbsFor(key), _game.Chips.Talk(key).Concat(_game.Chips.Topics(key)));
            return true;
        }

        if (chip.Then.Count > 0)
        {
            ShowChips($"{chip.Label} {Lower(ChipHeading)}".Trim(), chip.Then, []);
            return true;
        }

        return Play(chip.Command);
    }

    /// <summary>Back to the actions and things.</summary>
    public void Back() => RefreshChips();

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

    public void Bigger()
    {
        TextSize += 2;
        SaveSettings();
    }

    public void Smaller()
    {
        TextSize -= 2;
        SaveSettings();
    }

    /// <summary>
    /// The app is being paused or closed by the system: keep the game so the next start resumes it.
    /// Quitting the game on purpose leaves nothing behind.
    /// </summary>
    public void Suspend()
    {
        if (_quit)
        {
            return;
        }

        try
        {
            _game?.Suspend();
        }
        catch (IOException)
        {
            // Nowhere to write it: the phone is full. Losing a suspended game beats crashing on pause.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// The app came back with the game still running, so the suspended copy is stale: drop it, or a
    /// later cold start would rewind to it.
    /// </summary>
    public void Unsuspend()
    {
        if (_game?.SuspendPath is { } path)
        {
            try
            {
                File.Delete(path);
            }
            catch (IOException)
            {
            }
        }
    }

    private bool Play(string line)
    {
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
        var before = _game.Player.Position;
        var result = _game.Submit(line);
        if (before is { } a && _game.Player.Position is { } b && (a.X != b.X || a.Y != b.Y))
        {
            Facing = Math.Atan2(b.X - a.X, b.Y - a.Y);
        }

        Turn++;
        Show(result);
        _quit |= result.Quit;
        return !result.Quit;
    }

    private void Show(GameOutput output)
    {
        foreach (var block in output.Blocks.Where(b => b.Text.Length > 0))
        {
            Show(block.Text, block.Kind.ToString());
            if (block.Kind == OutputKind.Heading && _showPictures)
            {
                Picture = block.Scene;
            }

            if (block.Map is { } map)
            {
                _mapScale = map.Scale;
                _showMap = true;
                OnPropertyChanged(nameof(ShowMap));
            }
        }

        RefreshMap();
        if (_game is not null)
        {
            Mixer.SetAmbience(Soundscape.For(_game));
            foreach (var effect in output.Sounds)
            {
                Mixer.Play(effect);
            }

            if (output.Blocks.Any(b => b.Kind == OutputKind.Score))
            {
                Mixer.Play("chime");
            }
        }

        if (_game is not null && _game.Pictures.Enabled != _showPictures)
        {
            // PICTURES ON or OFF was typed.
            ShowPictures = _game.Pictures.Enabled;
        }

        if (_game is not null)
        {
            var status = _game.Status;
            var score = status.MaxScore > 0 ? $"Score {status.Score}/{status.MaxScore}" : $"Score {status.Score}";
            Status = $"{status.Place}   ·   {char.ToUpperInvariant(status.Time[0])}{status.Time[1..]}   ·   {score}   ·   Turns {status.Turns}";
        }

        OnPropertyChanged(nameof(IsOver));
        RefreshChips();
    }

    private void RefreshChips()
    {
        if (_game is null || _game.Over)
        {
            ShowChips(string.Empty, [], []);
            return;
        }

        ShowChips(string.Empty, [.. _game.Chips.Actions(), .. _game.Chips.Things()], []);
    }

    private void ShowChips(string heading, IEnumerable<Chip> chips, IEnumerable<Chip> topics)
    {
        Chips.Clear();
        foreach (var chip in chips)
        {
            Chips.Add(chip);
        }

        Topics.Clear();
        foreach (var topic in topics)
        {
            Topics.Add(topic);
        }

        ChipHeading = heading;
        OnPropertyChanged(nameof(HasTopics));
    }

    private void Show(string text, string kind) => Story.Add(new StoryBlock(text, kind));

    private string? SettingsPath => _dataFolder is null ? null : Path.Combine(_dataFolder, "settings.txt");

    // Settings are a few "name = value" lines, so they stay readable and need no extra library.
    private void LoadSettings()
    {
        if (SettingsPath is not { } path || !File.Exists(path))
        {
            return;
        }

        foreach (var line in File.ReadAllLines(path))
        {
            var parts = line.Split('=', 2, StringSplitOptions.TrimEntries);
            if (parts is ["text-size", var size] && double.TryParse(size, NumberStyles.Float, CultureInfo.InvariantCulture, out var points))
            {
                TextSize = points;
            }
            else if (parts is ["pictures", var on])
            {
                _showPictures = on != "off";
            }
            else if (parts is ["sound", var sound])
            {
                _soundOn = sound != "off";
                Mixer.Enabled = _soundOn;
            }
            else if (parts is [var name and ("volume" or "ambience-volume" or "effects-volume"), var level] &&
                     double.TryParse(level, NumberStyles.Float, CultureInfo.InvariantCulture, out var loud))
            {
                loud = Math.Clamp(loud, 0, 1);
                _ = name switch
                {
                    "volume" => Mixer.Master = loud,
                    "ambience-volume" => Mixer.Ambience = loud,
                    _ => Mixer.Effects = loud,
                };
            }
        }
    }

    private void SaveSettings()
    {
        if (SettingsPath is not { } path)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, string.Create(CultureInfo.InvariantCulture,
                $"text-size = {TextSize}\npictures = {(_showPictures ? "on" : "off")}\nsound = {(_soundOn ? "on" : "off")}\nvolume = {Mixer.Master}\nambience-volume = {Mixer.Ambience}\neffects-volume = {Mixer.Effects}\n"));
        }
        catch (IOException)
        {
            // A setting that can't be kept still applies for now.
        }
    }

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

    private static string Lower(string text) => text.Length > 0 ? char.ToLowerInvariant(text[0]) + text[1..] : text;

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
