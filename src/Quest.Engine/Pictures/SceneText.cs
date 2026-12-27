using Quest.Engine.Runtime;

namespace Quest.Engine.Pictures;

/// <summary>A location's picture said in words, for screen readers: what someone looking at it would see.</summary>
public static class SceneText
{
    public static string Describe(Scene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        // What a pack's own picture shows isn't known, only what it is of.
        if (scene.Picture is not null)
        {
            return $"Picture of {scene.Name}.";
        }

        var seen = scene.Setting == SceneSetting.Outdoor ? Outdoors(scene) : Indoors(scene);
        return seen.Count == 0 ? $"Picture of {scene.Name}." : $"Picture of {scene.Name}: {Text.List(seen)}.";
    }

    private static List<string> Outdoors(Scene scene)
    {
        var seen = new List<string>();
        void Add(bool there, string what)
        {
            if (there)
            {
                seen.Add(what);
            }
        }

        Add(scene.Daylight < 0.25, "a night sky");
        Add(scene.Daylight is >= 0.25 and < 0.75, "a half-lit sky");
        Add(scene.Weather is not ("clear" or "fair"), scene.Weather == "overcast" ? "cloud" : scene.Weather);
        Add(scene.Mountains, "mountains");
        Add(scene.Hills && !scene.Mountains, "hills");
        Add(scene.Sea, "the sea");
        Add(scene.River, scene.Bridge ? "a river with a bridge" : "a river");
        Add(scene.Bridge && !scene.River, "a bridge");
        Add(scene.Pond, "a pond");
        Add(scene.Wood, "a wood");
        Add(!scene.Wood && scene.Trees > 0, scene.Trees == 1 ? "a tree" : "trees");
        Add(scene.Buildings > 0, scene.Buildings == 1 ? "a cottage" : "cottages");
        Add(scene.Tower, "a tower");
        Add(scene.Well, "a well");
        Add(scene.Boat, "a boat");
        return seen;
    }

    private static List<string> Indoors(Scene scene) =>
        [scene.Setting == SceneSetting.Cave ? "rock walls" : "a room", .. scene.Furnishings.Order(StringComparer.Ordinal).Select(f => f.EndsWith('s') ? f : $"{Text.Article(f)} {f}")];
}
