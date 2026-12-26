using System.Globalization;
using Quest.Engine.Core;
using Quest.Engine.Parsing;
using Quest.Engine.State;
using Quest.Engine.Stats;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>Take, drop, put, open, close, give, and the verbs item behaviours answer (eat, wear, light...).</summary>
internal sealed class ItemVerbs : IEngineModule
{
    public void Register(HandlerRegistry registry)
    {
        registry.Register<IVerbHandler>(BuiltIns.Base("take"), new Verb(Take));
        registry.Register<IVerbHandler>(BuiltIns.Base("drop"), new Verb(Drop));
        registry.Register<IVerbHandler>(BuiltIns.Base("put"), new Verb(Put));
        registry.Register<IVerbHandler>(BuiltIns.Base("give"), new Verb(Give));
        foreach (var verb in new[] { "open", "close", "eat", "drink", "wear", "remove", "light", "extinguish", "lock", "unlock" })
        {
            registry.Register<IVerbHandler>(BuiltIns.Base(verb), new BehaviourVerb(BuiltIns.Base(verb)));
        }
    }

    private static void Take(ActionContext c)
    {
        var items = c.Game.Items;
        var from = c.Frame.Find("from", "out of", "off");
        IReadOnlyList<Referent>? targets;
        if (from is not null)
        {
            var source = c.One(from);
            if (source is null || c.EntityOf(source) is not { } container)
            {
                if (source is not null)
                {
                    c.Fail("There's nothing in there to take.");
                }

                return;
            }

            if (!items.IsOpenContainer(container))
            {
                c.Fail(items.IsContainer(container) ? $"{Text.Capitalise(items.Definite(container))} is closed." : "There's nothing in there to take.");
                return;
            }

            targets = c.Frame.DirectObject is { } what
                ? c.Game.Resolver.Resolve(what, [.. items.Contents(container).Select(i => Referent.ForEntity(i, items.Nouns(i), items.Adjectives(i)))]) is Resolution.Found f ? f.Referents : null
                : null;
            if (targets is null)
            {
                c.Fail($"There's no such thing in {items.Definite(container)}.");
                return;
            }
        }
        else
        {
            targets = c.Objects(r => c.EntityOf(r) is { Kind: EntityKind.Item } e && !items.IsCarriedBy(e, c.Actor) && items.Definition(e)?.Portable != false);
            if (targets is null)
            {
                return;
            }
        }

        if (targets.Count == 0)
        {
            c.Fail("There's nothing here to take.");
            return;
        }

        var several = targets.Count > 1;
        var took = 0;
        foreach (var target in targets)
        {
            var prefix = several ? $"{target.Name}: " : string.Empty;
            var entity = c.EntityOf(target);
            if (entity is null || entity.Kind != EntityKind.Item)
            {
                c.Say(prefix + (entity?.Kind is EntityKind.Npc or EntityKind.Creature ? "I don't think they'd like that." : "You can't take that."));
                continue;
            }

            if (items.IsCarriedBy(entity, c.Actor) && entity.Location == c.Actor.Id)
            {
                c.Say(prefix + "You already have that.");
                continue;
            }

            if (items.Definition(entity)?.Portable == false)
            {
                c.Say(prefix + $"{Text.Capitalise(items.Definite(entity))} is far too heavy to carry.");
                continue;
            }

            if (items.Load(c.Actor) + items.Weight(entity) > items.CarryLimit(c.Actor) && !items.IsCarriedBy(entity, c.Actor))
            {
                c.Say(prefix + "You're carrying too much already.");
                continue;
            }

            // Taking what is someone else's is theft, if anyone sees.
            var owner = c.Game.Stealth.OwnerOf(entity);
            var theft = owner is { Kind: EntityKind.Npc } && !owner.Flag(Props.Dead) && owner != c.Actor;
            if (theft)
            {
                c.Game.Stealth.MarkStolen(entity, owner!, c.Cause($"you take {items.Definite(entity)}"));
            }

            c.Ledger.SetPosition(entity.Id, null, c.Cause($"you take {items.Definite(entity)}"));
            c.Ledger.Move(entity.Id, c.Actor.Id, c.Cause($"you take {items.Definite(entity)}"));
            c.Say(prefix + "Taken.");
            if (theft)
            {
                var ownerSaw = c.Game.PlaceOf(owner!) == c.Game.PlaceOf(c.Actor) && !owner!.Flag(PeopleService.Asleep) && c.Game.Stealth.Notices(owner, c.Actor);
                var worth = (int)(items.Definition(entity)?.Value ?? 0);
                if (c.Game.Stealth.Crime("theft", owner!, c.Cause($"you steal {items.Definite(entity)}"), worth, ownerSaw).Count > 0)
                {
                    c.Say(ownerSaw ? $"{c.Game.People.Subject(owner!)} sees you take it. “That's mine! Thief!”" : "Someone saw you take it. That wasn't yours.");
                }
            }
            took++;
        }

        if (took == 0)
        {
            c.Fail(string.Empty);
        }
    }

    private static void Drop(ActionContext c)
    {
        var items = c.Game.Items;
        var targets = c.Objects(r => c.EntityOf(r) is { } e && e.Location == c.Actor.Id);
        if (targets is null)
        {
            return;
        }

        if (targets.Count == 0)
        {
            c.Fail("You aren't carrying anything.");
            return;
        }

        foreach (var target in targets)
        {
            var prefix = targets.Count > 1 ? $"{target.Name}: " : string.Empty;
            if (c.EntityOf(target) is not { } entity || !items.IsCarriedBy(entity, c.Actor))
            {
                c.Say(prefix + "You aren't carrying that.");
                continue;
            }

            PutDown(c, entity);
            c.Say(prefix + "Dropped.");
        }
    }

