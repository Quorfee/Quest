using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Time;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>
/// UK-style weather. Each hour it may change, following the pack's transition weights; outdoors it
/// changes descriptions, shortens sight, and applies timed ledger effects (soaked clothes drain Warmth).
/// </summary>
public sealed class WeatherService(GameSession game)
{
    private static readonly WeatherDefinition Fallback = new()
    {
        Id = Id.Of("base", "fair"),
        Name = "fair",
        Outdoor = "The sky is pale and quiet.",
    };

    public WeatherDefinition Default =>
        game.Content.Weather.GetValueOrDefault(Id.Of("base", "overcast")) ?? game.Content.Weather.Values.FirstOrDefault() ?? Fallback;

    /// <summary>Recent weather at the island's western edge, newest first, one entry an hour.</summary>
    public static readonly Id HistoryFact = Id.Of("base", "weather-history");

    private const int HistoryHours = 72;

    /// <summary>The weather where the player is.</summary>
    public WeatherDefinition Current => game.Player.Position is { } p ? At(p) : Effective(Front, null);

    /// <summary>The weather arriving at the western edge now: what the rest of the island gets later.</summary>
    public WeatherDefinition Front => Find(game.World.Fact(new FactKey(GameSession.WeatherFact, EntityId.None))) ?? Default;

    /// <summary>
    /// The weather at a place. Fronts roll in from the west and cross the land at the <c>front-speed</c>
    /// setting (blocks an hour), so the east gets the west's weather some hours later.
    /// </summary>
    public WeatherDefinition At(BlockPos position)
    {
        var delay = HoursBehindFront(position);
        var history = History();
        var state = delay <= 0 || history.Count == 0 ? Front : Find(history[Math.Min(delay, history.Count) - 1]) ?? Front;
        return Effective(state, position);
    }

