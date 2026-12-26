using Quest.Engine.Core;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Parsing;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>Guarding (with the hit-parry-avoid rules), running from a fight, surrendering and sparing.</summary>
internal sealed class CombatVerbs : IEngineModule
{
    public void Register(HandlerRegistry registry)
    {
        registry.Register<IVerbHandler>(BuiltIns.Base("parry"), new Verb(c => Guard(c, "parry")));
        registry.Register<IVerbHandler>(BuiltIns.Base("avoid"), new Verb(c => Guard(c, "avoid")));
        registry.Register<IVerbHandler>(BuiltIns.Base("flee"), new Verb(Flee));
        registry.Register<IVerbHandler>(BuiltIns.Base("surrender"), new Verb(Surrender));
        registry.Register<IVerbHandler>(BuiltIns.Base("spare"), new Verb(Spare));
    }

    private static List<Entity> Foes(ActionContext c) =>
        c.Game.PlaceOf(c.Actor) is { } place ? [.. c.Game.BeingsIn(place).Where(CombatSystem.IsActiveFoe)] : [];

    private static void Guard(ActionContext c, string stance)
    {
        var game = c.Game;
        if (CombatSystem.Handler(game) is not HitParryAvoidCombat)
        {
            c.Fail("In this story fights are settled by the dice: HIT, FLEE or SURRENDER.");
            return;
        }

        if (Foes(c).Count == 0)
        {
            c.Fail("There's nobody here to guard against.");
            return;
        }

        if (stance == "parry" && game.Equipment.Wielded(c.Actor) is null && !game.Equipment.Worn(c.Actor).Any(i => game.Equipment.SlotOf(i) == "off-hand"))
        {
            c.Fail("You'd need a weapon in hand, or a shield, to parry. WIELD one, or AVOID instead.");
            return;
        }

        c.Ledger.SetProperty(c.Actor.Id, CombatSystem.Stance, stance, c.Cause($"you {stance}"));
        c.Say(stance == "parry" ? "You set your guard and wait for the blow." : "You stay light on your feet, ready to leap clear.");
    }

    /// <summary>Breaks away from a fight through a way out: quick feet against the quickest foe.</summary>
    private static void Flee(ActionContext c)
    {
        var game = c.Game;
        var foes = Foes(c);
        if (foes.Count == 0)
        {
            c.Fail("There's nothing here to run from.");
            return;
        }

        var place = game.PlaceOf(c.Actor)!;
        var exits = place.Portals.Where(p => p.To.Cells.Count > 0 && (game.Doors.DoorOn(p) is not { } door || !game.Doors.IsLocked(door))).ToList();
        if (c.Frame.Direction is { } direction)
        {
            exits = [.. exits.Where(p => p.Direction == direction)];
        }

        if (exits.Count == 0)
        {
            c.Fail(c.Frame.Direction is null ? "There's no way out!" : "You can't run that way.");
            return;
        }

        var quickest = foes.Max(f => game.Stats.Bonus(f.Id, CoreStats.Agility));
        var roll = game.Random.Next(1, 21) + game.Stats.Bonus(c.Actor.Id, CoreStats.Agility)
            + (game.Skills.Level(c.Actor.Id, BuiltIns.Base("evasion")) / 10) - (foes.Count - 1);
        game.Skills.Practise(c.Actor.Id, BuiltIns.Base("evasion"), cause: c.Cause("running from a fight"));
        if (roll < 10 + quickest)
        {
            c.Say($"You try to break away, but {game.Items.Definite(foes[0])} cuts you off.");
            return;
        }

        var exit = exits[game.Random.Next(exits.Count)];
        c.Say($"You break away and run {exit.Direction.Name()}!");
        MovementVerbs.Traverse(c, exit, quiet: true);
        c.Elapsed = TimeSpan.FromMinutes(1);
    }

    /// <summary>Gives up the fight. People accept, at a price; beasts don't know the word.</summary>
    private static void Surrender(ActionContext c)
    {
        var game = c.Game;
        var foes = Foes(c);
        if (foes.Count == 0)
        {
            c.Fail("Nobody is fighting you.");
            return;
        }

        var people = foes.Where(f => f.Kind == EntityKind.Npc).ToList();
        if (people.Count == 0)
        {
            c.Say($"You raise your hands, but {game.Items.Definite(foes[0])} doesn't know what surrender is.");
            return;
        }

        var cause = c.Cause("you surrender");
        foreach (var foe in people)
        {
            if (game.People.Leans(foe, "relentless"))
            {
                c.Say($"“No quarter,” says {c.Game.People.Called(foe)}, and comes on.");
                continue;
            }

            c.Ledger.SetFlag(foe.Id, Props.Hostile, false, cause);
            c.Ledger.Adjust(foe.Id, new StatKey(CoreStats.Respect, c.Actor.Id), -10, cause);
            var purse = game.Purse.Total(c.Actor);
            var toll = Math.Floor(purse / 2);
            if (toll >= 1)
            {
                game.Purse.Pay(c.Actor, toll, cause);
                game.Purse.Give(foe, toll, cause);
                c.Say($"{c.Game.People.Subject(foe)} lowers their guard. “Wise. I'll have {game.Purse.Describe(toll)} for my trouble.” You hand it over.");
            }
            else
            {
                c.Say($"{c.Game.People.Subject(foe)} lowers their guard, looking you up and down. “Not worth the bother. Go on, then.”");
            }
        }
    }

    /// <summary>Lets someone who yielded go, which those who see it will remember well.</summary>
    private static void Spare(ActionContext c)
    {
        var game = c.Game;
        var place = game.PlaceOf(c.Actor);
        var yielded = place is null ? [] : game.BeingsIn(place).Where(b => b.Flag(Morale.Yielded) && !b.Flag(Props.Dead)).ToList();
        Entity? who = null;
        if (c.Frame.DirectObject is { } phrase)
        {
            if (c.One(phrase) is not { } found)
            {
                return;
            }

            who = c.EntityOf(found);
        }
        else if (yielded.Count == 1)
        {
            who = yielded[0];
        }

        if (who is null || !who.Flag(Morale.Yielded))
        {
            c.Fail(yielded.Count == 0 ? "Nobody here has begged for mercy." : "Spare whom?");
            return;
        }

        var cause = c.Cause($"you spare {who.Name}");
        c.Ledger.SetFlag(who.Id, Morale.Yielded, false, cause);
        c.Ledger.SetProperty(who.Id, Props.Doing, null, cause);
        c.Ledger.Adjust(who.Id, new StatKey(CoreStats.Obligation, c.Actor.Id), 10, cause);
        game.Gossip.Deed("mercy", who, cause, who.Name);
        c.Say($"You lower your weapon. {c.Game.People.Subject(who)} stares at you, then nods slowly. “I won't forget this.”");
    }
}
