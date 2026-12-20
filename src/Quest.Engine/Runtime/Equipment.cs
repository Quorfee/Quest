using System.Globalization;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;

namespace Quest.Engine.Runtime;

/// <summary>
/// What people wear and wield: slots, armour that turns blows and wears as it does, and what worn or
/// wielded things give their wearer (a cloak's warmth, an enchanted ring's agility) as ledger
/// modifiers that last only while the thing is on.
/// </summary>
public sealed class Equipment(GameSession game)
{
    public static readonly Id ArmourStat = Id.Of("base", "armour");

    /// <summary>What an enchantment gives the wearer: "agility:1,strength:2".</summary>
    public static readonly Id Grants = Id.Of("base", "grants");

    /// <summary>The word an enchantment left on a thing ("keen", "warded"), shown when it is examined.</summary>
    public static readonly Id Enchanted = Id.Of("base", "enchanted");

    private static readonly Id ArmourSkill = Id.Of("base", "armour");

    /// <summary>Most of a blow armour can ever turn.</summary>
    public const double MostTurned = 0.8;

    /// <summary>Body slots, in the order EQUIPMENT lists them. A wearable's <c>slot</c> names one.</summary>
    public static IReadOnlyList<string> Slots { get; } = ["head", "neck", "shoulders", "body", "hands", "finger", "legs", "feet", "off-hand"];

    public IEnumerable<Entity> Worn(Entity who) => game.Items.Contents(who).Where(i => i.Flag(Props.Worn));

    public Entity? Wielded(Entity who) => game.Items.Contents(who).FirstOrDefault(i => i.Flag(Props.Wielded));

    public string? SlotOf(Entity item) => game.Items.Parameters(item, "wearable").GetValueOrDefault("slot");

    /// <summary>The weapon someone fights with when they don't say: what they wield, else their best.</summary>
    public Entity? Weapon(Entity who) =>
        Wielded(who) is { } wielded && game.Items.Has(wielded, "weapon") && !game.Items.IsBroken(wielded)
            ? wielded
            : game.Items.AllCarried(who).Where(i => game.Items.Has(i, "weapon") && !game.Items.IsBroken(i))
                .OrderByDescending(i => Dice.Average(game.Items.Parameters(i, "weapon").GetValueOrDefault("damage", "1d2")))
                .ThenByDescending(i => i.Id.Value)
                .FirstOrDefault();

    /// <summary>Puts on a wearable, giving the wearer what it grants. Says why not, or null when done.</summary>
    public string? PutOn(Entity who, Entity item, Cause cause)
    {
        if (item.Flag(Props.Worn))
        {
            return "You're already wearing it.";
        }

        if (SlotOf(item) is { } slot && Worn(who).FirstOrDefault(i => SlotOf(i) == slot) is { } other)
        {
            return $"You're already wearing {game.Items.Definite(other)} there.";
        }

        if (SlotOf(item) == "off-hand" && Wielded(who) is { } held && game.Items.Parameters(held, "weapon").GetValueOrDefault("hands") == "2")
        {
            return $"You need both hands for {game.Items.Definite(held)}.";
        }

        game.Ledger.SetFlag(item.Id, Props.Worn, true, cause);
        Grant(who, item, $"wearing {game.Items.Definite(item)}", "wearable");
        return null;
    }

    /// <summary>Takes a weapon in hand, putting away whatever was held before.</summary>
    public void Wield(Entity who, Entity item, Cause cause)
    {
        if (Wielded(who) is { } previous && previous != item)
        {
            TakeOff(who, previous, cause);
        }

        if (game.Items.Parameters(item, "weapon").GetValueOrDefault("hands") == "2"
            && Worn(who).FirstOrDefault(i => SlotOf(i) == "off-hand") is { } shield)
        {
            TakeOff(who, shield, cause);
        }

        game.Ledger.SetFlag(item.Id, Props.Wielded, true, cause);
        Grant(who, item, $"wielding {game.Items.Definite(item)}", "weapon");
    }

    /// <summary>Takes off or puts away a thing, ending everything it gave its wearer.</summary>
    public void TakeOff(Entity who, Entity item, Cause cause)
    {
        game.Ledger.SetFlag(item.Id, Props.Worn, false, cause);
        game.Ledger.SetFlag(item.Id, Props.Wielded, false, cause);
        foreach (var modifier in who.Stats.Modifiers.Where(m => m.Source == item.Id).ToList())
        {
            game.Ledger.RemoveModifier(who.Id, modifier.Id, cause);
        }
    }

