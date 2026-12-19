using System.Globalization;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;

namespace Quest.Engine.Runtime;

/// <summary>The engine's item behaviours. Packs combine them freely by name in item data.</summary>
internal sealed class BehavioursModule : IEngineModule
{
    public void Register(HandlerRegistry registry)
    {
        registry.Register<IItemBehaviour>(BuiltIns.Base("container"), new ContainerBehaviour());
        registry.Register<IItemBehaviour>(BuiltIns.Base("door"), new DoorBehaviour());
        registry.Register<IItemBehaviour>(BuiltIns.Base("lockable"), new LockableBehaviour());
        registry.Register<IItemBehaviour>(BuiltIns.Base("key"), new PassiveBehaviour());
        registry.Register<IItemBehaviour>(BuiltIns.Base("workstation"), new PassiveBehaviour());
        registry.Register<IItemBehaviour>(BuiltIns.Base("repairable"), new PassiveBehaviour());
        registry.Register<IItemBehaviour>(BuiltIns.Base("edible"), new ConsumableBehaviour(BuiltIns.Base("eat"), "eat"));
        registry.Register<IItemBehaviour>(BuiltIns.Base("drinkable"), new ConsumableBehaviour(BuiltIns.Base("drink"), "drink"));
        registry.Register<IItemBehaviour>(BuiltIns.Base("wearable"), new WearableBehaviour());
        registry.Register<IItemBehaviour>(BuiltIns.Base("light-source"), new LightSourceBehaviour());
        registry.Register<IItemBehaviour>(BuiltIns.Base("tool"), new PassiveBehaviour());
        registry.Register<IItemBehaviour>(BuiltIns.Base("weapon"), new PassiveBehaviour());
        registry.Register<IItemBehaviour>(BuiltIns.Base("block"), new PassiveBehaviour());
        registry.Register<IItemBehaviour>(BuiltIns.Base("gatherable"), new PassiveBehaviour());
    }

    internal static bool Holding(ItemContext c)
    {
        if (c.Action.Game.Items.IsCarriedBy(c.Item, c.Action.Actor))
        {
            return true;
        }

        c.Action.Fail($"You'd need to be holding {c.Action.Game.Items.Definite(c.Item)} first.");
        return false;
    }
}

/// <summary>Behaviours that only describe what an item is (a tool, a weapon, building material).</summary>
internal sealed class PassiveBehaviour : IItemBehaviour
{
    public bool Handle(Id verb, ItemContext context) => false;
}

internal sealed class ContainerBehaviour : IItemBehaviour
{
    public bool Handle(Id verb, ItemContext c)
    {
        if (verb.Name is not ("open" or "close"))
        {
            return false;
        }

        var name = c.Action.Game.Items.Definite(c.Item);
        if (c.Get("openable") != "true")
        {
            c.Action.Fail($"{Text.Capitalise(name)} doesn't open or close.");
            return true;
        }

        var open = verb.Name == "open";
        if (c.Item.Flag(Props.Open) == open)
        {
            c.Action.Fail($"{Text.Capitalise(name)} is already {(open ? "open" : "closed")}.");
            return true;
        }

        if (open && c.Action.Game.Doors.IsLocked(c.Item))
        {
            c.Action.Fail($"{Text.Capitalise(name)} is locked.");
            return true;
        }

        c.Action.Ledger.SetFlag(c.Item.Id, Props.Open, open, c.Action.Cause($"you {verb.Name} {name}"));
        var contents = open ? c.Action.Game.Items.Contents(c.Item).ToList() : [];
        c.Action.Say(open
            ? contents.Count == 0 ? $"You open {name}. It is empty." : $"You open {name}, revealing {c.Action.Game.Items.List(contents)}."
            : $"You close {name}.");
        return true;
    }
}

