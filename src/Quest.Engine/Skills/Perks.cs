using System.Globalization;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;

namespace Quest.Engine.Skills;

/// <summary>Raised when someone takes a perk.</summary>
public sealed record PerkTaken(EntityId Entity, Id Perk) : GameEvent;

/// <summary>
/// Perks along the skill trees. The player earns a perk to choose for every five levels gained in any
/// skill, and picks from those their levels have opened. Everyone else simply has the perks their
/// levels have reached, so a veteran guard fights like one without anyone choosing for them.
/// </summary>
public sealed class PerkService(Ledger.Ledger ledger, SkillService skills, StatService stats)
{
    /// <summary>The property holding the perks a player has chosen, comma separated.</summary>
    public static readonly Id PerksProp = Id.Of("base", "perks");

    /// <summary>Levels in a skill per perk earned.</summary>
    public const int LevelsPerPerk = 5;

    private readonly Dictionary<Id, (PerkDefinition Perk, SkillDefinition Skill)> _perks =
        skills.Definitions.Values.SelectMany(s => s.Perks.Select(p => (p, s))).ToDictionary(x => x.p.Id, x => (x.p, x.s));

    public IEnumerable<(PerkDefinition Perk, SkillDefinition Skill)> All => _perks.Values;

    public (PerkDefinition Perk, SkillDefinition Skill)? Find(Id perk) => _perks.TryGetValue(perk, out var found) ? found : null;

    /// <summary>Perks the entity holds: chosen ones for the player, earned ones for anyone else.</summary>
    public IReadOnlyList<PerkDefinition> Held(EntityId entity)
    {
        var being = ledger.World[entity];
        if (being.Kind == EntityKind.Player)
        {
            return [.. Chosen(being).Select(id => _perks.GetValueOrDefault(id).Perk).OfType<PerkDefinition>()];
        }

        var held = new List<PerkDefinition>();
        var added = true;
        while (added)
        {
            added = false;
            foreach (var (perk, skill) in _perks.Values)
            {
                if (!held.Contains(perk) && Opened(entity, perk, skill, held))
                {
                    held.Add(perk);
                    added = true;
                }
            }
        }

        return held;
    }

    public bool Has(EntityId entity, Id perk) => Held(entity).Any(p => p.Id == perk);

    /// <summary>The sum of a named bonus over every perk held: what systems ask for ("melee-hit").</summary>
    public double Bonus(EntityId entity, string name) =>
        Held(entity).Sum(p => p.Bonuses.GetValueOrDefault(name));

    /// <summary>Perks earned by levels so far: one for every five levels in each skill.</summary>
    public int Earned(EntityId entity) =>
        ledger.World[entity].Skills.Keys.Sum(s => skills.Definitions.ContainsKey(s) ? skills.Level(entity, s) / LevelsPerPerk : 0);

    /// <summary>Perks earned but not yet chosen.</summary>
    public int Unspent(EntityId entity) => Math.Max(0, Earned(entity) - Chosen(ledger.World[entity]).Count);

    /// <summary>Perks the entity could take now, its levels and earlier perks allowing.</summary>
    public IReadOnlyList<(PerkDefinition Perk, SkillDefinition Skill)> Available(EntityId entity)
    {
        var held = Held(entity);
        return [.. _perks.Values.Where(x => !held.Contains(x.Perk) && Opened(entity, x.Perk, x.Skill, held))
            .OrderBy(x => x.Skill.Tree, StringComparer.Ordinal).ThenBy(x => x.Perk.Level).ThenBy(x => x.Perk.Name, StringComparer.Ordinal)];
    }

    /// <summary>Why the entity can't take a perk now, or null if it can.</summary>
    public string? WhyNot(EntityId entity, Id perk)
    {
        if (Find(perk) is not var (definition, skill))
        {
            return "There is no such perk.";
        }

        var held = Held(entity);
        if (held.Contains(definition))
        {
            return $"You already have {definition.Name}.";
        }

        if (skills.Level(entity, skill.Id) < definition.Level)
        {
            return $"{Capitalise(definition.Name)} needs {skill.Name} {definition.Level.ToString(CultureInfo.InvariantCulture)}; you have {skills.Level(entity, skill.Id).ToString(CultureInfo.InvariantCulture)}.";
        }

        if (definition.Requires.FirstOrDefault(r => held.All(h => h.Id != r)) is { IsEmpty: false } missing)
        {
            return $"{Capitalise(definition.Name)} builds on {_perks.GetValueOrDefault(missing).Perk?.Name ?? missing.Name}, which you haven't taken.";
        }

        foreach (var (stat, least) in definition.Needs)
        {
            var id = Id.Qualify(stat, "base");
            if (stats.Value(entity, id) < least)
            {
                return $"{Capitalise(definition.Name)} needs {stats.Catalogue[id].Name} of at least {least.ToString(CultureInfo.InvariantCulture)}.";
            }
        }

        return Unspent(entity) <= 0
            ? "You have no perk to spend. Every five levels in a skill earns one."
            : null;
    }

    /// <summary>Takes a perk: records the choice and applies its lasting stat changes.</summary>
    public void Take(EntityId entity, Id perk, Cause cause)
    {
        var (definition, _) = _perks[perk];
        var chosen = Chosen(ledger.World[entity]).Append(perk).Select(p => p.ToString());
        ledger.SetProperty(entity, PerksProp, string.Join(',', chosen), cause);
        foreach (var (stat, amount) in definition.Stats)
        {
            ledger.Adjust(entity, Id.Qualify(stat, "base"), amount, cause with { Text = $"the {definition.Name} perk" });
        }

        ledger.World.Events.Publish(new PerkTaken(entity, perk));
    }

    private static List<Id> Chosen(Entity being) =>
        being.Property(PerksProp) is { Length: > 0 } list ? [.. list.Split(',').Select(Id.Parse)] : [];

    private bool Opened(EntityId entity, PerkDefinition perk, SkillDefinition skill, IReadOnlyList<PerkDefinition> held) =>
        skills.Level(entity, skill.Id) >= perk.Level
        && perk.Requires.All(r => held.Any(h => h.Id == r))
        && perk.Needs.All(n => stats.Value(entity, Id.Qualify(n.Key, "base")) >= n.Value);

    private static string Capitalise(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