    /// <summary>Hours a front takes to reach this column from the western edge.</summary>
    public int HoursBehindFront(BlockPos position)
    {
        var speed = double.TryParse(game.Content.Setting("front-speed"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0 ? v : 200;
        return (int)Math.Floor((position.X - game.Blocks.Bounds.Min.X) / speed);
    }

    /// <summary>Hourly weather at the western edge, newest first: entry i is how it was i + 1 hours ago.</summary>
    public IReadOnlyList<string> History() =>
        game.World.Fact(new FactKey(HistoryFact, EntityId.None))?.Split(',', StringSplitOptions.RemoveEmptyEntries) ?? [];

    /// <summary>Moves the front on an hour: the old edge weather joins the history and the next arrives.</summary>
    internal void Advance(WeatherDefinition next, Cause cause)
    {
        var history = History().Prepend(Front.Id.ToString()).Take(HistoryHours);
        game.Ledger.SetFact(new FactKey(HistoryFact, EntityId.None), string.Join(',', history), cause);
        if (next.Id != Front.Id)
        {
            game.Ledger.SetFact(new FactKey(GameSession.WeatherFact, EntityId.None), next.Id.ToString(), cause);
        }
    }

    /// <summary>Below freezing, rain falls as snow and drizzle as sleet.</summary>
    private WeatherDefinition Effective(WeatherDefinition weather, BlockPos? position) =>
        !weather.Frozen.IsEmpty && game.Content.Weather.TryGetValue(weather.Frozen, out var frozen)
            && Temperature(position, weather) <= 0.5
            ? frozen
            : weather;

    private WeatherDefinition? Find(string? id) =>
        Id.TryParse(id, out var key) && game.Content.Weather.TryGetValue(key, out var weather) ? weather : null;

    /// <summary>
    /// The temperature in °C: the calendar's figure for the day, warmest mid-afternoon and coldest before
    /// dawn, nudged by the weather, and colder with height (the <c>lapse</c> setting, degrees per block,
    /// about three times real by default for a starker climate).
    /// </summary>
    public double Temperature(BlockPos? position = null, WeatherDefinition? weather = null)
    {
        var now = game.Clock.Now;
        var mean = game.Content.Calendars.Count > 0 ? game.Calendar.MeanTemperature(now) : 10;
        var diurnal = 4 * Math.Sin(2 * Math.PI * (now.HourOfDay - 9) / 24);
        var lapse = double.TryParse(game.Content.Setting("lapse"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var l) ? l : 0.0195;
        var height = position is { } p ? Math.Max(0, p.Z - RegionGenerator.Ground) : 0;
        return mean + diurnal + (weather ?? Front).Temperature - (lapse * height);
    }

    /// <summary>Rolls the next hour's weather from the current one's transition weights.</summary>
    public WeatherDefinition Next(WeatherDefinition current)
    {
        if (current.Next.Count == 0)
        {
            return current;
        }

        var options = current.Next
            .Select(kv => (Weather: game.Content.Weather.GetValueOrDefault(Id.Qualify(kv.Key, current.Id.Namespace)), kv.Value))
            .Where(o => o.Weather is not null)
            .ToList();
        var total = options.Sum(o => o.Value);
        var roll = game.Random.NextDouble() * total;
        foreach (var (weather, weight) in options)
        {
            roll -= weight;
            if (roll <= 0)
            {
                return weather!;
            }
        }

        return current;
    }
}

/// <summary>Moves the weather on each hour and soaks or chills anyone out in it.</summary>
internal sealed class WeatherSystem : ITurnSystem
{
    private static readonly Id Soaked = Id.Of("base", "soaked");

    public void AfterAction(GameSession game, GameOutput output, TimeSpan elapsed)
    {
        var now = game.Clock.Now;
        var from = now + (-elapsed);
        var hours = (int)((now.TotalSeconds / GameTime.SecondsPerHour) - (from.TotalSeconds / GameTime.SecondsPerHour));
        var was = game.Weather.Current;
        for (var i = 0; i < Math.Min(hours, 72); i++)
        {
            var front = game.Weather.Front;
            var next = game.Weather.Next(front);
            game.Weather.Advance(next, Cause.Of(next.Id != front.Id ? $"the weather turns to {next.Name}" : "the weather holds"));
        }

        var player = game.Player;
        var weather = game.Weather.Current;
        if (weather.Id != was.Id && game.Light.CanSee(player))
        {
            var outdoors = game.PlaceOf(player) is { Kind: PlaceKind.Outdoor };
            var line = outdoors ? weather.Arrives ?? weather.Outdoor : weather.Indoor;
            if (line is not null)
            {
                output.Notice(line);
            }
        }

        if (game.PlaceOf(player) is not { Kind: PlaceKind.Outdoor })
        {
            return;
        }

        var exposure = elapsed.TotalHours;
        var shelter = game.Items.Contents(player).Where(i => i.Flag(Props.Worn)).Sum(i => NeedsSystem.Insulation(game, i));
        if (weather.Chill > 0 && exposure > 0)
        {
            var loss = weather.Chill * exposure * Math.Max(0.2, 1 - (shelter / 30)) * (game.Survival?.Cold ?? 1);
            game.Ledger.Adjust(player.Id, CoreStats.Warmth, -loss, new Cause($"the {weather.Name} chills you", Soaked));
        }

        // Cold air chills you whatever the sky is doing; good clothes keep most of it out.
        var temperature = game.Weather.Temperature(player.Position, weather);
        if (temperature < 12 && exposure > 0)
        {
            var cold = (12 - temperature) * 0.6 * exposure * Math.Max(0.2, 1 - (shelter / 30)) * (game.Survival?.Cold ?? 1);
            game.Ledger.Adjust(player.Id, CoreStats.Warmth, -cold, new Cause(temperature <= 0 ? "the freezing air" : "the cold air", Soaked));
        }

        if (weather.Wet && !player.Stats.Modifiers.Any(m => m.Cause.Kind == Soaked && m.Cause.Text.StartsWith("your clothes", StringComparison.Ordinal)))
        {
            game.Ledger.Adjust(player.Id, CoreStats.Warmth, -10, new Cause($"your clothes are soaked through by the {weather.Name}", Soaked), Duration.For(now, TimeSpan.FromHours(2)));
            output.Notice($"The {weather.Name} soaks you to the skin.");
        }
    }
}

/// <summary>People with no home of their own caught out in heavy weather head for the nearest roof (those with homes go home; see <see cref="PeopleService.Decide"/>).</summary>
internal sealed class ShelterSystem : ITurnSystem
{
    public void AfterAction(GameSession game, GameOutput output, TimeSpan elapsed)
    {
        if (elapsed <= TimeSpan.Zero)
        {
            return;
        }

        var here = game.CurrentPlace;
        foreach (var npc in game.World.Entities.Where(e => e.Kind == EntityKind.Npc && !e.Flag(Props.Dead) && !e.Flag(Props.Hostile) && e.Position is not null && e.Property(PeopleService.HomeProp) is null).ToList())
        {
            var position = npc.Position!.Value;
            var weather = game.Weather.At(position);
            if (!weather.Wet || weather.Sight > 0.65 || game.PlaceOf(position) is not { Kind: PlaceKind.Outdoor } outside)
            {
                continue;
            }

            var shelter = game.Places.Places
                .Where(p => p.IsCovered && p.Kind == PlaceKind.Room && p.Cells.Count > 0)
                .MinBy(p => p.Anchor.DistanceTo(position));
            if (shelter is null)
            {
                continue;
            }

            var cause = new Cause($"{npc.Name} shelters from the {weather.Name}", default, npc.Id);
            game.Ledger.SetPosition(npc.Id, shelter.Anchor, cause);
            game.Ledger.SetProperty(npc.Id, Props.Doing, $"sheltering from the {weather.Name}", cause);
            if (outside == here && game.Light.CanSee(game.Player))
            {
                output.Notice($"{game.People.Subject(npc)} pulls up a collar and hurries off to get out of the {weather.Name}.");
            }
        }
    }
}
