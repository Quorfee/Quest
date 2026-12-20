using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;

namespace Quest.Engine.Runtime;

/// <summary>A spell as spoken: an operation on a property, at a magnitude.</summary>
public sealed record Spell(SpellConceptDefinition Operation, SpellConceptDefinition Property, SpellConceptDefinition? Magnitude)
{
    public double Scale => Magnitude?.Scale ?? 1;
}

/// <summary>
/// Natural magic, which only enhances, strengthens, weakens or mimics what is already there and never
/// makes anything from nothing. Every effect has an equal reaction drawn from somewhere: heat from the
/// surroundings, life from a living thing. If nothing suitable is near, the reaction falls on the
/// caster. Effect and reaction are written as paired ledger entries with one cause.
/// </summary>
public sealed class Magic(GameSession game)
{
    private static readonly Id Spellcraft = Id.Of("base", "spellcraft");

    /// <summary>Reads spoken words as a spell. Returns the spell, or why the words aren't one.</summary>
    public (Spell? Spell, string? Problem) Parse(IEnumerable<string> words)
    {
        var concepts = new List<SpellConceptDefinition>();
        foreach (var word in words)
        {
            if (game.Knowledge.Meaning(word) is not { } concept)
            {
                return (null, $"Nothing stirs. \"{Text.Capitalise(word)}\" is no word of power.");
            }

            concepts.Add(concept);
        }

        var operation = concepts.FirstOrDefault(c => c.Kind == "operation");
        var property = concepts.FirstOrDefault(c => c.Kind == "property");
        var magnitude = concepts.FirstOrDefault(c => c.Kind == "magnitude");
        if (operation is null || property is null || concepts.Count > 3)
        {
            return (null, "The words hang in the air and go nowhere. A spell needs a working (to enhance, strengthen, weaken or mimic) and a property to work on.");
        }

        return (new Spell(operation, property, magnitude), null);
    }

    /// <summary>What casting costs in fatigue: more for greater magnitudes and lasting workings, less with skill and perks.</summary>
    public double Cost(Entity caster, Spell spell)
    {
        var lasting = spell.Operation.Id.Name is "strengthen" or "mimic" ? 2.5 : 1;
        return Math.Round(10 * spell.Scale * lasting * Math.Max(0.3, 1 + game.Perks.Bonus(caster.Id, "spell-cost")));
    }

