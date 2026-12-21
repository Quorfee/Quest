using Quest.Engine.Pictures;
using Quest.Engine.Runtime;
using Quest.Engine.State;

namespace Quest.Engine.Sounds;

/// <summary>One ambient sound and how loud it is, 0 to 1.</summary>
public sealed record AmbientLayer(string Sound, double Volume);

/// <summary>
/// What you would hear where you are: wind on high ground, rain on the roof, the river, the sea,
/// birds by day and insects at night, a fire crackling, voices in a full room, water dripping in a
/// cave. Worked out from the same scene the pictures are painted from, so sound, picture and words
/// agree. Front ends loop each layer and fade between them as things change.
/// </summary>
public static class Soundscape
{
    /// <summary>Every ambient sound a soundscape can ask for.</summary>
    public static readonly IReadOnlyList<string> Ambient = ["wind", "rain", "storm", "river", "sea", "birds", "night", "fire", "crowd", "drips"];

    /// <summary>Every effect the base pack's verbs and the front ends use.</summary>
    public static readonly IReadOnlyList<string> Effects =
        ["steps", "hooves", "pickup", "door", "lock", "eat", "drink", "fire", "dig", "craft", "chop", "hit", "parry", "spell", "coins", "chime", "sleep", "thunder"];

    public static IReadOnlyList<AmbientLayer> For(GameSession game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (game.CurrentPlace is not { } place)
        {
            return [];
        }

        var scene = game.Pictures.Of(place);
        var crowd = game.BeingsIn(place).Count(e => e.Kind == EntityKind.Npc);
        return For(scene, crowd);
    }

    /// <summary>The layers for a scene with this many people about.</summary>
    public static IReadOnlyList<AmbientLayer> For(Scene scene, int people)
    {
        ArgumentNullException.ThrowIfNull(scene);
        var layers = new Dictionary<string, double>(StringComparer.Ordinal);
        void Add(string sound, double volume) => layers[sound] = Math.Max(layers.GetValueOrDefault(sound), Math.Clamp(volume, 0, 1));

        var weather = scene.Weather;
        var rain = weather switch { "drizzle" => 0.35, "rain" => 0.7, "sleet" => 0.5, _ => 0.0 };
        var storm = weather == "storm";
        var wet = rain > 0 || storm;
        switch (scene.Setting)
        {
            case SceneSetting.Indoor:
                // Weather heard through the walls and roof.
                Add(storm ? "storm" : "rain", (storm ? 0.9 : rain) * 0.4);
                Add("wind", weather is "storm" or "blizzard" ? 0.25 : 0);
                Add("fire", scene.Furnishings.Contains("hearth") ? 0.5 : 0);
                Add("crowd", people >= 2 || scene.Furnishings.Contains("barrels") ? Math.Min(0.7, 0.2 + (people * 0.1)) : 0);
                break;
            case SceneSetting.Cave:
                Add("drips", 0.55);
                Add("wind", 0.12);
                Add("river", scene.River ? 0.3 : 0);
                break;
            default:
                var wind = 0.22 + (scene.Hills ? 0.15 : 0) + (scene.Mountains ? 0.25 : 0) + (scene.Sea ? 0.1 : 0)
                    + (weather switch { "storm" => 0.45, "blizzard" => 0.55, "rain" or "sleet" => 0.15, "fog" or "mist" => -0.12, _ => 0 });
                Add("wind", wind);
                Add(storm ? "storm" : "rain", storm ? 0.9 : rain);
                Add("river", scene.River ? 0.6 : scene.Pond ? 0.2 : 0);
                Add("sea", scene.Sea ? 0.7 : 0);
                var singing = scene.Season is "spring" or "summer" ? 1.0 : scene.Season == "autumn" ? 0.5 : 0.2;
                Add("birds", scene.Daylight > 0.4 && !wet ? (scene.Wood || scene.Trees > 0 ? 0.55 : 0.3) * singing : 0);
                Add("night", scene.Daylight < 0.2 && !wet && scene.Season != "winter" ? 0.35 : 0);
                Add("crowd", people >= 3 ? Math.Min(0.5, 0.1 + (people * 0.05)) : 0);
                break;
        }

        return [.. layers.Where(l => l.Value > 0.01).OrderBy(l => l.Key, StringComparer.Ordinal).Select(l => new AmbientLayer(l.Key, Math.Round(l.Value, 2)))];
    }
}
