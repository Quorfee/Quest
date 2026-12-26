using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.World;
using Quest.Engine.Parsing;

namespace Quest.Engine.Runtime;

/// <summary>Combat handlers, the creatures' side of a fight, and death.</summary>
internal sealed class CombatModule : IEngineModule
{
    public void Register(HandlerRegistry registry)
    {
        registry.Register<ICombatHandler>(BuiltIns.Base("dice-roll"), new DiceRollCombat());
        registry.Register<ICombatHandler>(BuiltIns.Base("hit-parry-avoid"), new HitParryAvoidCombat());
        registry.Register<ITurnSystem>(BuiltIns.Base("combat"), new CombatSystem());
    }
}

/// <summary>
/// The default rules: a d20 roll plus strength and close-combat skill against ten plus the defender's
/// agility and evasion. A hit rolls the weapon's damage dice. The word the player typed is a manner hint:
/// stabbing with an axe works, but not as well.
/// </summary>
internal class DiceRollCombat : ICombatHandler
{
    /// <summary>Health points per point rolled on the damage dice.</summary>
    public const int DamageScale = 4;

    protected static readonly Id Melee = BuiltIns.Base("melee");
    protected static readonly Id Evasion = BuiltIns.Base("evasion");

    private static readonly Dictionary<string, string> StyleOfWord = new(StringComparer.OrdinalIgnoreCase)
    {
        ["stab"] = "thrust",
        ["impale"] = "thrust",
        ["thrust"] = "thrust",
        ["slash"] = "slash",
        ["hew"] = "slash",
        ["bash"] = "blunt",
        ["club"] = "blunt",
        ["whack"] = "blunt",
        ["punch"] = "unarmed",
        ["kick"] = "unarmed",
    };

    private static readonly Dictionary<string, string> StyleNoun = new(StringComparer.Ordinal)
    {
        ["thrust"] = "stabbing",
        ["slash"] = "cutting",
        ["blunt"] = "clubbing",
        ["unarmed"] = "bare-handed",
    };