/// <summary>Food and drink: changes meters through the ledger and is used up.</summary>
internal sealed class ConsumableBehaviour(Id verb, string word) : IItemBehaviour
{
    public bool Handle(Id incoming, ItemContext c)
    {
        if (incoming != verb)
        {
            return false;
        }

        if (!ItemBehaviourHelpers.Holding(c))
        {
            return true;
        }

        var a = c.Action;
        var name = a.Game.Items.Definite(c.Item);
        var cause = a.Cause($"you {word} {name}");
        foreach (var (key, value) in c.Parameters)
        {
            var stat = Id.Qualify(key, "base");
            if (a.Game.Stats.Catalogue.Contains(stat) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount))
            {
                a.Ledger.Adjust(a.Actor.Id, stat, amount, cause);
            }
        }

        var uses = c.Item.Property(Props.Uses) is { } u ? int.Parse(u, CultureInfo.InvariantCulture) : 1;
        if (uses > 1)
        {
            a.Ledger.SetProperty(c.Item.Id, Props.Uses, (uses - 1).ToString(CultureInfo.InvariantCulture), cause);
            a.Say($"You {word} from {name}. That's better.");
        }
        else
        {
            a.Ledger.Despawn(c.Item.Id, cause);
            a.Say(word == "eat" ? $"You eat {name}. Delicious." : $"You drink {name} down to the last drop.");
        }

        return true;
    }
}

internal sealed class WearableBehaviour : IItemBehaviour
{
    public bool Handle(Id verb, ItemContext c)
    {
        if (verb.Name is not ("wear" or "remove"))
        {
            return false;
        }

        var a = c.Action;
        var name = a.Game.Items.Definite(c.Item);
        if (verb.Name == "wear")
        {
            if (!ItemBehaviourHelpers.Holding(c))
            {
                return true;
            }

            if (c.Item.Flag(Props.Worn))
            {
                a.Fail("You're already wearing it.");
                return true;
            }

            var slot = c.Get("slot");
            if (slot is not null && a.Game.Items.Contents(a.Actor).Any(i => i.Flag(Props.Worn) && a.Game.Items.Parameters(i, "wearable").GetValueOrDefault("slot") == slot))
            {
                a.Fail($"You're already wearing something there.");
                return true;
            }

            a.Ledger.SetFlag(c.Item.Id, Props.Worn, true, a.Cause($"you put on {name}"));
            foreach (var (key, value) in c.Parameters.Where(p => p.Key != "slot"))
            {
                var stat = Id.Qualify(key, "base");
                if (a.Game.Stats.Catalogue.Contains(stat) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount))
                {
                    a.Ledger.Adjust(a.Actor.Id, stat, amount, new Cause($"wearing {name}", Id.Of("base", "worn"), a.Actor.Id), Duration.Permanent, source: c.Item.Id);
                }
            }

            a.Say($"You put on {name}.");
        }
        else
        {
            if (!c.Item.Flag(Props.Worn))
            {
                a.Fail("You aren't wearing that.");
                return true;
            }

            a.Ledger.SetFlag(c.Item.Id, Props.Worn, false, a.Cause($"you take off {name}"));
            foreach (var modifier in a.Actor.Stats.Modifiers.Where(m => m.Source == c.Item.Id).ToList())
            {
                a.Ledger.RemoveModifier(a.Actor.Id, modifier.Id, a.Cause($"you take off {name}"));
            }

            a.Say($"You take off {name}.");
        }

        return true;
    }
}

