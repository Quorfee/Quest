using Quest.Engine.Core;

namespace Quest.Engine.Time;

/// <summary>The scale the player is moving at.</summary>
public enum TravelTier
{
    /// <summary>Inside places, room by room. Actions take seconds to minutes.</summary>
    Room,

    /// <summary>Between notable places. Journeys take hours and can be interrupted.</summary>
    Overland,
}

/// <summary>How much game time one ordinary action takes in each tier.</summary>
public sealed record TierTiming(TimeSpan RoomAction, TimeSpan OverlandStep)
{
    public static TierTiming Default { get; } = new(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(15));

    public TimeSpan ActionCost(TravelTier tier) => tier == TravelTier.Room ? RoomAction : OverlandStep;
}

public sealed record TimeAdvanced(GameTime From, GameTime To) : GameEvent;

public sealed record HourStruck(GameTime At) : GameEvent;

public sealed record DayPhaseChanged(DayPhase From, DayPhase To, GameTime At) : GameEvent;

/// <summary>
/// Game time. It moves only when something takes time, at the speed of the current tier, and
/// announces hours and changes of day phase on the event bus so light, weather and NPCs can follow.
/// </summary>
public sealed class GameClock(EventBus events, GameTime start, DaylightSettings? daylight = null, TierTiming? timing = null)
{
    public GameTime Now { get; private set; } = start;

    public TravelTier Tier { get; set; } = TravelTier.Room;

    public DaylightSettings Daylight { get; } = daylight ?? new DaylightSettings();

    public TierTiming Timing { get; } = timing ?? TierTiming.Default;

    public DayPhase Phase => Daylight.PhaseAt(Now);

    /// <summary>Advances by one ordinary action at the current tier.</summary>
    public void Tick() => Advance(Timing.ActionCost(Tier));

    public void Advance(TimeSpan span)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(span, TimeSpan.Zero);
        if (span == TimeSpan.Zero)
        {
            return;
        }

        SetNow(Now + span);
    }

    /// <summary>
    /// Moves the clock to <paramref name="to"/>, which may be earlier (undo). Events are only
    /// raised when time moves forward.
    /// </summary>
    internal void Restore(GameTime to) => Now = to;

    internal void SetNow(GameTime to)
    {
        var from = Now;
        Now = to;
        if (to <= from)
        {
            return;
        }

        events.Publish(new TimeAdvanced(from, to));

        var firstHour = (from.TotalSeconds / GameTime.SecondsPerHour) + 1;
        var lastHour = to.TotalSeconds / GameTime.SecondsPerHour;
        for (var hour = firstHour; hour <= lastHour; hour++)
        {
            events.Publish(new HourStruck(new GameTime(hour * GameTime.SecondsPerHour)));
        }

        var before = Daylight.PhaseAt(from);
        var after = Daylight.PhaseAt(to);
        if (before != after)
        {
            events.Publish(new DayPhaseChanged(before, after, to));
        }
    }
}