    /// <summary>
    /// Casts a spell on a target, drawing the reaction from a source (named, or the nearest suitable).
    /// Says what happens; returns false if the spell didn't take.
    /// </summary>
    public bool Cast(ActionContext c, Spell spell, Entity target, Entity? source)
    {
        var caster = c.Actor;
        var property = spell.Property;
        var targetIsItem = target.Kind == EntityKind.Item;
        var stat = targetIsItem ? property.ItemStat : property.Stat;
        if (stat.IsEmpty || !game.Stats.Catalogue.Contains(stat))
        {
            c.Fail($"There is no {property.Name} in {Name(target)} for magic to work on.");
            return false;
        }

        // Magic never makes from nothing: an item must already have some of the property.
        if (targetIsItem && game.Stats.Value(target.Id, stat) <= 0 && spell.Operation.Id.Name != "weaken")
        {
            c.Fail($"Magic only works on what is already there, and {Name(target)} has no {property.Name} to work on.");
            return false;
        }

        var cost = Cost(caster, spell);
        if (game.Stats.Value(caster.Id, CoreStats.Fatigue) + cost > 100)
        {
            c.Fail("You are too spent to cast anything. Rest first.");
            return false;
        }

        var cause = c.Cause($"you cast {spell.Operation.Name} {property.Name} on {Name(target)}");
        var level = game.Content.Skills.ContainsKey(Spellcraft) ? game.Skills.Level(caster.Id, Spellcraft) : 0;
        var lasting = spell.Operation.Id.Name is "strengthen" or "mimic";
        var roll = game.Random.Next(1, 21) + game.Stats.Bonus(caster.Id, Id.Of("base", "focus")) + (level / 5);
        var difficulty = 6 + (int)(3 * spell.Scale) + (lasting ? 4 : 0);
        if (game.Content.Skills.ContainsKey(Spellcraft))
        {
            game.Skills.Practise(caster.Id, Spellcraft, spell.Scale * (lasting ? 2 : 1), cause);
        }

        c.Ledger.Adjust(caster.Id, CoreStats.Fatigue, roll >= difficulty ? cost : cost / 2, cause);
        c.Elapsed = TimeSpan.FromMinutes(1);
        if (roll < difficulty)
        {
            c.Say("You speak the words, but your focus slips and the working comes apart in your hands.");
            return false;
        }

        // How much: the property's amount, the magnitude, the caster's Power and skill.
        var power = game.Stats.Value(caster.Id, Id.Of("base", "power")) / 10.0;
        var amount = property.Amount * spell.Scale * power * (1 + (level / 50.0));
        var sign = spell.Operation.Id.Name == "weaken" ? -1 : 1;
        var delta = (property.Inverse && !targetIsItem ? -1 : 1) * sign * amount;

        // Life works backwards on the dead: there is none in them to draw, and life poured in burns them.
        var burns = false;
        if (property.Source == "living" && game.People.CreatureOf(target) is { Undead: true })
        {
            if (sign < 0)
            {
                c.Say($"You reach for the life in {Name(target)} and find none. The dead have nothing to give.");
                return false;
            }

            burns = true;
        }

        // Mimic: borrow the property from a named source, as far as it has more of it than the target.
        if (spell.Operation.Id.Name == "mimic")
        {
            if (source is null)
            {
                c.Fail("To mimic, name what to take it from: CAST ... ON THE SWORD FROM THE AXE.");
                return false;
            }

            var sourceStat = source.Kind == EntityKind.Item ? property.ItemStat : property.Stat;
            var gap = sourceStat.IsEmpty || !game.Stats.Catalogue.Contains(sourceStat) ? 0 : game.Stats.Value(source.Id, sourceStat) - game.Stats.Value(target.Id, stat);
            if (gap <= 0)
            {
                c.Say($"{Text.Capitalise(Name(source))} has no more {property.Name} than {Name(target)}; there is nothing to borrow.");
                return false;
            }

            delta = Math.Min(gap, amount * 2) * (property.Inverse && !targetIsItem ? -1 : 1);
            Shift(target, stat, delta, cause, TimeSpan.FromHours(1));
            Shift(source, sourceStat, -delta, cause, TimeSpan.FromHours(1));
            c.Say(Fill(property.Effect, target, source) + " " + Fill(property.Reaction, target, source));
            Learned(caster, spell, cause);
            Witnessed(c, property, source, cause);
            return true;
        }

        source ??= Source(caster, target, property);
        if (burns)
        {
            // The price is paid as ever; the dead take it as a wound.
            Shift(target, stat, -delta, cause, null);
            if (source is not null && source != target && !property.Stat.IsEmpty)
            {
                Shift(source, property.Stat, -delta, cause, lasting ? null : TimeSpan.FromHours(2));
            }

            c.Say($"Life pours into {Name(target)} and sears it like fire; the dead cannot hold it."
                + (source is null || source == target ? "" : source == caster ? " The price is taken from you." : " " + Fill(property.Reaction, target, source)));
            Learned(caster, spell, cause);
            CombatSystem.AfterHarm(c, target);
            CombatSystem.CheckDeath(game, c.Output, "The working takes more than you have to give. The world goes dark.");
            return true;
        }

        Shift(target, stat, delta, cause, lasting ? null : TimeSpan.FromHours(2));
        var reactionText = property.Reaction;
        if (source is null)
        {
            // Drawn from the land itself: the air cools, the ground warms. Nothing to record but the telling.
            reactionText = sign > 0 ? property.Reaction : "{Source} warms as what you took returns to it.";
            c.Say(Fill(sign > 0 ? property.Effect : Weakened(property), target, null) + " " + Fill(reactionText, target, null));
        }
        else if (source == target)
        {
            Shift(target, stat, -delta, cause, lasting ? null : TimeSpan.FromHours(2));
            c.Say($"The working gathers, but with nothing else near to draw on it feeds on {Name(target)} and comes to nothing.");
        }
        else
        {
            var sourceStat = source.Kind == EntityKind.Item ? property.ItemStat : property.Stat;
            if (!sourceStat.IsEmpty && game.Stats.Catalogue.Contains(sourceStat))
            {
                Shift(source, sourceStat, -delta, cause, lasting ? null : TimeSpan.FromHours(2));
            }

            var self = source == caster && target != caster;
            c.Say(Fill(sign > 0 ? property.Effect : Weakened(property), target, source) + " "
                + (self && sign > 0 ? $"With nothing else near to draw on, the price is taken from you." : Fill(sign > 0 ? property.Reaction : Returned(property), target, source)));
            Witnessed(c, property, source, cause);
        }

        Learned(caster, spell, cause);
        if (target.Kind is EntityKind.Npc or EntityKind.Creature && target != caster)
        {
            CombatSystem.AfterHarm(c, target);
        }

        if (source is { Kind: EntityKind.Npc or EntityKind.Creature } drawn && drawn != caster)
        {
            CombatSystem.AfterHarm(c, drawn);
        }

        CombatSystem.CheckDeath(game, c.Output, "The working takes more than you have to give. The world goes dark.");
        return true;
    }

