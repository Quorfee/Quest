using System.Globalization;
using Quest.Engine.Core;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Parsing;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>Sneaking, picking locks, stealing, and settling up with the law.</summary>
internal sealed class StealthVerbs : IEngineModule
{
    private static readonly Id Lockpicking = BuiltIns.Base("lockpicking");
    private static readonly Id Pickpocket = BuiltIns.Base("pickpocket");

    public void Register(HandlerRegistry registry)
    {
        registry.Register<IVerbHandler>(BuiltIns.Base("sneak"), new Verb(Sneak));
        registry.Register<IVerbHandler>(BuiltIns.Base("picklock"), new Verb(PickLock));
        registry.Register<IVerbHandler>(BuiltIns.Base("steal"), new Verb(Steal));
        registry.Register<IVerbHandler>(BuiltIns.Base("fine"), new Verb(PayFine));
        registry.Register<IVerbHandler>(BuiltIns.Base("jail"), new Verb(GoQuietly));
    }

    private static void Sneak(ActionContext c)
    {
        var stealth = c.Game.Stealth;
        var on = c.Frame.VerbWord is not ("stop sneaking" or "stand up" or "stand tall" or "walk normally");

        if (on == stealth.IsSneaking(c.Actor))
        {
            c.Fail(on ? "You're already moving as quietly as you can." : "You aren't sneaking.");
            return;
        }

        c.Ledger.SetFlag(c.Actor.Id, Stealth.Sneaking, on, c.Cause(on ? "you start to sneak" : "you stop sneaking"));
        c.Elapsed = TimeSpan.Zero;
        if (!on)
        {
            c.Say("You straighten up and walk normally.");
            return;
        }

        var place = c.Game.PlaceOf(c.Actor);
        var dark = place is not null && c.Game.Light.Ambient(place) is LightLevel.Dark or LightLevel.Dim;
        var lamp = c.Game.Items.AllCarried(c.Actor).Any(i => i.Flag(Props.Lit));
        c.Say("You crouch low and move softly." + (lamp ? " The light you carry will give you away, though." : dark ? " The darkness is your friend." : string.Empty));
    }

