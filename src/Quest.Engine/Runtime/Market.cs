using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>
/// Shops, prices and debts. Shopkeepers keep stock their trade sells, restocked each day, and buy
/// what their trade uses. Prices start from an item's value and change with where you are (cheap
/// where it is plentiful, dear far from its source), how much stock is left, how they feel about
/// you, your history of trade with them and your trading skill. A shopkeeper who likes you will
/// let you buy on credit; what you owe is the pairwise Owed stat, and it gets talked about.
/// </summary>
public sealed class Market(GameSession game)
{
    internal static readonly Id RestockedProp = Id.Of("base", "restocked");
    internal static readonly Id StockProp = Id.Of("base", "stock-of");
    public static readonly Id Trading = Id.Of("base", "trading");

    /// <summary>Regard a shopkeeper needs before they'll give credit.</summary>
    public const double CreditRegard = 25;

    /// <summary>The most a shopkeeper lets you owe, in the smallest coin.</summary>
    public const double CreditLimit = 60;

    /// <summary>What "buy it on ..." can end with to ask for credit.</summary>
    public static readonly IReadOnlyList<string> CreditWords = ["credit", "tick", "slate", "account", "tab"];

    public bool IsShop(Entity npc) => game.People.OccupationOf(npc) is { } o && (o.Sells.Count > 0 || o.Buys.Count > 0);

    /// <summary>What they have for sale now, restocking first if a day has turned.</summary>
    public IReadOnlyList<Entity> Stock(Entity seller)
    {
        Restock(seller);
        return [.. game.Items.Contents(seller).Where(i => i.Property(StockProp) == seller.Id.Value.ToString(CultureInfo.InvariantCulture))];
    }

    private void Restock(Entity seller)
    {
        var today = game.Clock.Now.Day.ToString(CultureInfo.InvariantCulture);
        if (game.People.OccupationOf(seller) is not { Sells.Count: > 0 } occupation || seller.Property(RestockedProp) == today)
        {
            return;
        }

        var cause = Cause.Of($"{seller.Name} restocks");
        game.Ledger.SetProperty(seller.Id, RestockedProp, today, cause);
        var mark = seller.Id.Value.ToString(CultureInfo.InvariantCulture);
        foreach (var (item, count) in occupation.Sells.OrderBy(s => s.Key, StringComparer.Ordinal))
        {
            var id = Id.Qualify(item, occupation.Id.Namespace);
            if (!game.Content.Items.ContainsKey(id))
            {
                continue;
            }

            var have = game.Items.Contents(seller).Count(i => i.Template == id && i.Property(StockProp) == mark);
            for (var n = have; n < count; n++)
            {
                var made = game.Items.Spawn(id, cause, seller.Id);
                game.Ledger.SetProperty(made.Id, StockProp, mark, cause);
            }
        }
    }

    /// <summary>How plentiful an item is here: below 1 where it is made, above 1 far from it.</summary>
    public double RegionalFactor(ItemDefinition item, Entity seller)
    {
        if (item.Sources.Count == 0 || seller.Position is not { } at || game.Overland.Island is not { } island)
        {
            return 1;
        }

        var here = new HashSet<string>(StringComparer.Ordinal) { island.Plan.BiomeAt(island.CellAt(at.X, at.Y)).ToString().ToLowerInvariant() };
        if (game.Overland.SettlementAt(at) is { } town)
        {
            here.Add(town.Reason.ToString().ToLowerInvariant());
            here.Add(town.Kind.ToString().ToLowerInvariant());
        }

        return item.Sources.Any(here.Contains) ? 0.7 : 1.3;
    }

