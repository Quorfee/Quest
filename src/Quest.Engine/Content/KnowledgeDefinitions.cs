using Quest.Engine.Core;

namespace Quest.Engine.Content;

/// <summary>
/// A virtue a plant can have: what it does when eaten or brewed, and the looks that hint at it. Which
/// plant has which virtue is dealt out fresh for each seed, unless a plant names its own.
/// </summary>
public sealed record VirtueDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    /// <summary>What it does, as the journal puts it: "eases wounds".</summary>
    public string Effect { get; init; } = string.Empty;

    /// <summary>Stat changes from a full remedy; eating the plant raw gives half.</summary>
    public IReadOnlyDictionary<string, double> Stats { get; init; } = new Dictionary<string, double>();

    /// <summary>Hours that attribute changes last; meters (health, fatigue) change for good.</summary>
    public double Hours { get; init; } = 4;

    /// <summary>Looks that make this virtue likelier (red, bitter, hairy...).</summary>
    public IReadOnlyList<string> Hints { get; init; } = [];

    /// <summary>How taking it feels, told when you try it.</summary>
    public string Feel { get; init; } = "You feel no different.";

    /// <summary>Harmful when taken: a poison.</summary>
    public bool Harmful { get; init; }
}

/// <summary>
/// A concept in the language of magic: an operation (enhance, strengthen, weaken, mimic), a property
/// (heat, life, weight...) or a magnitude. Its word is made fresh for each seed from the island's
/// sounds, unless it names its own.
/// </summary>
public sealed record SpellConceptDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    /// <summary>operation, property or magnitude.</summary>
    public required string Kind { get; init; }

    /// <summary>A fixed word, kept the same in every game.</summary>
    public string? Word { get; init; }

    /// <summary>For a property: the stat it moves on people and creatures.</summary>
    public Id Stat { get; init; }

    /// <summary>For a property: the stat it moves on things (sharpness for edge).</summary>
    public Id ItemStat { get; init; }

    /// <summary>For a property: true when more of it lowers the stat (vigour lowers fatigue).</summary>
    public bool Inverse { get; init; }

    /// <summary>For a property: how much one cast moves the stat before magnitude and skill.</summary>
    public double Amount { get; init; } = 10;

    /// <summary>For a magnitude: how many times the base effect, and the cost.</summary>
    public double Scale { get; init; } = 1;

    /// <summary>For a property: what the effect looks like, with {target}.</summary>
    public string? Effect { get; init; }

    /// <summary>For a property: what the equal reaction looks like, with {source}.</summary>
    public string? Reaction { get; init; }

    /// <summary>For a property: where its reaction is drawn from: surroundings (anyone nearby) or living (a living thing).</summary>
    public string Source { get; init; } = "surroundings";

    /// <summary>For a property: faiths or factions that frown on trading it, by deed name (life for life).</summary>
    public string? Deed { get; init; }
}
