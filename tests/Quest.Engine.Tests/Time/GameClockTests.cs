using Quest.Engine.Core;
using Quest.Engine.Time;

namespace Quest.Engine.Tests.Time;

public class GameClockTests
{
    [Fact]
    public void GameTime_breaks_down_into_day_hour_and_minute()
    {
        var t = GameTime.At(day: 3, hour: 14, minute: 5);

        Assert.Equal(3, t.Day);
        Assert.Equal(14, t.Hour);
        Assert.Equal(5, t.Minute);
        Assert.Equal("day 3, 14:05", t.ToString());
    }

    [Fact]
    public void Tick_advances_at_the_speed_of_the_current_tier()
    {
        var clock = new GameClock(new EventBus(), GameTime.At(1, 8));

        clock.Tick();
        Assert.Equal(GameTime.At(1, 8, 1), clock.Now);

        clock.Tier = TravelTier.Overland;
        clock.Tick();
        Assert.Equal(GameTime.At(1, 8, 16), clock.Now);
    }

    [Fact]
    public void Advancing_strikes_each_hour_passed_and_reports_phase_changes()
    {
        var bus = new EventBus();
        var hours = new List<int>();
        var phases = new List<DayPhaseChanged>();
        bus.Subscribe<HourStruck>(e => hours.Add(e.At.Hour));
        bus.Subscribe<DayPhaseChanged>(phases.Add);
        var clock = new GameClock(bus, GameTime.At(1, 9, 30));

        clock.Advance(TimeSpan.FromHours(3));

        Assert.Equal([10, 11, 12], hours);
        var change = Assert.Single(phases);
        Assert.Equal(DayPhase.Morning, change.From);
        Assert.Equal(DayPhase.Afternoon, change.To);
    }

    [Fact]
    public void Advance_rejects_negative_spans() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new GameClock(new EventBus(), default).Advance(TimeSpan.FromMinutes(-1)));

    [Theory]
    [InlineData(2, DayPhase.Night)]
    [InlineData(6, DayPhase.Dawn)]
    [InlineData(9, DayPhase.Morning)]
    [InlineData(15, DayPhase.Afternoon)]
    [InlineData(19, DayPhase.Dusk)]
    [InlineData(21, DayPhase.Evening)]
    [InlineData(23, DayPhase.Night)]
    public void Default_daylight_names_the_phase(int hour, DayPhase expected) =>
        Assert.Equal(expected, new DaylightSettings().PhaseAt(GameTime.At(1, hour)));

    [Fact]
    public void Daylight_ramps_through_twilight()
    {
        var daylight = new DaylightSettings();

        Assert.Equal(0, daylight.DaylightAt(GameTime.At(1, 3)));
        Assert.Equal(0.5, daylight.DaylightAt(GameTime.At(1, 6)), 3);
        Assert.Equal(1, daylight.DaylightAt(GameTime.At(1, 12)));
        Assert.Equal(0, daylight.DaylightAt(GameTime.At(1, 22)));
    }
}
