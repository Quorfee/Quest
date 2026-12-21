namespace Quest.Engine.Runtime;

/// <summary>What a piece of output is, so each front end can style it its own way.</summary>
public enum OutputKind
{
    /// <summary>The story's title, shown once.</summary>
    Title,

    /// <summary>A place name heading a description.</summary>
    Heading,

    /// <summary>Descriptive prose.</summary>
    Prose,

    /// <summary>The result of an action.</summary>
    Message,

    /// <summary>Something that couldn't be done, or wasn't understood.</summary>
    Error,

    /// <summary>The game asking the player something ("Which key do you mean?").</summary>
    Question,

    /// <summary>Something that happened by itself: weather, a change in the light, a sound.</summary>
    Notice,

    /// <summary>Score and progress.</summary>
    Score,

    /// <summary>A map: the text says it in words, and <see cref="OutputBlock.Map"/> carries it for drawing.</summary>
    Map,
}

public sealed record OutputBlock(OutputKind Kind, string Text)
{
    /// <summary>For a <see cref="OutputKind.Map"/> block, the map to draw.</summary>
    public Mapping.GameMap? Map { get; init; }

    /// <summary>For a <see cref="OutputKind.Heading"/> naming a place, the picture of it.</summary>
    public Pictures.Scene? Scene { get; init; }
}

/// <summary>Everything one turn produced, in order.</summary>
public sealed class GameOutput
{
    private readonly List<OutputBlock> _blocks = [];
    private readonly List<string> _sounds = [];

    public IReadOnlyList<OutputBlock> Blocks => _blocks;

    /// <summary>Sound effects for front ends that play them, in order: "door", "steps", "coins".</summary>
    public IReadOnlyList<string> Sounds => _sounds;

    /// <summary>The player asked to stop.</summary>
    public bool Quit { get; internal set; }

    /// <summary>All the text, paragraphs separated by blank lines. Handy for tests and simple front ends.</summary>
    public string Text => string.Join("\n\n", _blocks.Select(b => b.Text));

    internal bool HasErrors => _blocks.Any(b => b.Kind is OutputKind.Error or OutputKind.Question);

    public void Add(OutputKind kind, string text)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            _blocks.Add(new OutputBlock(kind, text.Trim()));
        }
    }

    public void Say(string text) => Add(OutputKind.Message, text);

    public void Sound(string id) => _sounds.Add(id);

    /// <summary>Adds a place's heading with its picture, for front ends that show pictures.</summary>
    public void Heading(string text, Pictures.Scene? scene) => _blocks.Add(new OutputBlock(OutputKind.Heading, text.Trim()) { Scene = scene });

    /// <summary>Adds a map, said in words for front ends that don't draw it.</summary>
    public void Map(Mapping.GameMap map) => _blocks.Add(new OutputBlock(OutputKind.Map, Mapping.MapText.Describe(map)) { Map = map });

    public void Error(string text) => Add(OutputKind.Error, text);

    public void Notice(string text) => Add(OutputKind.Notice, text);

    public override string ToString() => Text;
}
