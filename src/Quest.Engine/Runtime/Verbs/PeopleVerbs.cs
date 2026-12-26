using Quest.Engine.Core;
using Quest.Engine.State;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>Talking to people, asking them things, and fighting.</summary>
internal sealed class PeopleVerbs : IEngineModule
{
    public void Register(HandlerRegistry registry)
    {
        registry.Register<IVerbHandler>(BuiltIns.Base("ask"), new Verb(Ask));
        registry.Register<IVerbHandler>(BuiltIns.Base("talk"), new Verb(Talk));
        registry.Register<IVerbHandler>(BuiltIns.Base("hit"), new Verb(Hit));
        registry.Register<IVerbHandler>(BuiltIns.Base("say"), new Verb(Say));
        registry.Register<IVerbHandler>(BuiltIns.Base("ask-name"), new Verb(AskName));
        registry.Register<IVerbHandler>(BuiltIns.Base("compliment"), new Verb(c => { if (Person(c, "Compliment whom?") is { } npc) c.Game.Talk.Flatter(c, npc); }));
        registry.Register<IVerbHandler>(BuiltIns.Base("insult"), new Verb(c => { if (Person(c, "Insult whom?") is { } npc) c.Game.Talk.Insult(c, npc); }));
        registry.Register<IVerbHandler>(BuiltIns.Base("goodbye"), new Verb(c => { if (Person(c, "Say goodbye to whom?") is { } npc) c.Game.Talk.Farewell(c, npc); }));
    }

    private static void Ask(ActionContext c)
    {
        var npc = Person(c, "Ask whom?");
        if (npc is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(c.Frame.Topic))
        {
            c.Fail($"What do you want to ask {c.Game.People.Called(npc)} about?");
            return;
        }

        if (TalkMenu.IntentOf(c.Frame.Topic) is { } intent)
        {
            c.Game.Talk.Serve(c, npc, intent);
            return;
        }

        c.Game.Conversation.Ask(c, npc, c.Frame.Topic);
    }

    /// <summary>"Who are you?", to whoever is meant: the one named, the one you were talking to, or the only one there.</summary>
    private static void AskName(ActionContext c)
    {
        var game = c.Game;
        var partner = c.Frame.DirectObject is null && game.CurrentPlace is { } place
            ? game.BeingsIn(place).FirstOrDefault(b => b.Id == game.Conversation.LastPartner && b.Kind == EntityKind.Npc && !b.Flag(Props.Dead) && !b.Flag(PeopleService.Asleep))
            : null;
        if ((partner ?? Person(c, "Ask whom?")) is { } npc)
        {
            game.Conversation.Ask(c, npc, "name");
        }
    }

    /// <summary>
    /// Free speech: to the AI plug-in if it is on, else through the parser's topics, so typed
    /// speech always gets an answer from what the NPC knows.
    /// </summary>
    private static void Say(ActionContext c)
    {
        var game = c.Game;
        var said = c.Frame.Topic?.Trim().Trim('"', '\'', '“', '”').Trim();
        if (string.IsNullOrEmpty(said))
        {
            c.Fail("What do you want to say?");
            return;
        }

        var present = game.CurrentPlace is { } place
            ? game.BeingsIn(place).Where(b => b.Kind == EntityKind.Npc && !b.Flag(Props.Dead)).ToList()
            : [];
        var npc = present.FirstOrDefault(p => p.Id == game.Conversation.LastPartner) ?? (present.Count == 1 ? present[0] : null);
        if (npc is null)
        {
            c.Fail(present.Count == 0 ? "You talk to yourself for a while. Nobody answers." : "Talk to someone first, then say it.");
            return;
        }

        if (npc.Flag(PeopleService.Asleep))
        {
            c.Fail($"{c.Game.People.Subject(npc)} is fast asleep.");
            return;
        }

        if (game.Ai.Reply(npc, said) is { } reply)
        {
            game.Conversation.LastPartner = npc.Id;
            c.Say($"{c.Game.People.Subject(npc)} says, “{reply}”");
            game.People.Overhear(reply, c.Cause($"{npc.Name} mentions them"));
            return;
        }

        if (TalkMenu.IntentOf(said) is { } intent)
        {
            game.Talk.Serve(c, npc, intent);
            return;
        }

        game.Conversation.Ask(c, npc, said);
    }

    private static void Talk(ActionContext c)
    {
        var npc = Person(c, "Talk to whom?");
        if (npc is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(c.Frame.Topic))
        {
            c.Game.Conversation.Ask(c, npc, c.Frame.Topic);
            return;
        }

        c.Game.Conversation.Greet(c, npc);
        var options = c.Game.Talk.Options(npc);
        c.Say(c.Game.Talk.Render(options));
        c.Game.SetMenu(options);
    }