/// <summary>Lamps and torches: need a flame to light, and burn fuel while lit.</summary>
internal sealed class LightSourceBehaviour : IItemBehaviour
{
    public bool Handle(Id verb, ItemContext c)
    {
        if (verb.Name is not ("light" or "extinguish"))
        {
            return false;
        }

        var a = c.Action;
        var items = a.Game.Items;
        var name = items.Definite(c.Item);
        if (verb.Name == "light")
        {
            if (c.Item.Flag(Props.Lit))
            {
                a.Fail($"{Text.Capitalise(name)} is already lit.");
                return true;
            }

            if (c.Item.Property(Props.Fuel) is { } fuel && double.Parse(fuel, CultureInfo.InvariantCulture) <= 0)
            {
                a.Fail($"{Text.Capitalise(name)} has burned out.");
                return true;
            }

            var place = a.Game.PlaceOf(a.Actor);
            var flame = items.AllCarried(a.Actor).Any(i => i != c.Item && (i.Flag(Props.Lit) || items.Parameters(i, "tool").GetValueOrDefault("kinds")?.Split(',').Contains("fire") == true))
                || place?.Area?.Tags.Contains("fire") == true;
            if (!flame)
            {
                a.Fail("You have nothing to light it with.");
                return true;
            }

            a.Ledger.SetFlag(c.Item.Id, Props.Lit, true, a.Cause($"you light {name}"));
            a.Say($"{Text.Capitalise(name)} is now lit.");
        }
        else
        {
            if (!c.Item.Flag(Props.Lit))
            {
                a.Fail($"{Text.Capitalise(name)} isn't lit.");
                return true;
            }

            a.Ledger.SetFlag(c.Item.Id, Props.Lit, false, a.Cause($"you put out {name}"));
            a.Say($"{Text.Capitalise(name)} is now out.");
        }

        return true;
    }
}

internal static class ItemBehaviourHelpers
{
    public static bool Holding(ItemContext c) => BehavioursModule.Holding(c);
}

/// <summary>Burns lamp fuel while lit; a lamp that runs dry goes out.</summary>
internal sealed class LightFuelSystem : ITurnSystem
{
    public void AfterAction(GameSession game, GameOutput output, TimeSpan elapsed)
    {
        foreach (var item in game.World.Entities.Where(e => e.Flag(Props.Lit) && e.Property(Props.Fuel) is not null).ToList())
        {
            var fuel = double.Parse(item.Property(Props.Fuel)!, CultureInfo.InvariantCulture) - elapsed.TotalMinutes;
            var cause = Cause.Of($"{game.Items.Definite(item)} burns");
            game.Ledger.SetProperty(item.Id, Props.Fuel, Math.Max(0, fuel).ToString("0.##", CultureInfo.InvariantCulture), cause);
            if (fuel <= 0)
            {
                game.Ledger.SetFlag(item.Id, Props.Lit, false, Cause.Of($"{game.Items.Definite(item)} runs out of fuel"));
                if (game.Items.IsCarriedBy(item, game.Player) || game.PlaceOf(item) == game.CurrentPlace)
                {
                    output.Notice($"{Text.Capitalise(game.Items.Definite(item))} flickers and goes out.");
                }
            }
            else if (fuel <= 10 && fuel + elapsed.TotalMinutes > 10 && game.Items.IsCarriedBy(item, game.Player))
            {
                output.Notice($"{Text.Capitalise(game.Items.Definite(item))} is burning low.");
            }
        }
    }
}

/// <summary>
/// Hunger, thirst and fatigue rise with time and shelter and fire warm you; the survival preset sets
/// how fast, and whether going without hurts (Realistic, never below a floor) or kills (Brutal).
/// </summary>
internal sealed class NeedsSystem : ITurnSystem
{
    /// <summary>Set while the player sleeps: fatigue falls instead of rising, and wounds heal.</summary>
    internal static readonly Id Sleeping = Id.Of("base", "sleeping");

