using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;

namespace Quest.Engine.Skills;

/// <summary>
/// A skill that grows by use. The governing attributes set how fast it is learned and how far it
/// can go (high Dexterity makes lockpicking come quicker).
/// </summary>
public sealed record SkillDefinition : Content.IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    public IReadOnlyList<Id> GoverningStats { get; init; } = [];

    public double XpPerUse { get; init; } = 1.0;

    /// <summary>The tree it belongs to (warrior, thief, mage...), which groups skills when they are listed.</summary>
    public string Tree { get; init; } = "general";

    /// <summary>What a short description says the skill is for.</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>Perks along the skill's tree, each opened by a level in it.</summary>
    public IReadOnlyList<PerkDefinition> Perks { get; init; } = [];
}

/// <summary>
/// A perk: a lasting edge opened by reaching a level in a skill (and any perks before it in the tree).
/// Stats are permanent ledger modifiers; bonuses are named numbers the engine's systems ask for, such as
/// <c>melee-hit</c> or <c>sneak</c>.
/// </summary>
public sealed record PerkDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    /// <summary>The level in its skill that opens it.</summary>
    public int Level { get; init; } = 5;

    /// <summary>Perks that must be held first.</summary>
    public IReadOnlyList<Id> Requires { get; init; } = [];

    /// <summary>Lowest attribute values needed, by stat.</summary>
    public IReadOnlyDictionary<string, double> Needs { get; init; } = new Dictionary<string, double>();

    public string Description { get; init; } = string.Empty;

    /// <summary>Stats changed for good when the perk is taken.</summary>
    public IReadOnlyDictionary<string, double> Stats { get; init; } = new Dictionary<string, double>();

    /// <summary>Named bonuses the engine's systems read.</summary>
    public IReadOnlyDictionary<string, double> Bonuses { get; init; } = new Dictionary<string, double>();
}

/// <summary>Raised when practice takes a skill to a new level.</summary>
public sealed record SkillImproved(EntityId Entity, Id Skill, int Level) : GameEvent;

public static class SkillMath
{
    public const int MaxLevel = 100;
    internal const double Epsilon = 1e-9;

    /// <summary>Experience needed to reach a level: 5 × level², so early levels come quickly.</summary>
    public static double XpForLevel(int level) => 5.0 * level * level;

    public static int LevelFor(double xp) => Math.Min(MaxLevel, (int)Math.Floor(Math.Sqrt(Math.Max(0, xp) / 5.0) + Epsilon));

    /// <summary>Learning speed from the average governing attribute: ×1 at 10, ×2 at 20, never below ×0.25.</summary>
    public static double LearningRate(double attribute) => Math.Clamp(attribute / 10.0, 0.25, 3.0);

    /// <summary>The highest level attributes allow: 40 + 3 per point, so an average 10 caps at 70.</summary>
    public static int Cap(double attribute) => Math.Clamp(40 + (int)Math.Floor(3 * attribute), 0, MaxLevel);
}

/// <summary>Skill levels, practice and attribute gating.</summary>
public sealed class SkillService(Ledger.Ledger ledger, StatService stats, IReadOnlyDictionary<Id, SkillDefinition> skills)
{
    public IReadOnlyDictionary<Id, SkillDefinition> Definitions { get; } = skills;

    public int Level(EntityId entity, Id skill) =>
        SkillMath.LevelFor(ledger.World[entity].Skills.GetValueOrDefault(skill));

    public double GoverningAttribute(EntityId entity, Id skill)
    {
        var definition = Definition(skill);
        return definition.GoverningStats.Count == 0
            ? 10
            : definition.GoverningStats.Average(stat => stats.Value(entity, stat));
    }

    public int Cap(EntityId entity, Id skill) => SkillMath.Cap(GoverningAttribute(entity, skill));

    /// <summary>
    /// Records a use of the skill. Harder tasks teach more; experience stops at the attribute cap.
    /// Returns the new level.
    /// </summary>
    public int Practise(EntityId entity, Id skill, double difficulty = 1.0, Cause? cause = null)
    {
        var definition = Definition(skill);
        var attribute = GoverningAttribute(entity, skill);
        var current = ledger.World[entity].Skills.GetValueOrDefault(skill);
        var ceiling = SkillMath.XpForLevel(SkillMath.Cap(attribute) + 1) - 0.001;
        var gain = Math.Min(definition.XpPerUse * Math.Max(0, difficulty) * SkillMath.LearningRate(attribute), Math.Max(0, ceiling - current));
        var before = SkillMath.LevelFor(current);
        ledger.GainXp(entity, skill, gain, cause ?? Cause.Of($"practising {definition.Name}"));
        var after = SkillMath.LevelFor(current + gain);
        if (after > before)
        {
            ledger.World.Events.Publish(new SkillImproved(entity, skill, after));
        }

        return after;
    }

    private SkillDefinition Definition(Id skill) =>
        Definitions.TryGetValue(skill, out var definition) ? definition : throw new KeyNotFoundException($"Unknown skill '{skill}'.");
}