    public void Attack(ActionContext context, Entity attacker, Entity defender, Entity? weapon)
    {
        var game = context.Game;
        var stats = game.Stats;
        var random = game.Random;
        var player = attacker.Kind == EntityKind.Player;
        if (weapon is not null && game.Items.IsBroken(weapon))
        {
            context.Say($"{Text.Capitalise(game.Items.Definite(weapon))} is broken, so you use your fists.");
            weapon = null;
        }

        var weaponStyle = weapon is null ? "unarmed" : game.Items.Parameters(weapon, "weapon").GetValueOrDefault("style", "blunt");
        var penalty = 0;
        if (player && StyleOfWord.TryGetValue(context.Frame.VerbWord, out var wanted) && wanted != weaponStyle && weapon is not null)
        {
            penalty = 2;
            context.Say($"{Text.Capitalise(game.Items.Definite(weapon))} is no {StyleNoun[wanted]} weapon, but you make do.");
        }

        // A blow from hiding: the target never saw it coming.
        var unseen = player && game.Stealth.IsSneaking(attacker) && !defender.Flag(Stealth.Aware) && !game.Stealth.Notices(defender, attacker);
        var roll = unseen ? 20 : random.Next(1, 21);
        var attack = roll + stats.Bonus(attacker.Id, CoreStats.Strength) + (game.Skills.Level(attacker.Id, Melee) / 10) - penalty
            + (int)game.Perks.Bonus(attacker.Id, "melee-hit");
        var defence = 10 + stats.Bonus(defender.Id, CoreStats.Agility) + (game.Skills.Level(defender.Id, Evasion) / 10)
            + (int)game.Perks.Bonus(defender.Id, "evasion");
        var cause = new Cause($"{attacker.Name} attacks {defender.Name}", context.Frame.Verb, attacker.Id);
        game.Skills.Practise(attacker.Id, Melee, cause: cause);
        var hit = roll == 20 || (roll != 1 && attack >= defence);
        if (!hit)
        {
            game.Skills.Practise(defender.Id, Evasion, cause: cause);
            context.Say(Miss(game, attacker, defender));
            return;
        }

        if (Defends(context, attacker, defender, attack, cause))
        {
            return;
        }

        var dice = weapon is not null
            ? game.Items.Parameters(weapon, "weapon").GetValueOrDefault("damage", "1d2")
            : game.People.CreatureOf(attacker)?.Attack ?? "1d2";
        var rolled = weapon is not null && game.Items.Effect(weapon, attacker, "damage") is { } effect
            ? effect
            : (Dice.Roll(dice, random) + Math.Max(0, stats.Bonus(attacker.Id, CoreStats.Strength))) * (weapon is null ? 1 : game.Items.Performance(weapon));
        rolled = weapon is null
            ? rolled + game.Perks.Bonus(attacker.Id, "unarmed-damage")
            : rolled * (1 + game.Perks.Bonus(attacker.Id, "melee-damage"));
        var damage = Math.Max(1, (int)Math.Round(rolled * DamageScale));
        if (unseen)
        {
            damage *= 2 + (int)game.Perks.Bonus(attacker.Id, "sneak-attack");
            game.Ledger.SetFlag(defender.Id, Stealth.Aware, true, cause);
            context.Say($"{Text.Capitalise(game.Items.Definite(defender))} never sees you coming.");
        }
        else if (roll == 20)
        {
            damage *= 2;
        }

        var style = weapon is null ? game.People.CreatureOf(attacker)?.AttackStyle ?? "unarmed" : weaponStyle;

        // Some foes shrug off some blows: bones turn a blade, a wraith barely feels steel. Enchanted weapons bite regardless.
        if (game.People.CreatureOf(defender) is { Resist.Count: > 0 } resistant)
        {
            var share = resistant.Resist.TryGetValue(style, out var r) ? r : resistant.Resist.GetValueOrDefault("all", 1);
            if (share < 1 && weapon?.Property(Equipment.Enchanted) is not null)
            {
                share = 1;
            }

            damage = Math.Max(share > 0 ? 1 : 0, (int)Math.Round(damage * share));
            if (player && share < 0.5)
            {
                context.Say($"Your blow barely troubles {game.Items.Definite(defender)}.");
            }
            else if (player && share > 1)
            {
                context.Say($"Your blow tells on {game.Items.Definite(defender)}.");
            }
        }

        // Venom burns in a bite; the dead have no blood for it.
        if (game.People.CreatureOf(attacker) is { Venom: > 0 } venomous && game.People.CreatureOf(defender) is not { Undead: true })
        {
            damage += venomous.Venom;
            if (defender.Kind == EntityKind.Player)
            {
                context.Say("Venom burns in the wound.");
            }
        }

        var (through, broke) = game.Equipment.Absorb(defender, damage, cause, style);
        game.Ledger.Adjust(defender.Id, CoreStats.Health, -through, cause);
        context.Say(Hit(game, attacker, defender, weapon, roll == 20));
        if (through < damage && defender.Kind == EntityKind.Player)
        {
            context.Say(through * 3 <= damage ? "Your armour takes most of it." : "Your armour takes some of it.");
        }

        if (broke is not null && (defender.Kind == EntityKind.Player || player))
        {
            context.Say($"{Text.Capitalise(game.Items.Definite(broke))}{(defender.Kind == EntityKind.Player ? string.Empty : $" of {game.Items.Definite(defender)}")} gives way under the blow!");
        }
        if (weapon is not null && game.Items.Wear(weapon, 1, cause) && player)
        {
            context.Say($"{Text.Capitalise(game.Items.Definite(weapon))} breaks!");
        }

        CombatSystem.AfterHarm(context, defender);
    }

    /// <summary>A chance for the defender to turn a blow that would land. The dice alone give none.</summary>
    protected virtual bool Defends(ActionContext context, Entity attacker, Entity defender, int attack, Cause cause) => false;

    private static string Miss(GameSession game, Entity attacker, Entity defender) =>
        attacker.Kind == EntityKind.Player
            ? $"You swing at {game.Items.Definite(defender)} and miss."
            : $"{Text.Capitalise(game.Items.Definite(attacker))} lunges at you, but you twist away.";

    private static string Hit(GameSession game, Entity attacker, Entity defender, Entity? weapon, bool critical)
    {
        if (attacker.Kind == EntityKind.Player)
        {
            var with = weapon is null ? string.Empty : $" with {game.Items.Definite(weapon)}";
            return critical
                ? $"You catch {game.Items.Definite(defender)} squarely{with}. A telling blow."
                : $"You strike {game.Items.Definite(defender)}{with}.";
        }

        var texts = game.People.CreatureOf(attacker)?.AttackText ?? [];
        var text = texts.Count > 0
            ? texts[game.Random.Next(texts.Count)]
            : $"{Text.Capitalise(game.Items.Definite(attacker))} hits you.";
        return critical ? $"{text} It hurts badly." : text;
    }
}

