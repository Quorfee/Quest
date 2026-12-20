using System.Globalization;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>Wielding, putting away, the equipment list, and enchanting.</summary>
internal sealed class EquipmentVerbs : IEngineModule
{
    private static readonly Id Enchanting = BuiltIns.Base("enchanting");

    public void Register(HandlerRegistry registry)
    {
        registry.Register<IVerbHandler>(BuiltIns.Base("wield"), new Verb(Wield));
        registry.Register<IVerbHandler>(BuiltIns.Base("sheathe"), new Verb(Sheathe));
        registry.Register<IVerbHandler>(BuiltIns.Base("equipment"), new Verb(List));
        registry.Register<IVerbHandler>(BuiltIns.Base("enchant"), new Verb(Enchant));
    }

    private static Entity? Carried(ActionContext c, Parsing.NounPhrase? phrase, string question)
    {
        if (phrase is null)
        {
            c.Fail(question);
            return null;
        }

        if (c.One(phrase) is not { } found)
        {
            return null;
        }

        if (c.EntityOf(found) is not { Kind: EntityKind.Item } item || !c.Game.Items.IsCarriedBy(item, c.Actor))
        {
            c.Fail("You aren't carrying that.");
            return null;
        }

        return item;
    }

    private static void Wield(ActionContext c)
    {
        var game = c.Game;
        if (Carried(c, c.Frame.DirectObject, "Wield what?") is not { } item)
        {
            return;
        }

        var name = game.Items.Definite(item);
        if (!game.Items.Has(item, "weapon"))
        {
            c.Fail($"{Text.Capitalise(name)} is no weapon.");
            return;
        }

        if (item.Flag(Props.Wielded))
        {
            c.Fail($"You already have {name} in hand.");
            return;
        }

        if (game.Items.IsBroken(item))
        {
            c.Fail($"{Text.Capitalise(name)} is broken.");
            return;
        }

        var before = game.Equipment.Wielded(c.Actor);
        game.Equipment.Wield(c.Actor, item, c.Cause($"you take up {name}"));
        c.Say(before is null
            ? $"You take {name} in hand."
            : $"You put away {game.Items.Definite(before)} and take {name} in hand.");
    }

    private static void Sheathe(ActionContext c)
    {
        var game = c.Game;
        var item = c.Frame.DirectObject is null
            ? game.Equipment.Wielded(c.Actor)
            : Carried(c, c.Frame.DirectObject, "Put away what?");
        if (c.Failed)
        {
            return;
        }

        if (item is null || !item.Flag(Props.Wielded))
        {
            c.Fail("You have nothing in hand.");
            return;
        }

        var name = game.Items.Definite(item);
        game.Equipment.TakeOff(c.Actor, item, c.Cause($"you put away {name}"));
        c.Say($"You put away {name}.");
    }

    private static void List(ActionContext c)
    {
        var game = c.Game;
        var equipment = game.Equipment;
        string Named(Entity item) =>
            game.Items.Indefinite(item) + (item.Property(Equipment.Enchanted) is { } word ? $", {word}" : string.Empty);

        var wielded = equipment.Wielded(c.Actor);
        c.Say(wielded is null ? "You have nothing in hand." : $"You are wielding {Named(wielded)}.");
        var worn = equipment.Worn(c.Actor)
            .OrderBy(i => equipment.SlotOf(i) is { } s && Equipment.Slots.Contains(s) ? Equipment.Slots.ToList().IndexOf(s) : 99)
            .Select(i => equipment.SlotOf(i) is { } slot ? $"{Named(i)} ({slot})" : Named(i))
            .ToList();
        if (worn.Count > 0)
        {
            c.Say($"You are wearing {Text.List(worn)}.");
        }

        c.Say(equipment.ProtectionSentence(c.Actor));
    }

