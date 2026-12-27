using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Tests.Support;
using Quest.Engine.World;

namespace Quest.Engine.Tests.Runtime;

public class OverlandTests
{
    private static readonly Lazy<GameContent> Isle = new(() => PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "isle"));
    private static readonly Cause Test = Cause.Of("test");

    private static GameSession NewGame(int seed = 1)
    {
        var game = new GameSession(Isle.Value, seed);
        game.Begin();
        return game;
    }

    private static void SetWeather(GameSession game, string id)
    {
        game.Ledger.SetFact(new FactKey(WeatherService.HistoryFact, EntityId.None), string.Join(',', Enumerable.Repeat(id, 12)), Test);
        game.Ledger.SetFact(new FactKey(GameSession.WeatherFact, EntityId.None), id, Test);
    }

    private static Settlement Here(GameSession game) => game.Overland.SettlementAt(game.Player.Position!.Value)!;

    private static Settlement FirstSignposted(GameSession game) => game.Overland.Signposted(Here(game))[0];

    [Fact]
    public void A_signpost_in_town_names_where_the_roads_go()
    {
        var game = NewGame();
        var ways = game.Overland.Signposted(Here(game));

        Assert.NotEmpty(ways);
        var look = game.Submit("look").Text;
        Assert.Contains("signpost points the way to", look, StringComparison.Ordinal);
        Assert.All(ways, w => Assert.Contains(w.Name, look, StringComparison.Ordinal));
    }

    [Fact]
    public void Going_to_a_signposted_town_is_a_journey_of_hours_along_the_road()
    {
        var game = NewGame();
        var town = FirstSignposted(game);
        var start = game.Clock.Now;

        var text = game.Submit($"go to {town.Name}").Text;

        Assert.Contains($"you come to {town.Name}", text, StringComparison.Ordinal);
        Assert.Equal(town, Here(game));
        Assert.Equal(town.Name, game.CurrentPlace?.Name);
        Assert.True(game.Clock.Now - start >= TimeSpan.FromHours(1), $"Took only {game.Clock.Now - start}.");
        Assert.True(game.Places.Window.Contains(game.Player.Position!.Value));
        Assert.Contains(town, game.Overland.Known(game.Player));
    }

    [Fact]
    public void You_cannot_head_for_a_town_you_have_never_heard_of()
    {
        var game = NewGame();
        var known = game.Overland.Known(game.Player);
        var stranger = game.Overland.Island!.Plan.Settlements.First(s => !known.Contains(s) && s.Kind == SettlementKind.Hamlet);

        Assert.Contains("don't know the way", game.Submit($"go to {stranger.Name}").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Travelling_by_night_is_slower()
    {
        // Something in the dark can stop a night journey, so find a seed where it goes through.
        for (var seed = 1; seed <= 8; seed++)
        {
            var day = NewGame(seed);
            var night = NewGame(seed);
            night.Ledger.Advance(TimeSpan.FromHours(14), Test); // 08:00 to 22:00
            var town = FirstSignposted(day);

            var nightStart = night.Clock.Now;
            var text = night.Submit($"go to {town.Name}").Text;
            if (!text.Contains("through the dark", StringComparison.Ordinal))
            {
                continue;
            }

            var dayStart = day.Clock.Now;
            day.Submit($"go to {town.Name}");
            Assert.True((night.Clock.Now - nightStart).TotalMinutes > (day.Clock.Now - dayStart).TotalMinutes * 1.25);
            return;
        }

        Assert.Fail("Every night journey was stopped.");
    }

    [Fact]
    public void Far_towns_show_from_open_ground_and_their_lights_by_night()
    {
        var game = NewGame();
        Assert.Contains(game.Overland.Landmarks(game.Player), l => l.Settlement is not null && l.Text.StartsWith("the ", StringComparison.Ordinal));

        game.Ledger.Advance(TimeSpan.FromHours(15), Test);
        var lights = game.Overland.Landmarks(game.Player);
        Assert.All(lights.Where(l => l.Settlement is not null), l => Assert.StartsWith("the lights of", l.Text, StringComparison.Ordinal));
    }

    [Fact]
    public void Fog_hides_far_landmarks()
    {
        var game = NewGame();
        SetWeather(game, "base:fog");

        Assert.Empty(game.Overland.Landmarks(game.Player));
    }

    [Fact]
    public void Off_the_road_in_fog_you_can_get_lost_and_carry_on_afterwards()
    {
        var game = NewGame();
        var island = game.Overland.Island!;
        var home = Here(game);
        game.Overland.Learn(game.Player, [home], Test);
        var wild = island.Plan.Cells()
            .Where(c => island.Plan.IsLand(c) && island.Plan.BiomeAt(c) is Biome.Grassland or Biome.Heath &&
                        island.Plan.Roads.All(r => r.Cells.All(x => x.DistanceTo(c) > 4)))
            .OrderBy(c => c.DistanceTo(home.Cell))
            .First();
        SetWeather(game, "base:fog");

        string? lost = null;
        for (var attempt = 0; attempt < 12 && lost is null; attempt++)
        {
            game.Ledger.SetPosition(game.Player.Id, island.DryNear(island.Node(wild).X, island.Node(wild).Y), Test);
            game.Settle();
            var text = game.Submit($"go to {home.Name}").Text;
            if (text.Contains("lose all sense of the way", StringComparison.Ordinal))
            {
                lost = text;
            }
        }

        Assert.NotNull(lost);
        Assert.Equal(home, game.Overland.JourneyTarget(game.Player)?.Settlement);

        SetWeather(game, "base:clear");
        var on = game.Submit("continue").Text;
        Assert.Contains($"set off again for {home.Name}", on, StringComparison.Ordinal);
    }

    [Fact]
    public void Continue_without_a_journey_says_so()
    {
        var game = NewGame();

        Assert.Contains("aren't on a journey", game.Submit("continue").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Routes_follow_roads_where_they_go()
    {
        var game = NewGame();
        var town = FirstSignposted(game);
        var route = game.Overland.Route(Here(game).Cell, town.Cell)!;

        Assert.Equal(town.Cell, route[^1]);
        var onRoad = Enumerable.Range(0, route.Count - 1).Count(i => game.Overland.OnRoad(route[i], route[i + 1]));
        Assert.True(onRoad * 10 >= (route.Count - 1) * 8, $"Only {onRoad} of {route.Count - 1} steps on the road.");
    }

    /// <summary>A road step onto a ford, and its first cell.</summary>
    private static (PlanCell From, PlanCell Ford)? FordStep(GameSession game)
    {
        var plan = game.Overland.Island!.Plan;
        foreach (var road in plan.Roads)
        {
            for (var i = 0; i + 1 < road.Cells.Count; i++)
            {
                if (plan.Crossings.Any(c => c.Cell == road.Cells[i + 1] && c.Kind == CrossingKind.Ford))
                {
                    return (road.Cells[i], road.Cells[i + 1]);
                }
            }
        }

        return null;
    }

    private static double CostNow(GameSession game, PlanCell a, PlanCell b)
    {
        game.Overland.Route(a, a); // takes stock of the season and weather
        return game.Overland.Cost(a, b);
    }

    [Fact]
    public void Rain_floods_the_fords()
    {
        var game = NewGame();
        var (from, ford) = FordStep(game)!.Value;
        var dry = CostNow(game, from, ford);

        SetWeather(game, "base:rain");

        Assert.True(CostNow(game, from, ford) > dry + 3);
    }

    [Fact]
    public void Hard_frost_freezes_rivers_and_snow_closes_the_mountains()
    {
        var game = NewGame();
        var plan = game.Overland.Island!.Plan;
        var river = plan.Cells().First(c => plan.IsRiver(c) && plan.Height[c.X, c.Y] < 0.2 && plan.IsLand(c.Offset(1, 0)) && !plan.IsRiver(c.Offset(1, 0)) && !game.Overland.OnRoad(c.Offset(1, 0), c));
        var bank = river.Offset(1, 0);
        var peak = plan.Cells().Where(c => plan.BiomeAt(c) == Biome.Mountains).MaxBy(c => plan.Height[c.X, c.Y]);
        var below = new[] { peak.Offset(1, 0), peak.Offset(-1, 0), peak.Offset(0, 1), peak.Offset(0, -1) }.First(plan.IsLand);
        var wading = CostNow(game, bank, river);

        // Deep winter: the calendar's coldest days, at night, in a blizzard.
        var date = game.Calendar.DateOf(game.Clock.Now);
        var winter = game.Calendar.Definition.Seasons[^1].Name;
        var days = Enumerable.Range(0, game.Calendar.YearDays).First(d => game.Calendar.DateOf(game.Clock.Now + TimeSpan.FromDays(d)).Season.Name == winter && d > 3);
        game.Ledger.Advance(TimeSpan.FromDays(days + 3) + TimeSpan.FromHours(18), Test);
        SetWeather(game, "base:blizzard");

        Assert.True(game.Weather.Temperature(new BlockPos(1, 1, 1)) <= 0, $"Not cold enough: {game.Weather.Temperature(new BlockPos(1, 1, 1))} on {date}.");
        Assert.True(CostNow(game, bank, river) < wading);
        Assert.True(double.IsPositiveInfinity(CostNow(game, below, peak)));
    }

    [Fact]
    public void The_base_pack_has_travel_events_for_road_wild_and_night()
    {
        var events = BasePack.Content.TravelEvents.Values;

        Assert.Contains(events, e => e.Road == true);
        Assert.Contains(events, e => e.Road == false);
        Assert.Contains(events, e => e.Night == true);
        Assert.Contains(events, e => e.Stop);
    }
}