/// <summary>
/// The optional rules: the dice as before, plus a choice each turn. PARRY turns the next blow with a
/// weapon or shield, AVOID leaps clear of it, and HIT presses the attack. Foes choose too: armed
/// people sometimes parry, and quick creatures sometimes dart aside. With the riposte perk, a parried
/// blow opens the attacker to a free strike.
/// </summary>
internal sealed class HitParryAvoidCombat : DiceRollCombat
{
    protected override bool Defends(ActionContext context, Entity attacker, Entity defender, int attack, Cause cause)
    {
        var game = context.Game;
        var stance = defender.Property(CombatSystem.Stance) ?? FoeStance(game, defender);
        if (stance is not ("parry" or "avoid"))
        {
            return false;
        }

        var weapon = game.Equipment.Wielded(defender) ?? (defender.Kind == EntityKind.Npc ? game.Equipment.Weapon(defender) : null);
        var shield = game.Equipment.Worn(defender).FirstOrDefault(i => game.Equipment.SlotOf(i) == "off-hand");
        int defence;
        if (stance == "parry")
        {
            if (weapon is null && shield is null)
            {
                return false;
            }

            defence = game.Random.Next(1, 21) + (game.Skills.Level(defender.Id, Melee) / 10) + (int)game.Perks.Bonus(defender.Id, "parry")
                + (shield is null ? 0 : 3) + game.Stats.Bonus(defender.Id, CoreStats.Strength);
        }
        else
        {
            defence = game.Random.Next(1, 21) + 4 + (game.Skills.Level(defender.Id, Evasion) / 10) + (int)game.Perks.Bonus(defender.Id, "evasion")
                + game.Stats.Bonus(defender.Id, CoreStats.Agility);
        }

        if (defence < attack)
        {
            if (defender.Kind == EntityKind.Player)
            {
                context.Say(stance == "parry" ? "You try to turn the blow, but it comes too fast." : "You try to leap clear, but too late.");
            }

            return false;
        }

        game.Skills.Practise(defender.Id, stance == "parry" ? Melee : Evasion, 1.5, cause);
        var guard = shield ?? weapon;
        var them = game.Items.Definite(attacker);
        var you = defender.Kind == EntityKind.Player;
        context.Say((stance, you) switch
        {
            ("parry", true) => $"You turn {them}'s attack aside with {game.Items.Definite(guard!)}.",
            ("parry", false) => $"{Text.Capitalise(game.Items.Definite(defender))} catches your blow on {game.Items.Definite(guard!)}.",
            (_, true) => $"You leap clear as {them} strikes.",
            _ => $"{Text.Capitalise(game.Items.Definite(defender))} darts aside.",
        });

        if (guard is not null && game.Items.Wear(guard, 1, cause) && you)
        {
            context.Say($"{Text.Capitalise(game.Items.Definite(guard))} breaks!");
        }

        if (you && stance == "parry" && game.Perks.Bonus(defender.Id, "riposte") > 0 && !attacker.Flag(Props.Dead))
        {
            context.Say("The parry leaves an opening, and you strike back.");
            context.Game.Ledger.SetProperty(defender.Id, CombatSystem.Stance, null, cause);
            Attack(context, defender, attacker, weapon);
        }

        return true;
    }

    /// <summary>How a foe guards when the player attacks: armed people sometimes parry, quick beasts dart aside.</summary>
    private static string? FoeStance(GameSession game, Entity defender)
    {
        if (defender.Kind == EntityKind.Player)
        {
            return null;
        }

        if (defender.Kind == EntityKind.Npc && game.Equipment.Weapon(defender) is not null)
        {
            return game.Random.NextDouble() < 0.25 ? "parry" : null;
        }

        return game.Stats.Value(defender.Id, CoreStats.Agility) >= 14 && game.Random.NextDouble() < 0.2 ? "avoid" : null;
    }
}