    public void AfterAction(GameSession game, GameOutput output, TimeSpan elapsed)
    {
        var hours = elapsed.TotalHours;
        if (hours <= 0 || game.Over)
        {
            return;
        }

        var preset = game.Survival;
        var player = game.Player;
        var stats = game.Stats;
        var cause = Cause.Of("time passing");
        var asleep = player.Flag(Sleeping);
        var before = (Hunger: stats.Value(player.Id, CoreStats.Hunger), Thirst: stats.Value(player.Id, CoreStats.Thirst),
            Fatigue: stats.Value(player.Id, CoreStats.Fatigue), Warmth: stats.Value(player.Id, CoreStats.Warmth));

        // Asleep, the body runs slower: half as hungry and thirsty, and rested rather than tired.
        var pace = asleep ? 0.5 : 1;
        game.Ledger.Adjust(player.Id, CoreStats.Hunger, (preset?.Hunger ?? 4) * hours * pace, cause);
        game.Ledger.Adjust(player.Id, CoreStats.Thirst, (preset?.Thirst ?? 5) * hours * pace, cause);
        if (!asleep)
        {
            game.Ledger.Adjust(player.Id, CoreStats.Fatigue, (preset?.Fatigue ?? 3) * hours, cause);
        }

        // Shelter warms you back up, and a fire faster still.
        var place = game.PlaceOf(player);
        var fire = NearFire(game, player);
        if ((place is { IsCovered: true } || fire) && before.Warmth < 100)
        {
            game.Ledger.Adjust(player.Id, CoreStats.Warmth, (fire ? 30 : 12) * hours, Cause.Of(fire ? "the warmth of a fire" : "shelter"));
        }

        var hunger = stats.Value(player.Id, CoreStats.Hunger);
        var thirst = stats.Value(player.Id, CoreStats.Thirst);
        var fatigue = stats.Value(player.Id, CoreStats.Fatigue);
        var warmth = stats.Value(player.Id, CoreStats.Warmth);
        void Crossed(double was, double now, double line, string text)
        {
            if (was < line && now >= line)
            {
                output.Notice(text);
            }
        }

        Crossed(before.Hunger, hunger, 60, "Your stomach growls.");
        Crossed(before.Hunger, hunger, 90, "You are weak with hunger.");
        Crossed(before.Thirst, thirst, 60, "Your mouth is dry.");
        Crossed(before.Thirst, thirst, 90, "Your tongue sticks to the roof of your mouth. You need water.");
        Crossed(before.Fatigue, fatigue, 75, "You are flagging. You could do with some sleep.");
        Crossed(before.Fatigue, fatigue, 95, "Your eyes keep closing. You need to sleep.");
        Crossed(-before.Warmth, -warmth, -40, "You are shivering hard.");
        Crossed(-before.Warmth, -warmth, -15, "The cold is in your bones. Find shelter or a fire.");

        var suffering = (hunger >= 100 ? 1 : 0) + (thirst >= 100 ? 1 : 0) + (warmth <= 10 ? 1 : 0) + (fatigue >= 100 ? 1 : 0);
        var health = stats.Value(player.Id, CoreStats.Health);
        var harm = preset?.Harm ?? 2;
        var floor = preset?.Floor ?? 15;
        if (harm > 0 && suffering > 0 && health > floor)
        {
            var loss = Math.Min(harm * suffering * hours, health - floor);
            game.Ledger.Adjust(player.Id, CoreStats.Health, -loss, Cause.Of("hunger, thirst, cold and exhaustion"));
            CombatSystem.CheckDeath(game, output, "You collapse, and the cold and hunger finish what they started.");
        }
        else if (asleep && suffering == 0 && health < 100)
        {
            game.Ledger.Adjust(player.Id, CoreStats.Health, Math.Min(100 - health, (preset?.Healing ?? 4) * hours), Cause.Of("a night's rest"));
        }

        if (asleep)
        {
            game.Ledger.SetFlag(player.Id, Sleeping, false, Cause.Of("you wake"));
        }
    }

    /// <summary>A worn item's insulation: its stat (scaled by condition), or its wearable warmth.</summary>
    internal static double Insulation(GameSession game, Entity item)
    {
        var stat = Id.Of("base", "insulation");
        if (game.Stats.Catalogue.Contains(stat) && game.Stats.Value(item.Id, stat) is var insulation and > 0)
        {
            return insulation * (0.5 + (0.5 * game.Items.Condition(item)));
        }

        return game.Items.Parameters(item, "wearable").TryGetValue("warmth", out var w)
            && double.TryParse(w, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
    }

    /// <summary>A fire at hand: a lit fire item here, a place tagged <c>fire</c>, or a hearth feature.</summary>
    internal static bool NearFire(GameSession game, Entity actor) =>
        Crafting.StationAt(game, actor, "fire")
        || (game.PlaceOf(actor) is { } place && game.Items.ItemsIn(place).Any(i => i.Flag(Props.Lit) && game.Items.Nouns(i).Contains("fire")));
}
