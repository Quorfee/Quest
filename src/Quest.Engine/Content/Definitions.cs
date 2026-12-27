using Quest.Engine.Core;
using Quest.Engine.Packs;

namespace Quest.Engine.Content;

/// <summary>Anything a pack defines has a namespaced id.</summary>
public interface IDefinition
{
    Id Id { get; }
}

/// <summary>A block material: what the world is built from.</summary>
public sealed record MaterialDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    /// <summary>Blocks you cannot walk or see through.</summary>
    public bool Solid { get; init; } = true;

    public bool Liquid { get; init; }

    /// <summary>Solid but see-through, like glass or leaves.</summary>
    public bool Transparent { get; init; }

    public bool Diggable { get; init; } = true;

    /// <summary>False for things people make (planks, thatch, cobbles), which the recogniser treats as built.</summary>
    public bool Natural { get; init; } = true;

    /// <summary>How long a block takes to dig, in minutes, before tools and skill.</summary>
    public double Hardness { get; init; } = 1;

    /// <summary>The tool kind needed to dig it at all (<c>pick</c>), if any.</summary>
    public string? Tool { get; init; }

    /// <summary>How good that tool must be: 1 stone or flint, 2 bronze or iron, 3 steel.</summary>
    public int ToolTier { get; init; }

    /// <summary>The item you get from digging a block.</summary>
    public Id Yields { get; init; }

    /// <summary>Words the describer can use: "grey", "rough".</summary>
    public IReadOnlyList<string> Adjectives { get; init; } = [];

    /// <summary>How the block looks in the 3D view, as "#rrggbb". Grey if not given.</summary>
    public string? Colour { get; init; }
}

/// <summary>An item template. Behaviours are handler names with parameters.</summary>
public sealed record ItemDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    /// <summary>Nouns the parser accepts for it. The last word of the name is always included.</summary>
    public IReadOnlyList<string> Nouns { get; init; } = [];

    /// <summary>Words that tell it apart from similar things ("brass", "rusty").</summary>
    public IReadOnlyList<string> Adjectives { get; init; } = [];

    public string? Description { get; init; }

    /// <summary>Weight in kilograms.</summary>
    public double Weight { get; init; } = 1;

    public bool Portable { get; init; } = true;

    /// <summary>"some" for mass nouns ("some bread"); otherwise a or an is worked out.</summary>
    public string? Article { get; init; }

    /// <summary>The plural when English rules get it wrong ("loaves of bread", "knives").</summary>
    public string? Plural { get; init; }

    /// <summary>Behaviour handler name to its parameters, e.g. <c>container: { capacity: 10 }</c>.</summary>
    public IReadOnlyDictionary<string, Dictionary<string, string>> Behaviours { get; init; } =
        new Dictionary<string, Dictionary<string, string>>();

    /// <summary>Item stats (durability, sharpness, hardness, insulation...) on the common stat pipeline.</summary>
    public IReadOnlyDictionary<string, double> Stats { get; init; } = new Dictionary<string, double>();

    /// <summary>Per-instance variation: stat to how far each one made may differ either way.</summary>
    public IReadOnlyDictionary<string, double> Vary { get; init; } = new Dictionary<string, double>();

    /// <summary>Exists once in the world, tracked by identity; never made by recipes or spawned twice.</summary>
    public bool Unique { get; init; }

    /// <summary>What it's worth in the smallest coin, before where and from whom; 0 means nobody trades it.</summary>
    public double Value { get; init; }

    /// <summary>Where it is plentiful and cheap: settlement reasons (harbour, mine, farmland...) or island biomes (forest...).</summary>
    public IReadOnlyList<string> Sources { get; init; } = [];

    /// <summary>Effect ranges by name (<c>damage</c>, <c>warmth</c>), improved by the user's skill or attribute.</summary>
    public IReadOnlyDictionary<string, EffectDefinition> Effects { get; init; } = new Dictionary<string, EffectDefinition>();
}

/// <summary>How a skill or attribute improves an effect: added to the roll, or multiplying it.</summary>
public enum EffectMode
{
    Add,
    Multiply,
}

/// <summary>
/// An effect range, like a weapon's damage of 2 to 8. A roll in the range is then added to or multiplied
/// by the user's skill and attribute, and scaled by the item's condition.
/// </summary>
public sealed record EffectDefinition
{
    public double Min { get; init; }

    public double Max { get; init; }

    /// <summary>The skill that improves it (<c>melee</c>), if any.</summary>
    public Id Skill { get; init; }