/// <summary>Hostile creatures fight back, and anyone whose health runs out falls.</summary>
internal sealed class CombatSystem : ITurnSystem
{
    public void AfterAction(GameSession game, GameOutput output, TimeSpan elapsed)
    {
        if (game.Over || game.CurrentPlace is not { } place)
        {
            return;
        }

        var combat = Handler(game);
        foreach (var creature in game.BeingsIn(place).Where(IsActiveFoe).ToList())
        {
            var context = new ActionContext(game, new Parsing.CommandFrame(BuiltIns.Base("hit"), "attack"), creature, output);
            // A foe that hasn't noticed the sneaking player doesn't strike.
            if (game.Stealth.IsSneaking(game.Player) && !creature.Flag(Stealth.Aware) && !game.Stealth.Notices(creature, game.Player))
            {
                continue;
            }

            if (Morale.ShouldFlee(game, creature))
            {
                Morale.Flee(game, creature, output, context.Cause($"{creature.Name} runs"));
                continue;
            }

            combat.Attack(context, creature, game.Player, weapon: game.Equipment.Weapon(creature));
            if (game.Over)
            {
                return;
            }
        }

        // A stance lasts for one round of blows.
        game.Ledger.SetProperty(game.Player.Id, Stance, null, Cause.Of("the moment passes"));
    }

    /// <summary>The guard the player has chosen for this round (parry or avoid), with the hit-parry-avoid rules.</summary>
    internal static readonly Id Stance = Id.Of("base", "stance");

    internal static bool IsActiveFoe(Entity being) =>
        being.Kind is EntityKind.Creature or EntityKind.Npc && being.Flag(Props.Hostile) && !being.Flag(Props.Dead);

    /// <summary>The story's combat rules, named by the <c>combat</c> setting.</summary>
    internal static ICombatHandler Handler(GameSession game) =>
        game.Handlers.Resolve<ICombatHandler>(Id.Qualify(
            game.World.Fact(new FactKey(GameSession.CombatFact, EntityId.None)) ?? game.Content.Setting("combat") ?? "dice-roll", "base"));

    /// <summary>Checks whether a wounded being has fallen.</summary>
    internal static void AfterHarm(ActionContext context, Entity target)
    {
        var game = context.Game;
        if (target.Kind == EntityKind.Player)
        {
            CheckDeath(game, context.Output, "Your legs give way, and the world goes dark.");
            return;
        }

        if (game.Stats.Value(target.Id, CoreStats.Health) > 0 && target.Kind == EntityKind.Npc && Morale.ShouldYield(game, target))
        {
            Morale.Yield(game, target, context.Output, context.Cause($"{target.Name} yields"));
            return;
        }

        if (game.Stats.Value(target.Id, CoreStats.Health) <= 0)
        {
            var cause = context.Cause($"{target.Name} falls");
            if (context.Actor == game.Player && target.Kind == EntityKind.Npc && target.Flag(Stealth.Provoked))
            {
                game.Stealth.Crime("murder", target, cause);
            }

            Defeat(game, target, context.Output, cause);
            if (context.Actor == game.Player)
            {
                var where = game.PlaceOf(target)?.Name ?? "the wilds";
                game.Gossip.Deed(target.Kind == EntityKind.Npc ? "death" : "kill", target, cause, target.Kind == EntityKind.Npc ? target.Name : game.Items.Indefinite(target), game.Items.Definite(target), where);
                game.Radiant.Killed(target, context.Output, cause);
            }
        }
    }

    /// <summary>Ends the story if the player's health has run out.</summary>
    internal static void CheckDeath(GameSession game, GameOutput output, string message)
    {
        if (game.Over || game.Stats.Value(game.Player.Id, CoreStats.Health) > 0)
        {
            return;
        }

        game.Over = true;
        output.Add(OutputKind.Message, message);
        output.Add(OutputKind.Heading, "*** You have died ***");
        output.Add(OutputKind.Score, ScoreLine(game));
        output.Add(OutputKind.Notice, "You can UNDO, RESTORE a saved game or QUIT.");
    }

    internal static string ScoreLine(GameSession game)
    {
        var turns = game.Turns.ToString(CultureInfo.InvariantCulture);
        return game.MaxScore > 0
            ? $"You scored {game.Score} out of {game.MaxScore} in {turns} turns."
            : $"You scored {game.Score} in {turns} turns.";
    }

