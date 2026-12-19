using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Tests.Support;
using Quest.Engine.Time;
using Quest.Engine.World;

namespace Quest.Engine.Tests.Runtime;

public class SeasonTests
{
    private static readonly Cause Test = Cause.Of("test");

    private static GameSession NewGame()
    {
        var game = Sample.NewGame();
        game.Begin();
        return game;
    }

    /// <summary>Moves the clock on to the given day of the year at an hour.</summary>
    private static void SkipTo(GameSession game, int dayOfYear, int hour = 12)
    {
        var date = game.Calendar.DateOf(game.Clock.Now);
        var days = (dayOfYear - date.DayOfYear + game.Calendar.YearDays) % game.Calendar.YearDays;
        var target = GameTime.At(game.Clock.Now.Day + days, hour);
        game.Ledger.Advance(target - game.Clock.Now, Test);
    }

    [Fact]
    public void The_calendar_has_a_56_day_year_of_eight_months_and_four_seasons()
    {
        var game = NewGame();
        var calendar = game.Calendar;

        Assert.Equal(56, calendar.YearDays);
        var first = calendar.DateOfDay(1);
        Assert.Equal((36, "Leaffall", 1, "autumn", 412), (first.DayOfYear, first.Month.Name, first.DayOfMonth, first.Season.Name, first.Year));
        var nextYear = calendar.DateOfDay(1 + 21);
        Assert.Equal((1, "Thawmonth", "spring", 413), (nextYear.DayOfYear, nextYear.Month.Name, nextYear.Season.Name, nextYear.Year));
        Assert.Equal("the 7th of Sunmonth", calendar.DateOfDay(1 + 21 + 27).Spoken);
        Assert.Equal("22nd", CalendarDate.Ordinal(22));
    }

    [Fact]
    public void Temperature_and_day_length_change_gradually_through_the_year()
    {
        var calendar = NewGame().Calendar;
        double Mean(int gameDay) => calendar.MeanTemperature(GameTime.At(gameDay, 12));

        // Day 1 is the middle of autumn (day 36); winter's middle is 14 days on, summer's 42.
        Assert.InRange(Mean(1), 8, 10);
        Assert.InRange(Mean(15), -2, 0);
        Assert.InRange(Mean(43), 19, 21);
        Assert.InRange(Mean(8), 2, 6);
        Assert.True(calendar.Sunset(GameTime.At(15, 12)) - calendar.Sunrise(GameTime.At(15, 12)) < 8);
        Assert.True(calendar.Sunset(GameTime.At(43, 12)) - calendar.Sunrise(GameTime.At(43, 12)) > 16);
    }

    [Fact]
    public void Winter_evenings_are_dark_when_summer_evenings_are_light()
    {
        var game = NewGame();
        SkipTo(game, 50, 17);
        Assert.True(game.Clock.Daylight.DaylightAt(game.Clock.Now) < 0.2);

        SkipTo(game, 22, 20);
        Assert.Equal(1, game.Clock.Daylight.DaylightAt(game.Clock.Now));
    }

    [Fact]
    public void Rain_falls_as_snow_below_freezing_and_high_ground_is_colder()
    {
        var game = NewGame();
        game.Ledger.SetFact(new FactKey(GameSession.WeatherFact, EntityId.None), "base:rain", Test);
        Assert.Equal("rain", game.Weather.Current.Name);

        SkipTo(game, 50, 5);
        Assert.Equal("snow", game.Weather.Current.Name);

        var low = game.Weather.Temperature(new BlockPos(10, 10, 1));
        var high = game.Weather.Temperature(new BlockPos(10, 10, 201));
        Assert.Equal(low - (0.0195 * 200), high, 3);
    }

    [Fact]
    public void Fronts_cross_from_west_to_east()
    {
        var game = NewGame();
        game.Ledger.SetFact(new FactKey(WeatherService.HistoryFact, EntityId.None), "base:fair,base:overcast,base:drizzle", Test);
        game.Ledger.SetFact(new FactKey(GameSession.WeatherFact, EntityId.None), "base:clear", Test);

        Assert.Equal(0, game.Weather.HoursBehindFront(new BlockPos(90, 10, 1)));
        Assert.Equal("clear skies", game.Weather.At(new BlockPos(5, 10, 1)).Name);
        Assert.Equal("fair weather", game.Weather.At(new BlockPos(250, 10, 1)).Name);
        Assert.Equal("drizzle", game.Weather.At(new BlockPos(650, 10, 1)).Name);
    }

    [Fact]
    public void The_weather_history_grows_an_hour_at_a_time()
    {
        var game = NewGame();
        for (var i = 0; i < 20; i++)
        {
            game.Submit("wait");
        }

        Assert.InRange(game.Weather.History().Count, 3, 4);
    }

    [Fact]
    public void Places_read_differently_by_season()
    {
        var game = NewGame();
        game.Play("go to hollin wood");
        Assert.Contains("Fallen leaves lie deep", game.Submit("look").Text, StringComparison.Ordinal);

        SkipTo(game, 50);
        Assert.Contains("frost furs every bare branch", game.Submit("look").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Time_gives_the_date_season_and_festivals()
    {
        var game = NewGame();
        SkipTo(game, 35, 10);

        var text = game.Submit("time").Text;

        Assert.True(text.Contains("Harvest Home", StringComparison.Ordinal), text);
        Assert.Contains("the 7th of Sicklemonth, in mid-autumn, year 413 of the Settlement", text, StringComparison.Ordinal);
        Assert.Contains("Harvest Home", text, StringComparison.Ordinal);
    }

    [Fact]
    public void People_caught_out_in_a_storm_take_shelter()
    {
        var game = NewGame();
        var oswy = game.World.Entities.Single(e => e.Name == "Oswy");
        game.Ledger.SetPosition(oswy.Id, game.Places.Find("brackenford:village")!.Anchor, Test);
        game.Ledger.SetFact(new FactKey(GameSession.WeatherFact, EntityId.None), "base:storm", Test);

        game.Submit("wait");

        Assert.True(game.PlaceOf(oswy)!.IsCovered);
        Assert.Equal("sheltering from the storm", oswy.Property(Props.Doing));
    }
}
