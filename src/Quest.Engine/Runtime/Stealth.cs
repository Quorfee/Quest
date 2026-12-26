using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;

namespace Quest.Engine.Runtime;

/// <summary>
/// Sneaking against perception and light, what belongs to whom, and crime: witnesses, the bounty they
/// put on your head, and the guards who come to collect it.
/// </summary>
public sealed class Stealth(GameSession game)
{
    /// <summary>Set while someone moves stealthily.</summary>
    public static readonly Id Sneaking = Id.Of("base", "sneaking");

    /// <summary>Set on a being once it has noticed the sneaking player.</summary>
    public static readonly Id Aware = Id.Of("base", "aware");

    /// <summary>Who a thing belongs to, by entity number, when it isn't plain from where it is.</summary>
    public static readonly Id Owner = Id.Of("base", "owned-by");

    /// <summary>Set on a stolen thing: whom it was taken from, by entity number.</summary>
    public static readonly Id Stolen = Id.Of("base", "stolen-from");

    /// <summary>The player's bounty, in the smallest coin.</summary>
    public static readonly Id Bounty = Id.Of("base", "bounty");

    /// <summary>Set on someone you attacked without cause, so killing them is murder.</summary>
    public static readonly Id Provoked = Id.Of("base", "provoked");

    private static readonly Id SneakingSkill = Id.Of("base", "sneaking");
    private static readonly Id AwarenessSkill = Id.Of("base", "awareness");