    private static void Defeat(GameSession game, Entity target, GameOutput output, Cause cause)
    {
        var ledger = game.Ledger;
        ledger.SetFlag(target.Id, Props.Dead, true, cause);
        ledger.SetFlag(target.Id, Props.Hostile, false, cause);
        ledger.SetProperty(target.Id, Props.Doing, null, cause);
        output.Say($"{Text.Capitalise(game.Items.Definite(target))} falls and lies still.");

        if (game.People.CreatureOf(target) is CreatureDefinition creature)
        {
            foreach (var loot in creature.Loot)
            {
                game.Items.Spawn(loot, cause, position: target.Position);
            }

            if (!creature.Defeated.IsEmpty)
            {
                ledger.SetFact(new FactKey(creature.Defeated, game.Player.Id), "true", cause);
            }
        }

        // People drop what they carried.
        foreach (var item in game.Items.Contents(target).ToList())
        {
            ledger.Move(item.Id, EntityId.None, cause);
            ledger.SetPosition(item.Id, target.Position, cause);
        }
    }
}

/// <summary>When creatures run and people beg for mercy.</summary>
internal static class Morale
{
    /// <summary>Set on someone who has yielded: striking them now is cruelty.</summary>
    internal static readonly Id Yielded = Id.Of("base", "yielded");

    /// <summary>Health when unhurt: a creature's from its definition, everyone else's full meter.</summary>
    internal static double FullHealth(GameSession game, Entity being) =>
        game.People.CreatureOf(being)?.Stats.GetValueOrDefault("health") is > 0 and var health
            ? health
            : Math.Min(100, game.Stats.Catalogue[CoreStats.Health].Max);

    internal static double HealthShare(GameSession game, Entity being) =>
        game.Stats.Value(being.Id, CoreStats.Health) / FullHealth(game, being);

    internal static string Temper(CreatureDefinition creature) => creature.Temper ?? (creature.Hostile ? "fierce" : "wary");

    /// <summary>Whether a hostile creature would rather run than fight on.</summary>
    internal static bool ShouldFlee(GameSession game, Entity being)
    {
        if (game.People.CreatureOf(being) is not { } creature)
        {
            return false;
        }

        if (creature.Undead)
        {
            return false;
        }

        if (creature.FleesAt is null && Temper(creature) == "timid")
        {
            return true;
        }

        // A beast at its own den stands and fights.
        if (!creature.Den.IsEmpty && game.PlaceOf(being) is { } here && game.Items.ItemsIn(here).Any(i => i.Template == creature.Den))
        {
            return false;
        }

        var threshold = creature.FleesAt ?? Temper(creature) switch
        {
            "wary" => 0.3,
            "relentless" => 0,
            _ => 0.15,
        };
        return HealthShare(game, being) < threshold;
    }

    /// <summary>Runs to a neighbouring place, out of the fight.</summary>
    internal static void Flee(GameSession game, Entity being, GameOutput output, Cause cause)
    {
        var place = game.PlaceOf(being);
        var exits = place?.Portals.Where(p => p.To.Cells.Count > 0 && (game.Doors.DoorOn(p) is not { } door || door.Flag(Props.Open))).ToList() ?? [];
        var name = Text.Capitalise(game.Items.Definite(being));
        game.Ledger.SetFlag(being.Id, Props.Hostile, false, cause);
        if (exits.Count == 0)
        {
            game.Ledger.SetProperty(being.Id, Props.Doing, "cowering, cornered", cause);
            output.Say($"{name} cowers, looking for a way out.");
            return;
        }

        var exit = exits[game.Random.Next(exits.Count)];
        var arrival = exit.To.Contains(exit.Arrival) ? exit.Arrival : Place.NearestTo(exit.To.Cells, exit.Arrival);
        game.Ledger.SetPosition(being.Id, arrival, cause);
        game.Ledger.SetProperty(being.Id, Props.Doing, "keeping well away from you", cause);
        output.Say($"{name} turns tail and flees {exit.Direction.Name()}.");
    }

    /// <summary>Whether a badly hurt person gives up the fight. People who've sworn to the death never do.</summary>
    internal static bool ShouldYield(GameSession game, Entity being) =>
        being.Kind == EntityKind.Npc && being.Flag(Props.Hostile) && !being.Flag(Yielded)
        && !game.People.Leans(being, "relentless")
        && HealthShare(game, being) <= 0.2;

    internal static void Yield(GameSession game, Entity being, GameOutput output, Cause cause)
    {
        game.Ledger.SetFlag(being.Id, Props.Hostile, false, cause);
        game.Ledger.SetFlag(being.Id, Yielded, true, cause);
        game.Ledger.SetProperty(being.Id, Props.Doing, "on their knees, hands raised", cause);
        output.Say($"{game.People.Subject(being)} drops to their knees, hands raised. “Enough! I yield. Mercy!”");
        output.Notice("[You can SPARE them, or not.]");
    }
}