    /// <summary>
    /// Binds an essence into a thing: magic strengthens a property the thing already has, never makes
    /// one from nothing, and the essence gives up what it held and crumbles.
    /// </summary>
    private static void Enchant(ActionContext c)
    {
        var game = c.Game;
        if (Carried(c, c.Frame.DirectObject, "Enchant what? (ENCHANT THE KNIFE WITH THE GARNET)") is not { } item)
        {
            return;
        }

        Entity? essence;
        if (c.Frame.Instrument is { } with)
        {
            essence = Carried(c, with, "With what?");
            if (essence is null)
            {
                return;
            }
        }
        else
        {
            essence = game.Items.AllCarried(c.Actor).FirstOrDefault(i => game.Items.Has(i, "essence"));
        }

        var name = game.Items.Definite(item);
        if (essence is null || !game.Items.Has(essence, "essence"))
        {
            c.Fail(essence is null
                ? $"You'd need something to bind into {name}: a stone with virtue in it, such as a garnet."
                : $"{Text.Capitalise(game.Items.Definite(essence))} has no virtue in it to bind.");
            return;
        }

        if (item.Property(Equipment.Enchanted) is { } already)
        {
            c.Fail($"{Text.Capitalise(name)} already holds an enchantment ({already}). It will take no more.");
            return;
        }

        var parameters = game.Items.Parameters(essence, "essence");
        var stat = parameters.GetValueOrDefault("stat") is { } s ? Id.Qualify(s, "base") : default;
        var wearer = parameters.GetValueOrDefault("wearer") is { } w ? Id.Qualify(w, "base") : default;
        if (!stat.IsEmpty && (!game.Stats.Catalogue.Contains(stat) || game.Stats.Value(item.Id, stat) <= 0))
        {
            var property = game.Stats.Catalogue.Contains(stat) ? game.Stats.Catalogue[stat].Name.ToLowerInvariant() : stat.Name;
            c.Fail($"Magic only strengthens what is already there, and {name} has no {property} to strengthen.");
            return;
        }

        if (!wearer.IsEmpty && !game.Items.Has(item, "wearable") && !game.Items.Has(item, "weapon"))
        {
            c.Fail($"That virtue only serves whoever wears or wields a thing, and {name} is neither worn nor wielded.");
            return;
        }

        var level = game.Content.Skills.ContainsKey(Enchanting) ? game.Skills.Level(c.Actor.Id, Enchanting) : 0;
        var power = 1 + (level / 50.0) + game.Perks.Bonus(c.Actor.Id, "enchant-power");
        var essenceName = game.Items.Definite(essence);
        var cause = c.Cause($"you enchant {name} with {essenceName}");
        var word = parameters.GetValueOrDefault("word") ?? "enchanted";
        if (!stat.IsEmpty)
        {
            var amount = Number(parameters, "amount", 5) * power;
            c.Ledger.Adjust(item.Id, stat, amount, cause);
        }

        if (!wearer.IsEmpty && game.Stats.Catalogue.Contains(wearer))
        {
            var amount = Math.Max(1, Math.Round(Number(parameters, "wearer-amount", 1) * power));
            var grants = item.Property(Equipment.Grants);
            var grant = $"{wearer}:{amount.ToString(CultureInfo.InvariantCulture)}";
            c.Ledger.SetProperty(item.Id, Equipment.Grants, grants is null ? grant : $"{grants},{grant}", cause);
            if (item.Flag(Props.Worn) || item.Flag(Props.Wielded))
            {
                c.Ledger.Adjust(c.Actor.Id, wearer, amount, new Cause($"wearing {name}", Id.Of("base", "worn"), c.Actor.Id), source: item.Id);
            }
        }

        c.Ledger.SetProperty(item.Id, Equipment.Enchanted, word, cause);
        c.Ledger.Despawn(essence.Id, cause);
        if (game.Content.Skills.ContainsKey(Enchanting))
        {
            game.Skills.Practise(c.Actor.Id, Enchanting, 2, cause);
        }

        c.Elapsed = TimeSpan.FromMinutes(30);
        c.Say($"You hold {essenceName} to {name} and speak the binding. The light goes out of {essenceName} as its virtue flows into {name}, and it crumbles to grey grit. {Text.Capitalise(name)} is {word} now.");
    }

    private static double Number(IReadOnlyDictionary<string, string> parameters, string key, double fallback) =>
        double.TryParse(parameters.GetValueOrDefault(key), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : fallback;
}
