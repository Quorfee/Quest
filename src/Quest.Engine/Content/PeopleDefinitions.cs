using Quest.Engine.Core;

namespace Quest.Engine.Content;

/// <summary>Something an NPC knows and can tell you about.</summary>
public sealed record KnowledgeDefinition
{
    /// <summary>A short id for the topic, lower-case with hyphens.</summary>
    public required string Topic { get; init; }

    /// <summary>Words the player might use to ask about it.</summary>
    public IReadOnlyList<string> Keywords { get; init; } = [];

    /// <summary>What they say, in plain form; their voice is added around it.</summary>
    public required string Says { get; init; }

    /// <summary>A fact set for the player when they hear it (drives quests).</summary>
    public Id Sets { get; init; }
}

/// <summary>The first NPC layer: body, lifespan, senses, base stats.</summary>
public sealed record SpeciesDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    public IReadOnlyDictionary<string, double> Stats { get; init; } = new Dictionary<string, double>();

    public int Lifespan { get; init; } = 70;
}

/// <summary>The second NPC layer: homeland, naming, greetings, beliefs.</summary>
public sealed record CultureDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    /// <summary>Name syllables: a name is one start, maybe a middle, and one end.</summary>
    public IReadOnlyList<string> NameStarts { get; init; } = [];

    public IReadOnlyList<string> NameMiddles { get; init; } = [];

    public IReadOnlyList<string> NameEnds { get; init; } = [];

    public IReadOnlyList<string> Greetings { get; init; } = ["Good day."];

    public IReadOnlyList<string> Farewells { get; init; } = ["Farewell."];

    /// <summary>Lines of personal history, with {place} and {relative} filled in.</summary>
    public IReadOnlyList<string> Histories { get; init; } = [];

    public IReadOnlyDictionary<string, double> Stats { get; init; } = new Dictionary<string, double>();
}

/// <summary>The third NPC layer: work, schedule, tools, what they notice.</summary>
public sealed record OccupationDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    /// <summary>What they are seen doing ("sweeping flour from the step").</summary>
    public IReadOnlyList<string> Doing { get; init; } = [];

    public IReadOnlyList<KnowledgeDefinition> Knowledge { get; init; } = [];

    public IReadOnlyDictionary<string, double> Stats { get; init; } = new Dictionary<string, double>();

    /// <summary>Skill id to starting level.</summary>
    public IReadOnlyDictionary<string, int> Skills { get; init; } = new Dictionary<string, int>();

    public IReadOnlyList<Id> Items { get; init; } = [];
}

/// <summary>A particular NPC placed in the story. Anything left out is generated from the layers.</summary>
public sealed record NpcDefinition : IDefinition
{
    public required Id Id { get; init; }

    public string? Name { get; init; }

    public required Id Species { get; init; }

    public required Id Culture { get; init; }

    public required Id Occupation { get; init; }

    /// <summary>The place they start in.</summary>
    public required Id Place { get; init; }

    /// <summary>he, she or they.</summary>
    public string Pronoun { get; init; } = "they";

    public string? Description { get; init; }

    /// <summary>Leaning name (brave, generous, pious, chatty...) to strength 0-1; others are rolled.</summary>
    public IReadOnlyDictionary<string, double> Leanings { get; init; } = new Dictionary<string, double>();

    public IReadOnlyList<KnowledgeDefinition> Knowledge { get; init; } = [];

    public IReadOnlyList<Id> Items { get; init; } = [];

    public IReadOnlyList<string> Doing { get; init; } = [];
}

/// <summary>An animal or monster.</summary>
public sealed record CreatureDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    public IReadOnlyList<string> Nouns { get; init; } = [];

    public IReadOnlyList<string> Adjectives { get; init; } = [];

    public string? Description { get; init; }

    public IReadOnlyDictionary<string, double> Stats { get; init; } = new Dictionary<string, double>();

    /// <summary>Per-instance variation: stat to how far each one may differ either way, so no two bears are identical.</summary>
    public IReadOnlyDictionary<string, double> Vary { get; init; } = new Dictionary<string, double>();

    /// <summary>Damage dice for its attack, e.g. 1d6.</summary>
    public string Attack { get; init; } = "1d4";

    /// <summary>How its attack reads ("The wolf snaps at your leg").</summary>
    public IReadOnlyList<string> AttackText { get; init; } = [];

    public bool Hostile { get; init; } = true;

    /// <summary>Places it starts in.</summary>
    public IReadOnlyList<Id> Places { get; init; } = [];

    /// <summary>Items it drops when beaten.</summary>
    public IReadOnlyList<Id> Loot { get; init; } = [];

    /// <summary>A fact set for the player when it is defeated.</summary>
    public Id Defeated { get; init; }

    public string? Doing { get; init; }
}

/// <summary>A family of phrase variants that give NPCs their voice, chosen by leaning and kept fresh by cooldowns.</summary>
public sealed record PhraseDefinition : IDefinition
{
    public required Id Id { get; init; }

    /// <summary>opener, again, unknown, greeting-extra, remark.</summary>
    public required string Use { get; init; }

    /// <summary>Only for NPCs with this leaning (chatty, terse, generous...), or anyone if empty.</summary>
    public string? Leaning { get; init; }

    /// <summary>Only in this weather (for remarks in passing).</summary>
    public Id Weather { get; init; }

    public IReadOnlyList<string> Variants { get; init; } = [];
}

/// <summary>A quest: stages unlocked by facts, each worth points.</summary>
public sealed record QuestDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    public IReadOnlyList<QuestStageDefinition> Stages { get; init; } = [];
}

public sealed record QuestStageDefinition
{
    public required string Id { get; init; }

    /// <summary>Shown when the stage is reached.</summary>
    public string? Text { get; init; }

    public int Points { get; init; }

    /// <summary>Conditions, all needed: <c>fact: pack:id</c>, <c>has: pack:item</c>, <c>not-fact: pack:id</c>, <c>in: pack:place</c>, <c>gave: pack:item</c> (handed to anyone), <c>stage: other-stage</c>.</summary>
    public IReadOnlyList<Dictionary<string, string>> When { get; init; } = [];

    /// <summary>Ends the story when reached.</summary>
    public bool Ends { get; init; }
}
