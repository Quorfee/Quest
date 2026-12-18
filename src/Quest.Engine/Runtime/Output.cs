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
}

public sealed record OutputBlock(OutputKind Kind, string Text);

/// <summary>Everything one turn produced, in order.</summary>
public sealed class GameOutput
{
    private readonly List<OutputBlock> _blocks = [];

    public IReadOnlyList<OutputBlock> Blocks => _blocks;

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

    public void Error(string text) => Add(OutputKind.Error, text);

    public void Notice(string text) => Add(OutputKind.Notice, text);

    public override string ToString() => Text;
}