    /// <summary>What crimes cost, in the smallest coin, before what was taken is added.</summary>
    public static IReadOnlyDictionary<string, int> Fines { get; } = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["theft"] = 10,
        ["trespass"] = 10,
        ["assault"] = 40,
        ["murder"] = 300,
    };

    public bool IsSneaking(Entity who) => who.Flag(Sneaking);

    public int BountyOf(Entity who) =>
        int.TryParse(who.Property(Bounty), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bounty) ? bounty : 0;

    /// <summary>How hard someone is to notice: sneaking skill and darkness help; lamps and heavy armour don't.</summary>
    public int Concealment(Entity who)
    {
        var place = game.PlaceOf(who);
        var dark = place is not null && game.Light.Ambient(place) is LightLevel.Dark or LightLevel.Dim;
        var lamp = game.Items.AllCarried(who).Any(i => i.Flag(Props.Lit));
        if (!IsSneaking(who))
        {
            return 5 + (dark && !lamp ? 3 : 0);
        }

        var heavy = game.Equipment.Worn(who).Sum(game.Items.Weight) >= 8 ? 3 : 0;
        return 10 + game.Stats.Bonus(who.Id, CoreStats.Agility) + (Level(who, SneakingSkill) / 5) + (int)game.Perks.Bonus(who.Id, "sneak")
            + (dark && !lamp ? 5 + (int)game.Perks.Bonus(who.Id, "sneak-dark") : 0)
            - (lamp ? 4 : 0) - heavy;
    }

    /// <summary>Whether an observer notices someone this moment: a roll on their wits against the other's concealment.</summary>
    public bool Notices(Entity observer, Entity who)
    {
        if (observer.Flag(Props.Dead) || observer == who)
        {
            return false;
        }

        var asleep = observer.Flag(PeopleService.Asleep) ? 15 : 0;
        var place = game.PlaceOf(who);
        var dark = place is not null && game.Light.Ambient(place) == LightLevel.Dark && !game.Items.AllCarried(who).Any(i => i.Flag(Props.Lit))
            && game.People.CreatureOf(observer) is not { Undead: true };
        if (!IsSneaking(who) && asleep == 0 && !dark)
        {
            // Someone making no effort to hide, in the light, is simply seen.
            return true;
        }

        var wits = game.Random.Next(1, 21) + game.Stats.Bonus(observer.Id, CoreStats.Wisdom)
            + (Level(observer, AwarenessSkill) / 5) + (int)game.Perks.Bonus(observer.Id, "perception") - asleep;
        var noticed = wits >= Concealment(who);
        if (IsSneaking(who) && observer.Kind is EntityKind.Npc or EntityKind.Creature)
        {
            game.Skills.Practise(who.Id, SneakingSkill, noticed ? 0.5 : 1, Cause.Of("moving unseen"));
            if (noticed)
            {
                game.Ledger.SetFlag(observer.Id, Aware, true, Cause.Of($"{observer.Name} spots you"));
            }
        }

        return noticed;
    }

    /// <summary>The people in the place who see someone do something, the victim aside.</summary>
    public IReadOnlyList<Entity> Witnesses(Entity who, Entity? victim = null)
    {
        if (game.PlaceOf(who) is not { } place)
        {
            return [];
        }

        return [.. game.BeingsIn(place)
            .Where(b => b.Kind == EntityKind.Npc && b != victim && !b.Flag(Props.Dead) && !b.Flag(PeopleService.Asleep))
            .Where(b => Notices(b, who))];
    }

    /// <summary>Who a thing belongs to: its mark, its container's owner, or whoever carries it.</summary>
    public Entity? OwnerOf(Entity item)
    {
        if (item.Property(Owner) is { } mark && long.TryParse(mark, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
        {
            return game.World.Find(new EntityId(id));
        }

        if (!item.Location.IsNone && game.World.Find(item.Location) is { } holder)
        {
            return holder.Kind is EntityKind.Npc or EntityKind.Player ? holder : OwnerOf(holder) ?? game.Doors.OwnerOf(holder);
        }

        return null;
    }

    /// <summary>
    /// Records a crime against someone. If anyone saw it (the victim included, when awake and alive),
    /// the bounty rises, the news spreads and the victim's faction hears of it. Returns those who saw.
    /// </summary>
    public IReadOnlyList<Entity> Crime(string kind, Entity victim, Cause cause, int worth = 0, bool victimSaw = false)
    {
        var witnesses = Witnesses(game.Player, victim).ToList();
        if (victimSaw && !victim.Flag(Props.Dead))
        {
            witnesses.Add(victim);
        }

        if (witnesses.Count == 0)
        {
            return witnesses;
        }

        var fine = Fines.GetValueOrDefault(kind, 10) + (worth * 2);
        game.Ledger.SetProperty(game.Player.Id, Bounty, (BountyOf(game.Player) + fine).ToString(CultureInfo.InvariantCulture), cause);
        var gossip = kind is "theft" or "trespass" ? "theft" : kind is "murder" ? "death" : "attack";
        foreach (var witness in witnesses)
        {
            game.Gossip.Learn(witness, gossip, victim, 0, witness.Id, [victim.Name, victim.Name], cause);
        }

        game.Factions.Witnessed(gossip, victim, witnesses, cause);
        return witnesses;
    }

    /// <summary>Takes a thing from its owner: marks it stolen and makes it the taker's.</summary>
    public void MarkStolen(Entity item, Entity from, Cause cause)
    {
        game.Ledger.SetProperty(item.Id, Stolen, from.Id.Value.ToString(CultureInfo.InvariantCulture), cause);
        game.Ledger.SetProperty(item.Id, Owner, null, cause);
        game.Ledger.SetProperty(item.Id, Market.StockProp, null, cause);
    }

    /// <summary>Clears the bounty and gives stolen things back. Returns what was taken back.</summary>
    public IReadOnlyList<Entity> Settle(Entity who, Cause cause)
    {
        game.Ledger.SetProperty(who.Id, Bounty, null, cause);
        var stolen = game.Items.AllCarried(who).Where(i => i.Property(Stolen) is not null).ToList();
        foreach (var item in stolen)
        {
            game.Equipment.TakeOff(who, item, cause);
            var owner = long.TryParse(item.Property(Stolen), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? game.World.Find(new EntityId(id)) : null;
            game.Ledger.SetProperty(item.Id, Stolen, null, cause);
            if (owner is { } back && !back.Flag(Props.Dead))
            {
                game.Ledger.Move(item.Id, back.Id, cause);
            }
            else
            {
                game.Ledger.Despawn(item.Id, cause);
            }
        }

        return stolen;
    }

    /// <summary>A guard able to arrest the player here: awake, peaceable and alive.</summary>
    public Entity? GuardHere()
    {
        if (game.CurrentPlace is not { } place)
        {
            return null;
        }

        return game.BeingsIn(place).FirstOrDefault(b =>
            b.Kind == EntityKind.Npc && !b.Flag(Props.Dead) && !b.Flag(Props.Hostile) && !b.Flag(PeopleService.Asleep)
            && game.People.OccupationOf(b) is { } occupation && occupation.Enforces);
    }

    private int Level(Entity who, Id skill) => game.Content.Skills.ContainsKey(skill) ? game.Skills.Level(who.Id, skill) : 0;
}

/// <summary>Guards who see a wanted player step up to arrest them; ignoring them is resisting arrest.</summary>
internal sealed class LawSystem : ITurnSystem
{
    /// <summary>The guard waiting on the player's answer, and the turn they asked.</summary>
    internal static readonly Id Arrest = Id.Of("base", "arrest");

    public void AfterAction(GameSession game, GameOutput output, TimeSpan elapsed)
    {
        var player = game.Player;
        if (game.Over)
        {
            return;
        }

        var stealth = game.Stealth;
        if (player.Property(Arrest) is { } pending)
        {
            var parts = pending.Split('|');
            var guard = game.World.Find(new EntityId(long.Parse(parts[0], CultureInfo.InvariantCulture)));
            if (int.Parse(parts[1], CultureInfo.InvariantCulture) < game.Turns)
            {
                var cause = Cause.Of("you resist arrest");
                game.Ledger.SetProperty(player.Id, Arrest, null, cause);
                if (guard is not null && !guard.Flag(Props.Dead) && game.PlaceOf(guard) == game.CurrentPlace)
                {
                    game.Ledger.SetFlag(guard.Id, Props.Hostile, true, cause);
                    game.Ledger.SetProperty(player.Id, Stealth.Bounty, (stealth.BountyOf(player) + 20).ToString(CultureInfo.InvariantCulture), cause);
                    output.Say($"“Resisting, are we?” {game.People.Subject(guard)} draws a weapon and comes for you.");
                }
            }

            return;
        }

        if (stealth.BountyOf(player) <= 0 || stealth.GuardHere() is not { } law || !stealth.Notices(law, player))
        {
            return;
        }

        game.Ledger.SetProperty(player.Id, Arrest, $"{law.Id.Value.ToString(CultureInfo.InvariantCulture)}|{game.Turns.ToString(CultureInfo.InvariantCulture)}", Cause.Of($"{law.Name} recognises you"));
        output.Say($"{game.People.Subject(law)} steps into your path. “Stop right there. You're wanted, and the fine stands at {game.Purse.Describe(stealth.BountyOf(player))}. Pay it, or come quietly.”");
        output.Notice("[PAY FINE, SUBMIT, or take your chances.]");
    }
}
