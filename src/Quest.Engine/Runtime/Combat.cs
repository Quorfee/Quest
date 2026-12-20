using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;

namespace Quest.Engine.Runtime;

/// <summary>Combat handlers, the creatures' side of a fight, and death.</summary>
internal sealed class CombatModule : IEngineModule
{
    public void Register(HandlerRegistry registry)
    {
        registry.Register<ICombatHandler>(BuiltIns.Base("dice-roll"), new DiceRollCombat());
        registry.Register<ITurnSystem>(BuiltIns.Base("combat"), new CombatSystem());
    }
}

/// <summary>
/// The default rules: a d20 roll plus strength and close-combat skill against ten plus the defender's
/// agility and evasion. A hit rolls the weapon's damage dice. The word the player typed is a manner hint:
/// stabbing with an axe works, but not as well.
/// </summary>
internal sealed class DiceRollCombat : ICombatHandler
{
    /// <summary>Health points per point rolled on the damage dice.</summary>
    public const int DamageScale = 4;

    private static readonly Id Melee = BuiltIns.Base("melee");
    private static readonly Id Evasion = BuiltIns.Base("evasion");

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

        var roll = random.Next(1, 21);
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
        if (roll == 20)
        {
            damage *= 2;
        }

        var (through, broke) = game.Equipment.Absorb(defender, damage, cause);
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
            combat.Attack(context, creature, game.Player, weapon: null);
            if (game.Over)
            {
                return;
            }
        }
    }

    internal static bool IsActiveFoe(Entity being) =>
        being.Kind is EntityKind.Creature or EntityKind.Npc && being.Flag(Props.Hostile) && !being.Flag(Props.Dead);

    /// <summary>The story's combat rules, named by the <c>combat</c> setting.</summary>
    internal static ICombatHandler Handler(GameSession game) =>
        game.Handlers.Resolve<ICombatHandler>(Id.Qualify(game.Content.Setting("combat") ?? "dice-roll", "base"));

    /// <summary>Checks whether a wounded being has fallen.</summary>
    internal static void AfterHarm(ActionContext context, Entity target)
    {
        var game = context.Game;
        if (target.Kind == EntityKind.Player)
        {
            CheckDeath(game, context.Output, "Your legs give way, and the world goes dark.");
            return;
        }

        if (game.Stats.Value(target.Id, CoreStats.Health) <= 0)
        {
            var cause = context.Cause($"{target.Name} falls");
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