    private static void Hit(ActionContext c)
    {
        var game = c.Game;
        var target = c.One(c.Frame.DirectObject);
        if (target is null)
        {
            return;
        }

        if (c.EntityOf(target) is not { } defender || defender.Kind is not (EntityKind.Npc or EntityKind.Creature))
        {
            c.Fail("Violence isn't the answer to that.");
            return;
        }

        if (defender.Flag(Props.Dead))
        {
            c.Fail($"{Text.Capitalise(game.Items.Definite(defender))} is already dead.");
            return;
        }

        Entity? weapon = null;
        if (c.Frame.Instrument is { } with)
        {
            var found = c.One(with);
            if (found is null)
            {
                return;
            }

            weapon = c.EntityOf(found);
            if (weapon is null || !game.Items.IsCarriedBy(weapon, c.Actor))
            {
                c.Fail("You aren't holding that.");
                return;
            }
        }
        else
        {
            weapon = game.Equipment.Weapon(c.Actor);
        }

        if (defender.Flag(Morale.Yielded))
        {
            // They had yielded: there is no honour in this, and everyone who sees it will say so.
            game.Gossip.Deed("cruelty", defender, c.Cause($"you strike {defender.Name}, who had yielded"), defender.Name);
        }
        else if (!defender.Flag(Props.Hostile))
        {
            // Unprovoked: they fight back, and the village will remember.
            var cause = c.Cause($"you attack {defender.Name}");
            c.Ledger.SetFlag(defender.Id, Props.Hostile, true, cause);
            if (defender.Kind == EntityKind.Npc)
            {
                c.Ledger.SetFlag(defender.Id, Stealth.Provoked, true, cause);
                game.Stealth.Crime("assault", defender, cause, victimSaw: !game.Stealth.IsSneaking(c.Actor) || game.Stealth.Notices(defender, c.Actor));
                game.Gossip.Deed("attack", defender, cause, defender.Name);
                foreach (var kin in game.People.Wronged(defender, 40, cause))
                {
                    c.Say($"{c.Game.People.Subject(kin)} rounds on you: “Get away from {game.People.CallsThem(kin, defender) ?? game.People.Called(defender)}!”");
                }
            }
        }

        // Attack one of a pack and the rest turn on you.
        if (game.People.CreatureOf(defender) is { Pack: true } && game.PlaceOf(defender) is { } there)
        {
            foreach (var kin in game.BeingsIn(there).Where(b => b != defender && b.Kind == EntityKind.Creature && b.Property(PeopleService.CreatureProp) == defender.Property(PeopleService.CreatureProp)
                && !b.Flag(Props.Dead) && !b.Flag(Props.Hostile)).ToList())
            {
                c.Ledger.SetFlag(kin.Id, Props.Hostile, true, c.Cause($"you attack {defender.Name}"));
            }
        }

        CombatSystem.Handler(game).Attack(c, c.Actor, defender, weapon);
    }

    /// <summary>The person addressed, or the only one present.</summary>
    private static Entity? Person(ActionContext c, string question)
    {
        var game = c.Game;
        if (c.Frame.DirectObject is null)
        {
            var present = game.CurrentPlace is { } place
                ? game.BeingsIn(place).Where(b => b.Kind == EntityKind.Npc && !b.Flag(Props.Dead)).ToList()
                : [];
            if (present.Count == 1)
            {
                return present[0];
            }

            c.Fail(present.Count == 0 ? "There's nobody here to talk to." : question);
            return null;
        }

        var target = c.One(c.Frame.DirectObject);
        if (target is null)
        {
            return null;
        }

        var being = c.EntityOf(target);
        if (being is null || being.Kind is not (EntityKind.Npc or EntityKind.Creature))
        {
            c.Fail("You get no answer.");
            return null;
        }

        if (being.Flag(Props.Dead))
        {
            c.Fail($"{Text.Capitalise(game.Items.Definite(being))} is beyond answering.");
            return null;
        }

        if (being.Flag(PeopleService.Asleep))
        {
            c.Fail($"{c.Game.People.Subject(being)} is fast asleep.");
            return null;
        }

        if (being.Kind == EntityKind.Creature)
        {
            c.Fail($"{Text.Capitalise(game.Items.Definite(being))} doesn't seem one for conversation.");
            return null;
        }

        return being;
    }
}
