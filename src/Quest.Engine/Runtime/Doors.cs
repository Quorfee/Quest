using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>A lock was opened, by a key or another way. Hook for lockpicking, break-ins and crime (#67).</summary>
public sealed record LockOpened(EntityId Lock, EntityId By, string Method) : GameEvent;

/// <summary>
/// Doors and locks. A door is a fixture item standing in a doorway of the place graph: closed, it
/// blocks movement and sight through that portal; locked, it needs its key. Containers can be locked
/// too. Owners carry their keys and lock up at night.
/// </summary>
public sealed class DoorService(GameSession game)
{
    public static readonly Id Locked = Id.Of("base", "locked");

    /// <summary>The key that fits this lock, when the entity's own lock differs from its definition's.</summary>
    public static readonly Id LockKey = Id.Of("base", "lock-key");

    /// <summary>The NPC definition id of whoever owns this door or chest.</summary>
    public static readonly Id Owner = Id.Of("base", "owner");

    public bool IsDoor(Entity entity) => game.Items.Has(entity, "door");

    /// <summary>Every door in the world.</summary>
    public IEnumerable<Entity> All =>
        game.World.Entities.Where(e => e.Kind == EntityKind.Item && e.Position is not null && IsDoor(e)).OrderBy(e => e.Id.Value);

    /// <summary>The door hung in a portal's doorway, if any.</summary>
    public Entity? DoorOn(Portal portal) =>
        portal.Kind != PortalKind.Door ? null : All.FirstOrDefault(d => InDoorway(d.Position!.Value, portal.Cell));

    private static bool InDoorway(BlockPos door, BlockPos cell) =>
        Math.Abs(door.X - cell.X) <= 1 && Math.Abs(door.Y - cell.Y) <= 1 && Math.Abs(door.Z - cell.Z) <= 1
        && (door.X == cell.X || door.Y == cell.Y);

    /// <summary>The portals a door stands in, both ways.</summary>
    public IEnumerable<Portal> PortalsOf(Entity door) =>
        game.Places.Places.SelectMany(p => p.Portals).Where(p => p.Kind == PortalKind.Door && InDoorway(door.Position!.Value, p.Cell));

    /// <summary>True if a closed door stands in the portal.</summary>
    public bool IsClosed(Portal portal) => DoorOn(portal) is { } door && !door.Flag(Props.Open);

    public bool IsLocked(Entity entity) => entity.Flag(Locked);

    /// <summary>The key that fits a lock: the entity's own, or the one its definition names. Empty if no lock.</summary>
    public Id KeyFor(Entity entity)
    {
        if (entity.Property(LockKey) is { } own)
        {
            return Id.Parse(own);
        }

        var key = game.Items.Parameters(entity, "lockable").GetValueOrDefault("key");
        return key is null ? default : Id.Qualify(key, entity.Template.Namespace);
    }

    public bool HasLock(Entity entity) => game.Items.Has(entity, "lockable") || entity.Property(LockKey) is not null;

    public bool Fits(Entity key, Entity lockable) =>
        KeyFor(lockable) is { IsEmpty: false } needed && game.Content.IsA<ItemDefinition>(key.Template, needed);

    /// <summary>A carried key that fits, if any.</summary>
    public Entity? KeyCarried(Entity holder, Entity lockable) =>
        game.Items.AllCarried(holder).FirstOrDefault(k => Fits(k, lockable));

    /// <summary>True when the actor is inside, behind the door, where a bolt can be drawn without a key.</summary>
    public bool OnInnerSide(Entity actor, Entity door) =>
        IsDoor(door) && game.PlaceOf(actor) is { IsCovered: true } here && PortalsOf(door).Any(p => p.From == here);

    /// <summary>Opens or closes a door, both ways, recording why.</summary>
    public void Set(Entity door, bool open, bool locked, Cause cause)
    {
        if (door.Flag(Props.Open) != open)
        {
            game.Ledger.SetFlag(door.Id, Props.Open, open, cause);
        }

        if (IsLocked(door) != locked)
        {
            game.Ledger.SetFlag(door.Id, Locked, locked, cause);
        }
    }

    /// <summary>Hangs doors in the doorways the region asks for and gives owners their keys.</summary>
    internal void Fit(IEnumerable<(BuildingDefinition Building, BlockPos Cell)> doorways, Cause cause)
    {
        foreach (var (building, cell) in doorways)
        {
            if (building.Fitted is not { } fitting)
            {
                continue;
            }

            var door = game.Items.Spawn(fitting.Item, cause, position: cell);
            var state = fitting.State;
            Set(door, open: state == "open", locked: state == "locked", cause);
            if (!fitting.Key.IsEmpty)
            {
                game.Ledger.SetProperty(door.Id, LockKey, fitting.Key.ToString(), cause);
            }

            if (!fitting.Owner.IsEmpty)
            {
                game.Ledger.SetProperty(door.Id, Owner, fitting.Owner.ToString(), cause);
            }
        }
    }

    /// <summary>Owners carry a key to each lock of theirs.</summary>
    internal void HandOutKeys(Cause cause)
    {
        var locks = game.World.Entities.Where(e => e.Property(Owner) is not null && HasLock(e)).OrderBy(e => e.Id.Value).ToList();
        foreach (var owned in locks)
        {
            var owner = OwnerOf(owned);
            var key = KeyFor(owned);
            if (owner is null || key.IsEmpty || KeyCarried(owner, owned) is not null || game.Content.Find<ItemDefinition>(key) is null)
            {
                continue;
            }

            if (game.Content.Items.ContainsKey(key))
            {
                game.Items.Spawn(key, cause, owner.Id);
            }
        }
    }

    public Entity? OwnerOf(Entity owned) =>
        owned.Property(Owner) is { } id
            ? game.World.Entities.FirstOrDefault(e => e.Kind == EntityKind.Npc && e.Property(PeopleService.NpcDefinitionProp) == id)
            : null;
}

/// <summary>A door: opens and closes like a lid, both sides at once, unless it is locked.</summary>
internal sealed class DoorBehaviour : IItemBehaviour
{
    public bool Handle(Id verb, ItemContext c)
    {
        if (verb.Name is not ("open" or "close"))
        {
            return false;
        }

        var game = c.Action.Game;
        var name = game.Items.Definite(c.Item);
        var open = verb.Name == "open";
        if (c.Item.Flag(Props.Open) == open)
        {
            c.Action.Fail($"{Text.Capitalise(name)} is already {(open ? "open" : "closed")}.");
            return true;
        }

        if (open && game.Doors.IsLocked(c.Item))
        {
            c.Action.Fail($"{Text.Capitalise(name)} is locked.");
            return true;
        }

        c.Action.Ledger.SetFlag(c.Item.Id, Props.Open, open, c.Action.Cause($"you {verb.Name} {name}"));
        c.Action.Say(open ? $"You open {name}." : $"You close {name}.");
        return true;
    }
}

/// <summary>A lock on a door or container, opened by the key it names.</summary>
internal sealed class LockableBehaviour : IItemBehaviour
{
    public bool Handle(Id verb, ItemContext c)
    {
        if (verb.Name is not ("lock" or "unlock"))
        {
            return false;
        }

        var a = c.Action;
        var game = a.Game;
        var doors = game.Doors;
        var name = game.Items.Definite(c.Item);
        var locking = verb.Name == "lock";
        if (doors.IsLocked(c.Item) == locking)
        {
            a.Fail($"{Text.Capitalise(name)} is already {(locking ? "locked" : "unlocked")}.");
            return true;
        }

        if (locking && c.Item.Flag(Props.Open))
        {
            a.Fail($"You'd have to close {name} first.");
            return true;
        }

        // "unlock the door with the iron key": the named key must fit.
        Entity? key = null;
        if (a.Frame.Instrument is { } named)
        {
            if (a.One(named) is not { } referent || a.EntityOf(referent) is not { } chosen)
            {
                return true;
            }

            if (!doors.Fits(chosen, c.Item))
            {
                a.Fail($"{Text.Capitalise(game.Items.Definite(chosen))} doesn't fit {name}.");
                return true;
            }

            key = chosen;
        }

        var bolt = key is null && doors.OnInnerSide(a.Actor, c.Item);
        key ??= bolt ? null : doors.KeyCarried(a.Actor, c.Item);
        if (key is null && !bolt)
        {
            a.Fail($"You don't have the key to {name}.");
            return true;
        }

        var how = bolt ? "bolt" : "key";
        a.Ledger.SetFlag(c.Item.Id, DoorService.Locked, locking, a.Cause($"you {verb.Name} {name}"));
        if (!locking)
        {
            game.Events.Publish(new LockOpened(c.Item.Id, a.Actor.Id, how));
        }

        a.Say((bolt, locking) switch
        {
            (true, true) => $"You shoot the bolt on {name}.",
            (true, false) => $"You draw back the bolt on {name}.",
            (false, true) => $"You lock {name} with {game.Items.Definite(key!)}.",
            _ => $"You unlock {name} with {game.Items.Definite(key!)}.",
        });
        return true;
    }
}

/// <summary>Owners shut and lock their doors at dusk and open them in the morning, unless you're inside.</summary>
internal sealed class LockUpSystem : ITurnSystem
{
    private static readonly Id Phase = Id.Of("base", "lock-phase");

    public void AfterAction(GameSession game, GameOutput output, TimeSpan elapsed)
    {
        var night = game.Clock.Daylight.DaylightAt(game.Clock.Now) < 0.2;
        foreach (var door in game.Doors.All.Where(d => d.Property(DoorService.Owner) is not null).ToList())
        {
            var owner = game.Doors.OwnerOf(door);
            if (owner is null || owner.Flag(Props.Dead) || game.Doors.KeyCarried(owner, door) is null)
            {
                continue;
            }

            // Act once per dusk and dawn, so a door you open by day (or bolt) stays as you left it.
            var phase = night ? "night" : "day";
            if (door.Property(Phase) == phase)
            {
                continue;
            }

            // Never lock the player in or out from under them: wait until they've gone.
            var portals = game.Doors.PortalsOf(door).ToList();
            var here = game.CurrentPlace;
            if (night && portals.Any(p => p.From == here || p.To == here))
            {
                continue;
            }

            var cause = new Cause(night ? $"{owner.Name} locks up for the night" : $"{owner.Name} opens up for the day", default, owner.Id);
            game.Doors.Set(door, open: !night, locked: night, cause);
            game.Ledger.SetProperty(door.Id, Phase, phase, cause);
        }
    }
}