    /// <summary>How much of a blow someone's armour turns: worn armour by condition, their own hide, and skill.</summary>
    public double Protection(Entity who)
    {
        var points = Worn(who).Sum(i => game.Stats.Value(i.Id, ArmourStat) * (0.5 + (0.5 * game.Items.Condition(i))))
            + (game.Stats.Catalogue.Contains(ArmourStat) ? game.Stats.Value(who.Id, ArmourStat) : 0);
        if (points <= 0)
        {
            return 0;
        }

        var skill = game.Content.Skills.ContainsKey(ArmourSkill) ? game.Skills.Level(who.Id, ArmourSkill) / 200.0 : 0;
        return Math.Min(MostTurned, (points / 100.0) * (1 + skill + game.Perks.Bonus(who.Id, "armour")));
    }

    /// <summary>
    /// Takes a blow: armour turns part of it and a struck piece wears. Returns the damage that gets
    /// through, and the piece that broke, if one did.
    /// </summary>
    public (int Damage, Entity? Broke) Absorb(Entity who, int damage, Cause cause, string style = "slash")
    {
        // A mace's weight comes through mail; a point finds the gaps; an edge meets the armour full on.
        var turned = Protection(who) * style switch { "blunt" => 0.6, "thrust" => 0.8, _ => 1.0 };
        if (turned <= 0)
        {
            return (damage, null);
        }

        var through = Math.Max(1, (int)Math.Round(damage * (1 - turned)));
        var pieces = Worn(who).Where(i => game.Stats.Value(i.Id, ArmourStat) > 0 && !game.Items.IsBroken(i)).ToList();
        Entity? broke = null;
        if (pieces.Count > 0)
        {
            var struck = pieces[game.Random.Next(pieces.Count)];
            if (game.Items.Wear(struck, damage - through, cause))
            {
                broke = struck;
            }
        }

        if (game.Content.Skills.ContainsKey(ArmourSkill) && pieces.Count > 0)
        {
            game.Skills.Practise(who.Id, ArmourSkill, cause: cause);
        }

        return (through, broke);
    }

    /// <summary>The stats a thing gives whoever wears or wields it: its behaviour's own and its enchantment's.</summary>
    public IEnumerable<(Id Stat, double Amount)> GrantsOf(Entity item, string behaviour)
    {
        foreach (var (key, value) in game.Items.Parameters(item, behaviour).Where(p => p.Key is not ("slot" or "damage" or "style" or "hands" or "range")))
        {
            var stat = Id.Qualify(key, "base");
            if (game.Stats.Catalogue.Contains(stat) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount))
            {
                yield return (stat, amount);
            }
        }

        foreach (var grant in (item.Property(Grants) ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = grant.LastIndexOf(':');
            if (colon > 0 && Id.TryParse(grant[..colon], out var stat) && game.Stats.Catalogue.Contains(stat)
                && double.TryParse(grant[(colon + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var amount))
            {
                yield return (stat, amount);
            }
        }
    }

    private void Grant(Entity who, Entity item, string why, string behaviour)
    {
        foreach (var (stat, amount) in GrantsOf(item, behaviour))
        {
            game.Ledger.Adjust(who.Id, stat, amount, new Cause(why, Id.Of("base", "worn"), who.Id), Duration.Permanent, source: item.Id);
        }
    }

    /// <summary>A line on how well protected someone is, for EQUIPMENT.</summary>
    public string ProtectionSentence(Entity who)
    {
        var turned = Protection(who);
        return turned switch
        {
            <= 0 => "You have no armour on.",
            < 0.15 => "Your armour takes the edge off a blow.",
            < 0.35 => $"Your armour turns about {Percent(turned)} of a blow.",
            < 0.6 => $"Your armour turns about {Percent(turned)} of a blow. You feel well protected.",
            _ => $"Your armour turns about {Percent(turned)} of a blow. Little gets through.",
        };
    }

    private static string Percent(double fraction) => $"{(int)Math.Round(fraction * 10) * 10}%";
}
