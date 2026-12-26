using Quest.Engine.Core;
using Quest.Engine.Parsing;
using Quest.Engine.State;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>Buying, selling, seeing what's for sale and paying debts.</summary>
internal sealed class MarketVerbs : IEngineModule
{
    public void Register(HandlerRegistry registry)
    {
        registry.Register<IVerbHandler>(BuiltIns.Base("buy"), new Verb(Buy));
        registry.Register<IVerbHandler>(BuiltIns.Base("sell"), new Verb(Sell));
        registry.Register<IVerbHandler>(BuiltIns.Base("wares"), new Verb(Wares));
        registry.Register<IVerbHandler>(BuiltIns.Base("repay"), new Verb(Repay));
    }

    private static List<Entity> Present(ActionContext c) =>
        c.Game.CurrentPlace is { } place
            ? [.. c.Game.BeingsIn(place).Where(b => b.Kind == EntityKind.Npc && !b.Flag(Props.Dead) && !b.Flag(PeopleService.Asleep))]
            : [];

    /// <summary>The person named after a preposition ("from Brannagh"), or null with a failure said.</summary>
    private static Entity? Named(ActionContext c, NounPhrase phrase)
    {
        if (c.One(phrase) is not { } found)
        {
            return null;
        }

        if (c.EntityOf(found) is not { Kind: EntityKind.Npc } npc || npc.Flag(Props.Dead))
        {
            c.Fail("You can't trade with that.");
            return null;
        }

        if (npc.Flag(PeopleService.Asleep))
        {
            c.Fail($"{c.Game.People.Subject(npc)} is fast asleep.");
            return null;
        }

        return npc;
    }

    private static bool Matches(GameSession game, Entity item, NounItem wanted) =>
        game.Items.Nouns(item).Contains(wanted.Head, StringComparer.OrdinalIgnoreCase)
        && wanted.Adjectives.All(a => game.Items.Adjectives(item).Contains(a, StringComparer.OrdinalIgnoreCase));

    private static void Buy(ActionContext c)
    {
        var game = c.Game;
        if (c.Frame.DirectObject is not { Items.Count: > 0 } wanted)
        {
            c.Fail("Buy what?");
            return;
        }

        var shops = Present(c).Where(game.Market.IsShop).ToList();
        if (c.Frame.Find("from") is { } from)
        {
            if (Named(c, from) is not { } named)
            {
                return;
            }

            shops = [named];
        }

        var offers = shops
            .SelectMany(s => game.Market.Stock(s).Where(i => Matches(game, i, wanted.Items[0])).Select(i => (Seller: s, Item: i)))
            .ToList();
        if (offers.Count == 0)
        {
            c.Fail(shops.Count == 0 ? "There's nobody here selling anything." : $"Nobody here has {wanted.Items[0].Text} for sale.");
            return;
        }

        var credit = c.Frame.Find("on") is { } on && on.Text.Split(' ').Any(w => Market.CreditWords.Contains(w));
        var (seller, item) = offers.OrderBy(o => game.Market.AskingPrice(o.Seller, o.Item, c.Actor)).First();
        game.Market.Buy(c, seller, item, credit);
    }

    private static void Sell(ActionContext c)
    {
        var game = c.Game;
        if (c.One(c.Frame.DirectObject) is not { } found)
        {
            return;
        }

        if (c.EntityOf(found) is not { } item || !game.Items.IsCarriedBy(item, c.Actor))
        {
            c.Fail("You aren't carrying that.");
            return;
        }

        Entity? buyer;
        if (c.Frame.Find("to") is { } to)
        {
            buyer = Named(c, to);
            if (buyer is null)
            {
                return;
            }
        }
        else
        {
            var definition = game.Items.Definition(item);
            buyer = Present(c).Where(n => definition is not null && game.Market.Wants(n, definition)).OrderByDescending(n => game.Market.Offer(n, item, c.Actor)).FirstOrDefault();
            if (buyer is null)
            {
                c.Fail("Nobody here wants to buy that.");
                return;
            }
        }

        game.Market.Sell(c, buyer, item);
    }

    private static void Wares(ActionContext c) =>
        c.Say(c.Game.Market.Wares(Present(c).Where(c.Game.Market.IsShop)));

    private static void Repay(ActionContext c)
    {
        var game = c.Game;
        Entity? creditor;
        if (c.Frame.DirectObject is { } phrase)
        {
            creditor = Named(c, phrase);
            if (creditor is null)
            {
                return;
            }
        }
        else
        {
            creditor = Present(c).FirstOrDefault(n => game.Market.Owed(n) > 0);
            if (creditor is null)
            {
                c.Fail("You don't owe anyone here.");
                return;
            }
        }

        game.Market.Repay(c, creditor);
    }
}
