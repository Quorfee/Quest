using Quest.Engine.Ledger;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.Tests.Support;
using Quest.Engine.World;

namespace Quest.Engine.Tests.Runtime;

public class TransportTests
{
    private static readonly Lazy<GameContent> Isle = new(() => PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "isle"));
    private static readonly Cause Test = Cause.Of("test");

    private static GameSession NewGame()
    {
        var game = new GameSession(Isle.Value, 1);
        game.Begin();
        return game;
    }

    private static Settlement Here(GameSession game) => game.Overland.SettlementAt(game.Player.Position!.Value)!;

    [Fact]
    public void The_purse_pays_with_change_and_says_sums_plainly()
    {
        var game = NewGame();
        var purse = game.Purse;

        Assert.Equal(40, purse.Total(game.Player)); // the sandbox's "3 silver, 10 copper"
        Assert.True(purse.Pay(game.Player, 13, Test));
        Assert.Equal(27, purse.Total(game.Player));
        Assert.Equal("2 silver and 7 copper", purse.Describe(27));
        Assert.False(purse.Pay(game.Player, 100, Test));
        Assert.Equal(27, purse.Total(game.Player));
        Assert.Equal(154, purse.Parse("1 gold, 2 silver, 34 copper"));
    }

    [Fact]
    public void The_timetable_lists_carts_with_their_times_and_fares()
    {
        var game = NewGame();
        var text = game.Submit("fares").Text;

        Assert.Contains("The carrier's cart leaves at 07:00, 12:00 and 16:00", text, StringComparison.Ordinal);
        Assert.Contains("copper", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Riding_the_cart_costs_coppers_waits_for_the_departure_and_is_quicker_than_walking()
    {
        var walker = NewGame();
        var rider = NewGame();
        var town = rider.Overland.Signposted(Here(rider))[0];
        var ride = rider.Transport.From(Here(rider)).First(r => r.Service.Id.Name == "cart" && r.To == town);

        var walkStart = walker.Clock.Now;
        walker.Submit($"go to {town.Name}");
        var walked = walker.Clock.Now - walkStart;
        var rideStart = rider.Clock.Now;
        var text = rider.Submit($"ride the cart to {town.Name}").Text;

        Assert.Contains($"sets you down in {town.Name}", text, StringComparison.Ordinal);
        Assert.Equal(town, Here(rider));
        Assert.Equal(40 - ride.Fare, rider.Purse.Total(rider.Player));
        Assert.True(rider.Clock.Now - rideStart - ride.Wait < walked, "The cart should beat walking once it leaves.");
    }

    [Fact]
    public void A_fellow_passenger_names_a_settlement_you_then_know_of()
    {
        var game = NewGame();
        var town = game.Overland.Signposted(Here(game))[0];
        var before = game.Overland.Known(game.Player).Count;

        var text = game.Submit($"ride the cart to {town.Name}").Text;

        Assert.Contains("fellow passenger", text, StringComparison.Ordinal);
        Assert.True(game.Overland.Known(game.Player).Count > before);
    }

    [Fact]
    public void Without_the_fare_you_stay_put()
    {
        var game = NewGame();
        var home = Here(game);
        game.Purse.Pay(game.Player, game.Purse.Total(game.Player), Test);
        var town = game.Overland.Signposted(home)[0];

        Assert.Contains("you have only nothing", game.Submit($"ride the cart to {town.Name}").Text, StringComparison.Ordinal);
        Assert.Equal(home, Here(game));
    }

    [Fact]
    public void Coaches_run_between_towns_and_cities_only()
    {
        var game = NewGame();
        var rides = game.Transport.From(Here(game)).Where(r => r.Service.Id.Name == "coach").ToList();

        Assert.NotEmpty(rides);
        Assert.All(rides, r => Assert.True(r.To.Kind >= SettlementKind.Town));
        Assert.True(rides.Max(r => r.Fare) >= 10, "Somewhere far should cost silver.");
    }

    [Fact]
    public void Riding_with_nothing_running_says_so()
    {
        var game = NewGame();
        var hamlet = game.Overland.Island!.Plan.Settlements.First(s => s.Kind == SettlementKind.Hamlet);
        game.Ledger.SetPosition(game.Player.Id, game.Overland.Island.StartIn(hamlet), Test);
        game.Settle();

        Assert.Contains("stop", game.Submit("ride the coach").Text, StringComparison.Ordinal);
    }
}
