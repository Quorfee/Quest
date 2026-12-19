using Quest.Engine.Content;
using Quest.Engine.Core;

namespace Quest.Engine.Time;

/// <summary>A date on the story's calendar.</summary>
public sealed record CalendarDate(int Year, int DayOfYear, MonthDefinition Month, int DayOfMonth, SeasonDefinition Season, double SeasonProgress)
{
    /// <summary>"the 3rd of Hazelmonth".</summary>
    public string Spoken => $"the {Ordinal(DayOfMonth)} of {Month.Name}";

    /// <summary>"early autumn", "midwinter", "late spring".</summary>
    public string SeasonPhrase => SeasonProgress switch
    {
        < 0.34 => $"early {Season.Name}",
        < 0.67 => $"mid{(Season.Name is "summer" or "winter" ? string.Empty : "-")}{Season.Name}",
        _ => $"late {Season.Name}",
    };

    public static string Ordinal(int n) => n + ((n % 100) is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });
}

/// <summary>
/// Turns game days into dates and seasons, and gives the day's typical temperature and day length,
/// changing gradually day by day between season midpoints.
/// </summary>
public sealed class Calendar
{
    public static CalendarDefinition Default { get; } = new()
    {
        Id = Id.Of("base", "calendar"),
        Months = [.. Enumerable.Range(1, 8).Select(i => new MonthDefinition { Name = $"month {i}" })],
        Seasons =
        [
            new() { Name = "spring", Start = 1, Temperature = 9, Sunrise = 6, Sunset = 19 },
            new() { Name = "summer", Start = 15, Temperature = 18, Sunrise = 4.5, Sunset = 21.5 },
            new() { Name = "autumn", Start = 29, Temperature = 10, Sunrise = 6.5, Sunset = 18 },
            new() { Name = "winter", Start = 43, Temperature = 2, Sunrise = 8, Sunset = 16 },
        ],
    };

    public Calendar(CalendarDefinition definition, int? start = null)
    {
        Definition = definition.Months.Count == 0 || definition.Seasons.Count == 0 ? Default with { Start = definition.Start } : definition;
        YearDays = Definition.Months.Sum(m => Math.Max(1, m.Days));
        Start = Math.Clamp(start ?? Definition.Start, 1, YearDays);
    }

    public CalendarDefinition Definition { get; }

    public int YearDays { get; }

    public int Start { get; }

    public CalendarDate DateOf(GameTime time) => DateOfDay(time.Day);

    public CalendarDate DateOfDay(int gameDay)
    {
        var absolute = (gameDay - 1) + (Start - 1);
        var year = Definition.FirstYear + (absolute / YearDays);
        var dayOfYear = (absolute % YearDays) + 1;
        var remaining = dayOfYear;
        var month = Definition.Months[^1];
        foreach (var m in Definition.Months)
        {
            if (remaining <= Math.Max(1, m.Days))
            {
                month = m;
                break;
            }

            remaining -= Math.Max(1, m.Days);
        }

        var (season, length, into) = SeasonOn(dayOfYear);
        return new CalendarDate(year, dayOfYear, month, remaining, season, (into + 0.5) / length);
    }

    /// <summary>Festivals on a day, if any.</summary>
    public IEnumerable<FestivalDefinition> FestivalsOn(GameTime time)
    {
        var day = DateOf(time).DayOfYear;
        return Definition.Festivals.Where(f => f.Day == day);
    }

    /// <summary>The day's typical temperature at sea level, blending from one season's middle to the next's.</summary>
    public double MeanTemperature(GameTime time) => Blend(time, s => s.Temperature);

    public double Sunrise(GameTime time) => Blend(time, s => s.Sunrise);

    public double Sunset(GameTime time) => Blend(time, s => s.Sunset);

    private (SeasonDefinition Season, int Length, int Into) SeasonOn(int dayOfYear)
    {
        var seasons = Definition.Seasons.OrderBy(s => s.Start).ToList();
        var index = seasons.FindLastIndex(s => s.Start <= dayOfYear);
        if (index < 0)
        {
            index = seasons.Count - 1;
        }

        var season = seasons[index];
        var next = index + 1 < seasons.Count ? seasons[index + 1].Start : seasons[0].Start + YearDays;
        var into = dayOfYear >= season.Start ? dayOfYear - season.Start : dayOfYear + YearDays - season.Start;
        return (season, Math.Max(1, next - season.Start), into);
    }

    private double Blend(GameTime time, Func<SeasonDefinition, double> value)
    {
        var seasons = Definition.Seasons.OrderBy(s => s.Start).ToList();
        var dayOfYear = DateOf(time).DayOfYear + (time.HourOfDay / 24);

        // Each season's value holds at its middle; between middles it changes steadily, day by day.
        var middles = seasons.Select((s, i) =>
        {
            var end = i + 1 < seasons.Count ? seasons[i + 1].Start : seasons[0].Start + YearDays;
            return (Middle: s.Start + ((end - s.Start) / 2.0), Value: value(s));
        }).ToList();
        for (var i = 0; i < middles.Count; i++)
        {
            var a = middles[i];
            var b = i + 1 < middles.Count ? middles[i + 1] : (Middle: middles[0].Middle + YearDays, middles[0].Value);
            var d = dayOfYear < middles[0].Middle ? dayOfYear + YearDays : dayOfYear;
            if (d >= a.Middle && d < b.Middle)
            {
                var t = (d - a.Middle) / (b.Middle - a.Middle);
                return a.Value + ((b.Value - a.Value) * t);
            }
        }

        return middles[0].Value;
    }
}