    internal static void PutDown(ActionContext c, Entity entity)
    {
        var cause = c.Cause($"you put down {c.Game.Items.Definite(entity)}");
        c.Game.Equipment.TakeOff(c.Actor, entity, cause);
        c.Ledger.Move(entity.Id, EntityId.None, cause);
        c.Ledger.SetPosition(entity.Id, c.Actor.Position, cause);
    }

    private static void Put(ActionContext c)
    {
        var items = c.Game.Items;
        if (c.Frame.Indirect is not { } indirect)
        {
            if (c.Frame.Find("down") is null && c.Frame.DirectObject is not null)
            {
                c.Fail("Where do you want to put it?");
            }

            return;
        }

        var into = c.One(indirect.Noun);
        if (into is null)
        {
            return;
        }

        if (c.EntityOf(into) is not { } container || !items.IsContainer(container))
        {
            c.Fail($"You can't put things {indirect.Preposition} that.");
            return;
        }

        if (!items.IsOpenContainer(container))
        {
            c.Fail($"{Text.Capitalise(items.Definite(container))} is closed.");
            return;
        }

        var targets = c.Objects(r => c.EntityOf(r) is { } e && e.Location == c.Actor.Id && e != container);
        if (targets is null)
        {
            return;
        }

        var capacity = double.Parse(items.Parameters(container, "container").GetValueOrDefault("capacity", "10"), CultureInfo.InvariantCulture);
        foreach (var target in targets)
        {
            var prefix = targets.Count > 1 ? $"{target.Name}: " : string.Empty;
            if (c.EntityOf(target) is not { } entity || entity == container || entity.Kind != EntityKind.Item)
            {
                c.Say(prefix + "You can't do that.");
                continue;
            }

            if (items.IsCarriedBy(container, entity))
            {
                c.Say(prefix + "You can't put something inside itself.");
                continue;
            }

            if (items.Contents(container).Sum(items.Weight) + items.Weight(entity) > capacity)
            {
                c.Say(prefix + $"There's no room in {items.Definite(container)}.");
                continue;
            }

            var cause = c.Cause($"you put {items.Definite(entity)} in {items.Definite(container)}");
            c.Game.Equipment.TakeOff(c.Actor, entity, cause);
            c.Ledger.SetPosition(entity.Id, null, cause);
            c.Ledger.Move(entity.Id, container.Id, cause);
            c.Say(prefix + "Done.");
        }
    }

    private static void Give(ActionContext c)
    {
        var items = c.Game.Items;
        var to = c.Frame.Find("to");
        if (to is null || c.One(to) is not { } recipient || c.EntityOf(recipient) is not { Kind: EntityKind.Npc } npc)
        {
            if (!c.Failed)
            {
                c.Fail("Give it to whom?");
            }

            return;
        }

        var target = c.One(c.Frame.DirectObject);
        if (target is null || c.EntityOf(target) is not { } entity || !items.IsCarriedBy(entity, c.Actor))
        {
            if (!c.Failed)
            {
                c.Fail("You aren't carrying that.");
            }

            return;
        }

        var cause = c.Cause($"you give {items.Definite(entity)} to {npc.Name}");
        c.Game.Equipment.TakeOff(c.Actor, entity, cause);
        c.Ledger.Move(entity.Id, npc.Id, cause);
        c.Ledger.Adjust(npc.Id, new StatKey(CoreStats.Obligation, c.Actor.Id), 1, cause);
        c.Ledger.SetFact(new FactKey(Id.Of("base", "gave"), c.Actor.Id, npc.Id), entity.Template.ToString(), cause);
        c.Game.Gossip.Deed("kindness", npc, cause, npc.Name, items.Indefinite(entity));
        c.Say($"{c.Game.People.Subject(npc)} takes {items.Definite(entity)}{(c.Game.People.Leans(npc, "generous") ? " with a warm smile" : string.Empty)}.");
        c.Game.Radiant.Gave(c, npc, entity);
    }
}

/// <summary>A verb that items answer through their behaviours: eat, drink, wear, light, open...</summary>
internal sealed class BehaviourVerb(Id verb) : IVerbHandler
{
    public void Execute(ActionContext c)
    {
        var items = c.Game.Items;
        var targets = c.Objects();
        if (targets is null)
        {
            return;
        }

        foreach (var target in targets)
        {
            var prefix = targets.Count > 1 ? $"{target.Name}: " : string.Empty;
            if (c.EntityOf(target) is not { } entity || items.Definition(entity) is not { } definition)
            {
                c.Fail(prefix + $"You can't {c.Frame.VerbWord} that.");
                continue;
            }

            var handled = false;
            foreach (var (behaviour, parameters) in definition.Behaviours)
            {
                if (c.Game.Handlers.TryResolve<IItemBehaviour>(Id.Qualify(behaviour, "base"), out var handler)
                    && handler.Handle(verb, new ItemContext(c, entity, parameters)))
                {
                    handled = true;
                    break;
                }
            }

            if (!handled)
            {
                c.Fail(prefix + $"You can't {c.Frame.VerbWord} {items.Definite(entity)}.");
            }
        }
    }
}
