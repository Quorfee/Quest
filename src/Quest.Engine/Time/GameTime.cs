namespace Quest.Engine.Time;

/// <summary>A moment in game time, counted in whole seconds from the start of day 1.</summary>
public readonly record struct GameTime(long TotalSeconds) : IComparable<GameTime>
{
    public const int SecondsPerMinute = 60;
    public const int SecondsPerHour = 60 * SecondsPerMinute;
    public const int SecondsPerDay = 24 * SecondsPerHour;

    /// <summary>Day number, starting at 1.</summary>
    public int Day => (int)(TotalSeconds / SecondsPerDay) + 1;

    public int Hour => (int)(TotalSeconds % SecondsPerDay / SecondsPerHour);

    public int Minute => (int)(TotalSeconds % SecondsPerHour / SecondsPerMinute);

    /// <summary>Fractional hour of the day, 0 to just under 24.</summary>
    public double HourOfDay => TotalSeconds % SecondsPerDay / (double)SecondsPerHour;

    public static GameTime At(int day, int hour, int minute = 0)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(day, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(hour);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(hour, 23);
        ArgumentOutOfRangeException.ThrowIfNegative(minute);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(minute, 59);
        return new(((day - 1L) * SecondsPerDay) + (hour * (long)SecondsPerHour) + (minute * (long)SecondsPerMinute));
    }

    public GameTime Add(TimeSpan span) => new(TotalSeconds + (long)span.TotalSeconds);

    public TimeSpan Since(GameTime earlier) => TimeSpan.FromSeconds(TotalSeconds - earlier.TotalSeconds);

    public int CompareTo(GameTime other) => TotalSeconds.CompareTo(other.TotalSeconds);

    public override string ToString() => $"day {Day}, {Hour:00}:{Minute:00}";

    public static GameTime operator +(GameTime time, TimeSpan span) => time.Add(span);

    public static TimeSpan operator -(GameTime later, GameTime earlier) => later.Since(earlier);

    public static bool operator <(GameTime left, GameTime right) => left.TotalSeconds < right.TotalSeconds;

    public static bool operator >(GameTime left, GameTime right) => left.TotalSeconds > right.TotalSeconds;

    public static bool operator <=(GameTime left, GameTime right) => left.TotalSeconds <= right.TotalSeconds;

    public static bool operator >=(GameTime left, GameTime right) => left.TotalSeconds >= right.TotalSeconds;
}

/// <summary>The broad part of the day, used by the describer, light and NPC behaviour.</summary>
public enum DayPhase
{
    Night,
    Dawn,
    Morning,
    Afternoon,
    Dusk,
    Evening,
}

/// <summary>
/// When the sun rises and sets. A pack can change these for its latitude; with a calendar they follow
/// the seasons, so winter days are short and summer evenings long.
/// </summary>
public sealed record DaylightSettings(double Sunrise = 6.0, double Sunset = 19.0, double TwilightHours = 1.0)
{
    /// <summary>Sunrise and sunset for a given time of year, overriding the fixed hours.</summary>
    public Func<GameTime, (double Sunrise, double Sunset)>? Seasonal { get; init; }

    public (double Sunrise, double Sunset) SunAt(GameTime time) => Seasonal?.Invoke(time) ?? (Sunrise, Sunset);

    public DayPhase PhaseAt(GameTime time)
    {
        var h = time.HourOfDay;
        var (rise, set) = SunAt(time);
        if (h < rise - TwilightHours || h >= set + TwilightHours + 3)
        {
            return DayPhase.Night;
        }

        if (h < rise + TwilightHours)
        {
            return DayPhase.Dawn;
        }

        if (h < 12)
        {
            return DayPhase.Morning;
        }

        if (h < set - TwilightHours)
        {
            return DayPhase.Afternoon;
        }

        return h < set + TwilightHours ? DayPhase.Dusk : DayPhase.Evening;
    }

    /// <summary>Outdoor daylight from 0 (dark) to 1 (full day), ramping through twilight.</summary>
    public double DaylightAt(GameTime time)
    {
        var h = time.HourOfDay;
        var (rise, set) = SunAt(time);
        var up = Math.Clamp((h - (rise - TwilightHours)) / (2 * TwilightHours), 0, 1);
        var down = Math.Clamp(((set + TwilightHours) - h) / (2 * TwilightHours), 0, 1);
        return Math.Min(up, down);
    }
}
