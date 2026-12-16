using Quest.Engine.Core;

namespace Quest.Engine.Parsing;

/// <summary>
/// One noun in a command, boiled down: its head noun, the adjectives that tell it apart, and any
/// pronoun or slot hint ("in my left hand").
/// </summary>
public sealed record NounItem(string Head, IReadOnlyList<string> Adjectives, string Text)
{
    public string? Pronoun { get; init; }

    public string? SlotHint { get; init; }

    public bool IsPronoun => Pronoun is not null;

    public override string ToString() => Text;
}

/// <summary>A noun phrase: one or more items, or "all", optionally "except" some.</summary>
public sealed record NounPhrase(IReadOnlyList<NounItem> Items, bool All = false)
{
    public IReadOnlyList<NounItem> Except { get; init; } = [];

    public bool IsSingle => !All && Items.Count == 1;

    public string Text => All
        ? "everything" + (Except.Count > 0 ? " except " + string.Join(" and ", Except) : string.Empty)
        : string.Join(" and ", Items);

    public override string ToString() => Text;
}

/// <summary>A preposition and its noun phrase: "in the chest", "with the axe".</summary>
public sealed record PrepositionPhrase(string Preposition, NounPhrase Noun);

/// <summary>
/// Every command reduced to a verb, an object, an instrument and modifiers before the game acts on
/// it. "I would like to impale the goblin with the rusty axe in my left hand" becomes hit goblin with
/// axe, with "impale" kept as the manner and "left hand" as a hint.
/// </summary>
public sealed record CommandFrame(Id Verb, string VerbWord)
{
    public NounPhrase? DirectObject { get; init; }

    public IReadOnlyList<PrepositionPhrase> Prepositions { get; init; } = [];

    public Direction? Direction { get; init; }

    /// <summary>Free text after "about": the topic of a conversation.</summary>
    public string? Topic { get; init; }

    /// <summary>Hints that don't change what is meant, such as which hand.</summary>
    public IReadOnlyList<string> Hints { get; init; } = [];

    /// <summary>The words as typed, for "again" and for echoing back.</summary>
    public string Text { get; init; } = string.Empty;

    /// <summary>The thing used: "with the axe", "using the knife".</summary>
    public NounPhrase? Instrument => Find("with", "using");

    /// <summary>Where or to whom: "in the chest", "to the miller", "from the sack".</summary>
    public PrepositionPhrase? Indirect =>
        Prepositions.FirstOrDefault(p => p.Preposition is not ("with" or "using"));

    public NounPhrase? Find(params string[] prepositions) =>
        Prepositions.FirstOrDefault(p => prepositions.Contains(p.Preposition))?.Noun;
}

/// <summary>What the parser made of one command: a frame, or a message saying what went wrong.</summary>
public sealed record ParseResult(CommandFrame? Frame, string? Error)
{
    public static ParseResult Ok(CommandFrame frame) => new(frame, null);

    public static ParseResult Fail(string error) => new(null, error);

    public bool Succeeded => Frame is not null;
}