    /// <summary>What they ask for it.</summary>
    public double AskingPrice(Entity seller, Entity item, Entity buyer)
    {
        var definition = game.Items.Definition(item);
        if (definition is null || definition.Value <= 0)
        {
            return 0;
        }

        // Scarcity: the last of the stock costs more.
        var occupation = game.People.OccupationOf(seller);
        var full = occupation?.Sells.FirstOrDefault(s => Id.Qualify(s.Key, occupation.Id.Namespace) == definition.Id).Value ?? 0;
        var mark = seller.Id.Value.ToString(CultureInfo.InvariantCulture);
        var left = game.Items.Contents(seller).Count(i => i.Template == definition.Id && i.Property(StockProp) == mark);
        var scarcity = full > 0 ? 1 + (0.4 * Math.Max(0, full - left) / full) : 1;
        return Math.Max(1, Math.Round(definition.Value * RegionalFactor(definition, seller) * scarcity * Goodwill(seller, buyer)));
    }

    /// <summary>What they offer for something the player sells: about half its price, better with goodwill.</summary>
    public double Offer(Entity buyer, Entity item, Entity seller)
    {
        var definition = game.Items.Definition(item);
        if (definition is null || definition.Value <= 0 || !Wants(buyer, definition))
        {
            return 0;
        }

        return Math.Max(1, Math.Floor(definition.Value * RegionalFactor(definition, buyer) * 0.5 / Goodwill(buyer, seller)));
    }

    public bool Wants(Entity buyer, ItemDefinition item)
    {
        if (game.People.OccupationOf(buyer) is not { } occupation)
        {
            return false;
        }

        return occupation.Buys.Any(b => b == "any" || game.Content.IsA<ItemDefinition>(item.Id, Id.Qualify(b, occupation.Id.Namespace)))
            || occupation.Sells.Keys.Any(s => Id.Qualify(s, occupation.Id.Namespace) == item.Id);
    }

    /// <summary>A price multiplier from how the shopkeeper feels about the player, their trade together and the player's trading skill.</summary>
    public double Goodwill(Entity shopkeeper, Entity customer)
    {
        var regard = game.People.RegardFor(shopkeeper, customer);
        var trade = game.Stats.Value(shopkeeper.Id, new StatKey(Id.Of("base", "trade"), customer.Id));
        var skill = game.Content.Skills.ContainsKey(Trading) ? game.Skills.Level(customer.Id, Trading) : 0;
        var factor = 1.0;
        factor *= regard >= 30 ? 0.9 : regard <= -20 ? 1.25 : 1;
        factor *= 1 - Math.Min(0.15, Math.Max(0, trade) * 0.01);
        factor *= 1 - Math.Min(0.2, skill * 0.01);
        factor *= 1 - Math.Min(0.3, game.Perks.Bonus(customer.Id, "trade-price"));
        return factor;
    }

    /// <summary>Owed by the player to someone, in the smallest coin.</summary>
    public double Owed(Entity creditor) => game.Stats.Value(creditor.Id, new StatKey(CoreStats.Owed, game.Player.Id));

    /// <summary>Buys an item from a seller, on credit if asked and allowed.</summary>
    public void Buy(ActionContext c, Entity seller, Entity item, bool credit)
    {
        var price = AskingPrice(seller, item, c.Actor);
        var said = game.Purse.Describe(price);
        var cause = c.Cause($"you buy {game.Items.Indefinite(item)} from {seller.Name}");
        if (credit)
        {
            if (game.People.RegardFor(seller, c.Actor) < CreditRegard || Owed(seller) + price > CreditLimit)
            {
                Reply(c, seller, Owed(seller) > 0 ? "You owe me enough already. Coin first." : "I don't give credit to folk I hardly know.");
                return;
            }

            c.Ledger.Adjust(seller.Id, new StatKey(CoreStats.Owed, c.Actor.Id), price, cause);
            Hand(c, seller, item, cause);
            Reply(c, seller, $"I'll put it on your slate: {said}. Don't make me come looking for you.");
            return;
        }

        if (!game.Purse.Pay(c.Actor, price, cause))
        {
            Reply(c, seller, $"That's {said}, and you can't cover it.");
            return;
        }

        game.Purse.Give(seller, price, cause);
        Hand(c, seller, item, cause);
        Reply(c, seller, $"{Text.Capitalise(said)}. A pleasure.");
    }