    /// <summary>Opens a lock without its key: picks, a steady hand, and a skill that grows with every try.</summary>
    private static void PickLock(ActionContext c)
    {
        var game = c.Game;
        if (c.Frame.DirectObject is not { } phrase)
        {
            c.Fail("Pick the lock on what?");
            return;
        }

        if (c.One(phrase) is not { } found || c.EntityOf(found) is not { } target)
        {
            return;
        }

        var name = game.Items.Definite(target);
        if (!game.Doors.HasLock(target))
        {
            c.Fail($"{Text.Capitalise(name)} has no lock.");
            return;
        }

        if (!game.Doors.IsLocked(target))
        {
            c.Fail($"{Text.Capitalise(name)} isn't locked.");
            return;
        }

        var picks = game.Items.AllCarried(c.Actor).FirstOrDefault(i =>
            game.Items.Parameters(i, "tool").GetValueOrDefault("kinds")?.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Contains("lockpick") == true);
        if (picks is null)
        {
            c.Fail("You'd need lockpicks.");
            return;
        }

        var cause = c.Cause($"you pick the lock on {name}");
        var difficulty = int.TryParse(game.Items.Parameters(target, "lockable").GetValueOrDefault("difficulty"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) ? d : 12;
        var level = game.Content.Skills.ContainsKey(Lockpicking) ? game.Skills.Level(c.Actor.Id, Lockpicking) : 0;
        var roll = game.Random.Next(1, 21) + game.Stats.Bonus(c.Actor.Id, CoreStats.Dexterity) + (level / 5) + (int)game.Perks.Bonus(c.Actor.Id, "lockpick");
        if (game.Content.Skills.ContainsKey(Lockpicking))
        {
            game.Skills.Practise(c.Actor.Id, Lockpicking, difficulty / 6.0, cause);
        }

        c.Elapsed = TimeSpan.FromMinutes(5);
        var owner = game.Doors.OwnerOf(target);
        if (roll < difficulty)
        {
            var snap = game.Random.NextDouble() < 0.35 * (1 - Math.Min(1, game.Perks.Bonus(c.Actor.Id, "pick-care")));
            if (snap)
            {
                c.Ledger.Despawn(picks.Id, cause);
                c.Say($"You work at the lock on {name}, but the pick snaps off in it.");
            }
            else
            {
                c.Say($"You work at the lock on {name}, but it won't give.");
            }

            return;
        }

        c.Ledger.SetFlag(target.Id, DoorService.Locked, false, cause);
        game.Events.Publish(new LockOpened(target.Id, c.Actor.Id, "pick"));
        c.Say($"The last pin lifts, and the lock on {name} gives with a click.");
        if (owner is not null && owner != c.Actor && game.Stealth.Crime("trespass", owner, cause).Count > 0)
        {
            c.Say("Someone saw you do it.");
        }
    }

    /// <summary>
    /// Takes something from a person without their noticing: "steal the key from the miller", "steal
    /// rope from the merchant", or "pickpocket the miller" for whatever comes to hand.
    /// </summary>
    private static void Steal(ActionContext c)
    {
        var game = c.Game;
        var items = game.Items;
        var fromPhrase = c.Frame.Find("from", "off");
        Entity? victim = null;
        if (fromPhrase is not null)
        {
            if (c.One(fromPhrase) is not { } who)
            {
                return;
            }

            victim = c.EntityOf(who);
        }
        else if (c.Frame.DirectObject is { } direct && c.One(direct) is { } only && c.EntityOf(only) is { Kind: EntityKind.Npc } npc)
        {
            victim = npc;
        }

        if (c.Failed)
        {
            return;
        }

        if (victim is not { Kind: EntityKind.Npc } || victim.Flag(Props.Dead))
        {
            c.Fail(victim is null ? "Steal from whom?" : "You can only pick a living person's pocket.");
            return;
        }

        if (game.Market.IsShop(victim))
        {
            game.Market.Stock(victim);
        }

        var carried = items.Contents(victim).Where(i => !i.Flag(Props.Worn) && !i.Flag(Props.Wielded)).ToList();
        Entity? item = null;
        var coins = 0.0;
        if (fromPhrase is not null && c.Frame.DirectObject is { } wanted && !IsCoins(wanted.Text))
        {
            var match = game.Resolver.Resolve(wanted, [.. carried.Select(i => Referent.ForEntity(i, items.Nouns(i), items.Adjectives(i)))]);
            if (match is not Resolution.Found { Referents.Count: > 0 } f || c.EntityOf(f.Referents[0]) is not { } chosen)
            {
                c.Fail($"{c.Game.People.Subject(victim)} doesn't seem to have that about them.");
                return;
            }

            item = chosen;
        }
        else if (c.Frame.DirectObject is { } d && IsCoins(d.Text) || carried.Count == 0)
        {
            coins = Math.Floor(game.Purse.Total(victim) * (0.2 + (game.Random.NextDouble() * 0.3)));
        }
        else
        {
            item = carried[game.Random.Next(carried.Count)];
        }

        if (item is null && coins < 1)
        {
            c.Fail($"{c.Game.People.Subject(victim)} has nothing worth taking.");
            return;
        }

        var cause = c.Cause($"you steal from {victim.Name}");
        var level = game.Content.Skills.ContainsKey(Pickpocket) ? game.Skills.Level(c.Actor.Id, Pickpocket) : 0;
        var unseen = game.Stealth.IsSneaking(c.Actor) && !victim.Flag(Stealth.Aware) ? 3 : 0;
        var asleep = victim.Flag(PeopleService.Asleep) ? 10 : 0;
        var weight = item is null ? 0 : (int)Math.Min(6, items.Weight(item));
        var roll = game.Random.Next(1, 21) + game.Stats.Bonus(c.Actor.Id, CoreStats.Dexterity) + (level / 5) + (int)game.Perks.Bonus(c.Actor.Id, "pickpocket") + unseen + asleep - weight;
        var guard = 10 + game.Stats.Bonus(victim.Id, CoreStats.Wisdom) + (game.Content.Skills.ContainsKey(BuiltIns.Base("awareness")) ? game.Skills.Level(victim.Id, BuiltIns.Base("awareness")) / 5 : 0)
            + (int)game.Perks.Bonus(victim.Id, "perception");
        if (game.Content.Skills.ContainsKey(Pickpocket))
        {
            game.Skills.Practise(c.Actor.Id, Pickpocket, 1.5, cause);
        }

        if (roll < guard)
        {
            c.Say(victim.Flag(PeopleService.Asleep)
                ? $"{game.People.Subject(victim)} stirs and wakes with a start. “Thief!”"
                : $"{game.People.Subject(victim)} catches your wrist. “Thief! Get your hands off me!”");
            c.Ledger.SetFlag(victim.Id, PeopleService.Asleep, false, cause);
            c.Ledger.Adjust(victim.Id, new StatKey(PeopleService.Regard, c.Actor.Id), -25, cause);
            game.Stealth.Crime("theft", victim, cause, victimSaw: true);
            return;
        }

        string took;
        var worth = 0;
        if (item is not null)
        {
            if (items.Load(c.Actor) + items.Weight(item) > items.CarryLimit(c.Actor))
            {
                c.Fail("You couldn't carry that as well.");
                return;
            }

            worth = (int)(items.Definition(item)?.Value ?? 0);
            game.Stealth.MarkStolen(item, victim, cause);
            c.Ledger.Move(item.Id, c.Actor.Id, cause);
            took = items.Definite(item);
        }
        else
        {
            game.Purse.Pay(victim, coins, cause);
            game.Purse.Give(c.Actor, coins, cause);
            worth = (int)coins;
            took = game.Purse.Describe(coins);
        }

        c.Say($"Deftly, you lift {took} from {c.Game.People.Called(victim)} without their noticing.");
        if (game.Stealth.Crime("theft", victim, cause, worth).Count > 0)
        {
            c.Say("But someone else saw you do it.");
        }
    }

    private static bool IsCoins(string text) =>
        text.Split(' ').Any(w => w is "coins" or "coin" or "money" or "purse" or "copper" or "silver" or "gold");

    private static void PayFine(ActionContext c)
    {
        var game = c.Game;
        var bounty = game.Stealth.BountyOf(c.Actor);
        if (bounty <= 0)
        {
            c.Fail("You owe the law nothing.");
            return;
        }

        if (game.Stealth.GuardHere() is not { } guard)
        {
            c.Fail("There's no guard here to pay.");
            return;
        }

        if (!game.Purse.CanAfford(c.Actor, bounty))
        {
            c.Fail($"The fine is {game.Purse.Describe(bounty)}, and you haven't got it. You could SUBMIT to arrest instead.");
            return;
        }

        var cause = c.Cause("you pay your fine");
        game.Purse.Pay(c.Actor, bounty, cause);
        game.Purse.Give(guard, bounty, cause);
        c.Ledger.SetProperty(c.Actor.Id, LawSystem.Arrest, null, cause);
        var taken = game.Stealth.Settle(c.Actor, cause);
        c.Say($"You count out {game.Purse.Describe(bounty)} into {c.Game.People.Called(guard)}'s hand."
            + (taken.Count > 0 ? $" “And I'll have {items(taken)} back, thank you.”" : string.Empty)
            + " “That's an end of it. Keep out of trouble.”");

        string items(IReadOnlyList<Entity> things) => Text.List(things.Select(game.Items.Indefinite));
    }

    /// <summary>Gives yourself up: the stolen goods go back, and days pass in a cell to work off the fine.</summary>
    private static void GoQuietly(ActionContext c)
    {
        var game = c.Game;
        var bounty = game.Stealth.BountyOf(c.Actor);
        if (bounty <= 0 || game.Stealth.GuardHere() is not { } guard)
        {
            c.Fail(bounty <= 0 ? "You aren't wanted for anything." : "There's no guard here to give yourself up to.");
            return;
        }

        var cause = c.Cause("you go quietly");
        c.Ledger.SetProperty(c.Actor.Id, LawSystem.Arrest, null, cause);
        var taken = game.Stealth.Settle(c.Actor, cause);
        var days = Math.Clamp((int)Math.Ceiling(bounty / 50.0), 1, 7);
        c.Ledger.Advance(TimeSpan.FromDays(days), cause);
        c.Elapsed = TimeSpan.FromMinutes(10);
        c.Say($"{c.Game.People.Subject(guard)} takes your arm and marches you to the lock-up."
            + (taken.Count > 0 ? " What you stole is taken back." : string.Empty)
            + $" You spend {(days == 1 ? "a day and a night" : $"{days.ToString(CultureInfo.InvariantCulture)} days")} on bread and water before they turn you out, your debt paid.");
    }
}