    /// <summary>The attribute that improves it (<c>strength</c>), if any.</summary>
    public Id Attribute { get; init; }

    public EffectMode Mode { get; init; } = EffectMode.Add;

    /// <summary>
    /// Per ten skill levels and per point of attribute bonus: the amount added (default 1), or the
    /// fraction multiplied in (default 0.1).
    /// </summary>
    public double? Per { get; init; }

    /// <summary>An item stat that adds to the roll, such as <c>sharpness</c>.</summary>
    public Id Stat { get; init; }
}

/// <summary>What a verb expects after it.</summary>
public enum ObjectRule
{
    None,
    Optional,
    Required,
    Direction,
    Topic,
}

/// <summary>A verb the parser knows: its words, the handler that carries it out, and what it expects.</summary>
public sealed record VerbDefinition : IDefinition
{
    public required Id Id { get; init; }

    /// <summary>The sound effect a front end plays when it is done ("door", "steps"), if any.</summary>
    public string? Sound { get; init; }

    /// <summary>Words and phrases that mean this verb ("take", "pick up", "grab").</summary>
    public IReadOnlyList<string> Words { get; init; } = [];

    /// <summary>The verb handler name; defaults to the verb's own name in <c>base</c>.</summary>
    public string? Handler { get; init; }

    public ObjectRule Takes { get; init; } = ObjectRule.Optional;

    /// <summary>Takes no game time: save, undo, score.</summary>
    public bool Meta { get; init; }

    /// <summary>A hint shown when the player's command is not understood.</summary>
    public string? Usage { get; init; }

    /// <summary>Shown as a chip of its own on touch screens: look, inventory, wait.</summary>
    public bool Quick { get; init; }

    /// <summary>
    /// The things it is offered for as a chip, by tag: <c>any</c>, <c>carried</c>, <c>here</c>,
    /// <c>takeable</c>, <c>worn</c>, <c>person</c>, <c>feature</c>, <c>lit</c>, <c>unlit</c>,
    /// <c>open</c>, <c>shut</c>, or an item behaviour such as <c>edible</c> or <c>door</c>.
    /// </summary>
    public IReadOnlyList<string> For { get; init; } = [];

    /// <summary>The word before a second thing, when it takes one ("with" for unlock, "to" for give).</summary>
    public string? With { get; init; }

    /// <summary>The tags a second thing must have, as <see cref="For"/>.</summary>
    public IReadOnlyList<string> WithFor { get; init; } = [];
}

/// <summary>A named list of words: filler words, articles and the like.</summary>
public sealed record VocabularyDefinition : IDefinition
{
    public required Id Id { get; init; }

    public IReadOnlyList<string> Words { get; init; } = [];
}

/// <summary>A crafting recipe.</summary>
public sealed record RecipeDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required Id Makes { get; init; }

    public int Count { get; init; } = 1;

    /// <summary>Ingredient item ids (bare names are in the recipe's pack) to how many are used up.</summary>
    [PackIds]
    public IReadOnlyDictionary<string, int> Needs { get; init; } = new Dictionary<string, int>();

    /// <summary>A tool kind that must be carried but is not used up (<c>knife</c>).</summary>
    public string? Tool { get; init; }

    /// <summary>The least tool tier that will do: 1 stone or flint, 2 bronze or iron, 3 steel.</summary>
    public int ToolTier { get; init; }

    /// <summary>
    /// A workstation that must be at hand: an item with <c>workstation: { kinds: forge }</c> here or carried,
    /// a place tagged with it, or a recognised feature named for it (<c>fire</c>, <c>hearth</c>).
    /// </summary>
    public string? Station { get; init; }

    public Id Skill { get; init; }

    /// <summary>The least skill level needed to attempt it.</summary>
    public int MinSkill { get; init; }

    /// <summary>Unknown until learned: the player needs the <see cref="LearnedBy"/> fact.</summary>
    public bool Hidden { get; init; }

    /// <summary>The fact that teaches a hidden recipe, set by a book, a teacher or experiment.</summary>
    public Id LearnedBy { get; init; }

    /// <summary>
    /// The product inherits from its ingredients: its weight is theirs times <see cref="WeightFactor"/>,
    /// and their condition carries into its stats. Every made item's stats also reflect the crafter's skill.
    /// </summary>
    public bool Inherit { get; init; }

    public double WeightFactor { get; init; } = 1;

    public double Minutes { get; init; } = 10;
}