    /// <summary>Sells something the player carries to a buyer who wants it.</summary>
    public void Sell(ActionContext c, Entity buyer, Entity item)
    {
        var offer = Offer(buyer, item, c.Actor);
        if (offer <= 0)
        {
            Reply(c, buyer, "I've no use for that.");
            return;
        }

        var cause = c.Cause($"you sell {game.Items.Indefinite(item)} to {buyer.Name}");
        c.Ledger.SetFlag(item.Id, Props.Worn, false, cause);
        c.Ledger.SetFlag(item.Id, Props.Wielded, false, cause);
        c.Ledger.Move(item.Id, buyer.Id, cause);
        game.Purse.Give(c.Actor, offer, cause);
        Traded(c, buyer, cause);
        Reply(c, buyer, $"I'll give you {game.Purse.Describe(offer)} for {game.Items.Definite(item)}. Done.");
    }

    /// <summary>Pays off what the player owes someone, as much as the purse allows.</summary>
    public void Repay(ActionContext c, Entity creditor)
    {
        var owed = Owed(creditor);
        if (owed <= 0)
        {
            c.Fail($"You don't owe {creditor.Name} anything.");
            return;
        }

        var paying = Math.Min(owed, game.Purse.Total(c.Actor));
        if (paying <= 0)
        {
            c.Fail("You haven't a coin to your name.");
            return;
        }

        var cause = c.Cause($"you pay {creditor.Name} back");
        game.Purse.Pay(c.Actor, paying, cause);
        game.Purse.Give(creditor, paying, cause);
        c.Ledger.Adjust(creditor.Id, new StatKey(CoreStats.Owed, c.Actor.Id), -paying, cause);
        var cleared = paying >= owed;
        c.Ledger.Adjust(creditor.Id, new StatKey(PeopleService.Regard, c.Actor.Id), cleared ? 5 : 1, cause);
        if (cleared)
        {
            // Settled debts stop being news.
            c.Ledger.SetFact(new FactKey(Id.Of("base", Gossip.Prefix + "debt"), creditor.Id, creditor.Id), null, cause);
        }

        Reply(c, creditor, cleared ? "That squares us. Good to know you're honest." : $"That's {game.Purse.Describe(paying)}. You still owe me {game.Purse.Describe(owed - paying)}.");
    }

    /// <summary>"Wares": what everyone selling here has, with prices.</summary>
    public string Wares(IEnumerable<Entity> sellers)
    {
        var lines = new List<string>();
        foreach (var seller in sellers)
        {
            var stock = Stock(seller)
                .GroupBy(i => i.Template)
                .Select(g => $"{(game.Items.Definition(g.First()) is { } d ? ItemService.Counted(d, g.Count()) : game.Items.Indefinite(g.First()))} at {game.Purse.Describe(AskingPrice(seller, g.First(), game.Player))}{(g.Count() > 1 ? " each" : string.Empty)}")
                .ToList();
            if (stock.Count > 0)
            {
                lines.Add($"{seller.Name} has {Text.List(stock)}.");
            }
        }

        return lines.Count == 0 ? "Nobody here has anything for sale." : string.Join(' ', lines);
    }

    private void Hand(ActionContext c, Entity seller, Entity item, Cause cause)
    {
        c.Ledger.SetProperty(item.Id, StockProp, null, cause);
        c.Ledger.Move(item.Id, c.Actor.Id, cause);
        Traded(c, seller, cause);
        c.Say($"{seller.Name} hands you {game.Items.Definite(item)}.");
    }

    private void Traded(ActionContext c, Entity other, Cause cause)
    {
        c.Ledger.Adjust(other.Id, new StatKey(Id.Of("base", "trade"), c.Actor.Id), 1, cause);
        if (game.Content.Skills.ContainsKey(Trading))
        {
            game.Skills.Practise(c.Actor.Id, Trading, cause: cause);
        }
    }

    private static void Reply(ActionContext c, Entity npc, string line) => c.Say($"{npc.Name} says, “{line}”");
}