    /// <summary>
    /// Where a reaction comes from. Living properties take from another living thing here (a creature,
    /// a person, a plant you carry), else from the caster. Surroundings give heat and the like freely
    /// outdoors (null means the land itself); things' properties come from another thing here.
    /// </summary>
    public Entity? Source(Entity caster, Entity target, SpellConceptDefinition property)
    {
        var place = game.PlaceOf(caster);
        var others = place is null ? [] : game.BeingsIn(place).Where(b => b != caster && b != target && !b.Flag(Props.Dead)).ToList();
        if (target.Kind == EntityKind.Item)
        {
            var things = game.Items.AllCarried(caster).Concat(place is null ? [] : game.Items.ItemsIn(place))
                .Where(i => i != target && game.Stats.Catalogue.Contains(property.ItemStat) && game.Stats.Value(i.Id, property.ItemStat) > 0)
                .OrderByDescending(i => game.Stats.Value(i.Id, property.ItemStat))
                .FirstOrDefault();
            return things ?? caster;
        }

        if (property.Source == "living")
        {
            var reach = game.Perks.Bonus(caster.Id, "spell-reach") > 0;
            return others.FirstOrDefault(b => b.Flag(Props.Hostile))
                ?? others.FirstOrDefault(b => b.Kind == EntityKind.Creature)
                ?? (reach ? others.FirstOrDefault() : null)
                ?? game.Items.AllCarried(caster).FirstOrDefault(i => game.Items.Has(i, "herb"))
                ?? caster;
        }

        // Surroundings: other beings here share it; otherwise the land gives it.
        return others.FirstOrDefault();
    }

    private void Shift(Entity who, Id stat, double delta, Cause cause, TimeSpan? lasts)
    {
        if (who.Kind == EntityKind.Item && game.Items.Has(who, "herb") && stat == Id.Of("base", "health"))
        {
            // A plant gives up its life and withers.
            game.Ledger.Despawn(who.Id, cause);
            return;
        }

        var meter = game.Stats.Catalogue[stat].Kind == StatKind.Meter;
        game.Ledger.Adjust(who.Id, stat, delta, cause, meter || lasts is null ? Duration.Permanent : Duration.For(game.Clock.Now, lasts.Value));
    }

    private void Learned(Entity caster, Spell spell, Cause cause)
    {
        foreach (var concept in new[] { spell.Operation, spell.Property, spell.Magnitude }.OfType<SpellConceptDefinition>())
        {
            game.Knowledge.LearnWord(caster, concept.Id, game.Knowledge.WordFor(concept.Id), cause);
        }
    }

    /// <summary>Faiths and factions that watch you trade what they hold sacred (life for life) think less of you.</summary>
    private void Witnessed(ActionContext c, SpellConceptDefinition property, Entity? source, Cause cause)
    {
        if (property.Deed is not { } deed || source is null || source == c.Actor || source.Kind == EntityKind.Item)
        {
            return;
        }

        var witnesses = game.Stealth.Witnesses(c.Actor).ToList();
        if (source.Kind == EntityKind.Npc && !source.Flag(Props.Dead))
        {
            witnesses.Add(source);
        }

        game.Factions.Witnessed(deed, source, witnesses, cause);
    }

    private string Name(Entity e) => e == game.Player ? "you" : game.Items.Definite(e);

    private string Fill(string? template, Entity target, Entity? source)
    {
        var text = template ?? "The working takes hold.";
        var t = Name(target);
        var s = source is null ? (game.PlaceOf(game.Player)?.IsCovered == true ? "the walls around you" : "the ground around you") : Name(source);
        return text.Replace("{target}", t, StringComparison.Ordinal).Replace("{Target}", Text.Capitalise(t), StringComparison.Ordinal)
            .Replace("{source}", s, StringComparison.Ordinal).Replace("{Source}", Text.Capitalise(s), StringComparison.Ordinal);
    }

    private static string Weakened(SpellConceptDefinition property) => $"The {property.Name} drains out of {{target}}.";

    private static string Returned(SpellConceptDefinition property) => $"It flows into {{source}}.";

    internal static string Describe(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
}
