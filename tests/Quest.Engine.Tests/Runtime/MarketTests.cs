using Quest.Engine.Core;
using Quest.Engine.Content;
using Quest.Engine.Ledger;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class MarketTests
{
    private static readonly Cause Test = Cause.Of("test");

    private static readonly string[] Tools = ["sword", "spear", "mace", "lockpicks", "grimoire", "scrap-of-verse"];

    private static (GameSession Game, Entity Brannagh) AtTheInn(double coins = 0)
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Play("e", "n");
        if (coins > 0)
        {
            game.Purse.Give(game.Player, coins, Test);
        }

        return (game, game.World.Entities.Single(e => e.Name == "Brannagh"));
    }

    private static bool Carries(GameSession game, string item) =>
        game.Items.Contents(game.Player).Any(i => i.Template == Id.Of("base", item));

    [Fact]
    public void Wares_lists_what_a_shopkeeper_sells_with_prices()
    {
        var (game, _) = AtTheInn();

        var text = game.Submit("wares").Text;

        Assert.Contains("Brannagh has", text, StringComparison.Ordinal);
        Assert.Contains("loaves of bread at 3 copper each", text, StringComparison.Ordinal);
        Assert.Contains("apples at 1 copper each", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Buying_pays_the_asking_price_and_hands_over_the_item()
    {
        var (game, brannagh) = AtTheInn(10);

        var text = game.Submit("buy bread").Text;

        Assert.Contains("Brannagh hands you", text, StringComparison.Ordinal);
        Assert.True(Carries(game, "bread"));
        Assert.Equal(7, game.Purse.Total(game.Player));
        Assert.Equal(2, game.Market.Stock(brannagh).Count(i => i.Template == Id.Of("base", "bread")));
    }

    [Fact]
    public void Without_the_coin_nothing_changes_hands()
    {
        var (game, _) = AtTheInn();

        Assert.Contains("you can't cover it", game.Submit("buy bread").Text, StringComparison.Ordinal);
        Assert.False(Carries(game, "bread"));
    }

    [Fact]
    public void The_last_of_the_stock_costs_more()
    {
        var (game, brannagh) = AtTheInn(100);
        var bread = game.Market.Stock(brannagh).First(i => i.Template == Id.Of("base", "bread"));
        var first = game.Market.AskingPrice(brannagh, bread, game.Player);

        game.Submit("buy bread");
        game.Submit("buy bread");
        var last = game.Market.Stock(brannagh).First(i => i.Template == Id.Of("base", "bread"));

        Assert.True(game.Market.AskingPrice(brannagh, last, game.Player) > first);
    }

    [Fact]
    public void Credit_needs_goodwill_and_is_repaid_from_the_purse()
    {
        var (game, brannagh) = AtTheInn();
        Assert.Contains("credit to folk I hardly know", game.Submit("buy bread on credit").Text, StringComparison.Ordinal);

        game.Ledger.SetBase(brannagh.Id, new StatKey(PeopleService.Regard, game.Player.Id), 40, Test);
        var text = game.Submit("buy bread on credit").Text;
        Assert.Contains("on your slate", text, StringComparison.Ordinal);
        Assert.True(Carries(game, "bread"));
        Assert.True(game.Market.Owed(brannagh) > 0);
        Assert.Equal(0, game.Purse.Total(game.Player));

        game.Purse.Give(game.Player, 10, Test);
        Assert.Contains("That squares us", game.Submit("repay brannagh").Text, StringComparison.Ordinal);
        Assert.Equal(0, game.Market.Owed(brannagh));
    }

    [Fact]
    public void Credit_has_a_limit()
    {
        var (game, brannagh) = AtTheInn();
        game.Ledger.SetBase(brannagh.Id, new StatKey(PeopleService.Regard, game.Player.Id), 40, Test);
        game.Ledger.Adjust(brannagh.Id, new StatKey(CoreStats.Owed, game.Player.Id), Market.CreditLimit, Test);

        Assert.Contains("You owe me enough already", game.Submit("buy bread on credit").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Shopkeepers_buy_what_their_trade_uses_and_refuse_the_rest()
    {
        var (game, _) = AtTheInn();
        game.Items.Spawn(Id.Of("base", "apple"), Test, game.Player.Id);
        game.Items.Spawn(Id.Of("base", "pick"), Test, game.Player.Id);

        Assert.Contains("Nobody here wants to buy that", game.Submit("sell pick").Text, StringComparison.Ordinal);
        var text = game.Submit("sell apple").Text;

        Assert.Contains("I'll give you 1 copper", text, StringComparison.Ordinal);
        Assert.False(Carries(game, "apple"));
        Assert.Equal(1, game.Purse.Total(game.Player));
    }

    [Fact]
    public void Stock_comes_back_the_next_day()
    {
        var (game, brannagh) = AtTheInn(100);
        game.Submit("buy bread");
        game.Submit("buy bread");
        game.Submit("buy bread");
        Assert.Contains("Nobody here has bread", game.Submit("buy bread").Text, StringComparison.Ordinal);

        game.Clock.Advance(TimeSpan.FromDays(1));

        Assert.Equal(3, game.Market.Stock(brannagh).Count(i => i.Template == Id.Of("base", "bread")));
    }

    [Fact]
    public void Good_relations_and_trading_skill_bring_prices_down()
    {
        var (game, brannagh) = AtTheInn();
        var plain = game.Market.Goodwill(brannagh, game.Player);

        game.Ledger.SetBase(brannagh.Id, new StatKey(PeopleService.Regard, game.Player.Id), 40, Test);
        game.Ledger.Adjust(brannagh.Id, new StatKey(Id.Of("base", "trade"), game.Player.Id), 10, Test);

        Assert.True(game.Market.Goodwill(brannagh, game.Player) < plain);
    }

    [Fact]
    public void Island_shopkeepers_price_by_where_things_come_from()
    {
        var content = PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "isle");
        var game = new GameSession(content, 1);
        game.Begin();
        var shops = game.World.Entities.Where(e => e.Kind == EntityKind.Npc && game.Market.IsShop(e)).ToList();

        Assert.NotEmpty(shops);
        foreach (var shop in shops)
        {
            foreach (var item in game.Market.Stock(shop))
            {
                var definition = game.Items.Definition(item)!;
                Assert.Contains(game.Market.RegionalFactor(definition, shop), new[] { 0.7, 1, 1.3 });
                Assert.True(game.Market.AskingPrice(shop, item, game.Player) >= 1);
            }
        }
    }

    /// <summary>Everything a hero is meant to fight, sneak or work magic with is on sale in some town on the island.</summary>
    [Fact]
    public void AnIslandTownSellsWhatAHeroNeeds()
    {
        var content = PackLoader.Load([new DirectoryPackSource(Path.Combine(Repo.Packs, "base")), new DirectoryPackSource(Path.Combine(Repo.Packs, "isle"))], "isle");
        var town = content.Residents.Values.Single(r => r.Where.Contains("town"));
        var sold = town.Fixed.Keys
            .Select(trade => content.Get<OccupationDefinition>(Id.Parse(trade)))
            .SelectMany(o => o.Sells.Keys.Select(item => Id.Qualify(item, o.Id.Namespace)))
            .ToHashSet();

        var needed = content.Items.Values
            .Where(i => i.Behaviours.ContainsKey("wearable") || i.Behaviours.ContainsKey("essence"))
            .Select(i => i.Id)
            .Concat(Tools.Select(i => Id.Of("base", i)))
            .Except([Id.Of("base", "bronze-torc")]);   // found in old dens and barrows

        Assert.Empty(needed.Except(sold));
    }
}
