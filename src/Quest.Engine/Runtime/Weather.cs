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

    public WeatherDefinition Current =>
        game.World.Fact(new FactKey(GameSession.WeatherFact, EntityId.None)) is { } id && Id.TryParse(id, out var key)
            && game.Content.Weather.TryGetValue(key, out var weather)
            ? weather
            : Default;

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
        for (var i = 0; i < hours; i++)
        {
            var current = game.Weather.Current;
            var next = game.Weather.Next(current);
            if (next.Id != current.Id)
            {
                game.Ledger.SetFact(new FactKey(GameSession.WeatherFact, EntityId.None), next.Id.ToString(), Cause.Of($"the weather turns to {next.Name}"));
            }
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
        var shelter = game.Items.Contents(player).Where(i => i.Flag(Props.Worn)).Sum(i => game.Items.Parameters(i, "wearable").TryGetValue("warmth", out var w) && double.TryParse(w, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0);
        if (weather.Chill > 0 && exposure > 0)
        {
            var loss = weather.Chill * exposure * Math.Max(0.2, 1 - (shelter / 30));
            game.Ledger.Adjust(player.Id, CoreStats.Warmth, -loss, new Cause($"the {weather.Name} chills you", Soaked));
        }

        if (weather.Wet && !player.Stats.Modifiers.Any(m => m.Cause.Kind == Soaked && m.Cause.Text.StartsWith("your clothes", StringComparison.Ordinal)))
        {
            game.Ledger.Adjust(player.Id, CoreStats.Warmth, -10, new Cause($"your clothes are soaked through by the {weather.Name}", Soaked), Duration.For(now, TimeSpan.FromHours(2)));
            output.Notice($"The {weather.Name} soaks you to the skin.");
        }
    }
}
