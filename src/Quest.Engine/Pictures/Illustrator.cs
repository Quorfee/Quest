using Quest.Engine.Content;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.World;

namespace Quest.Engine.Pictures;

/// <summary>
/// Works out the <see cref="Scene"/> for where the player is, like the illustrated adventures of the
/// 1980s: a picture for every location, from the pack where it has one, otherwise painted from what is
/// there. Pictures are optional; the PICTURES command and each front end's setting turn them on or off.
/// </summary>
public sealed class Illustrator(GameSession game)
{
    private static readonly string[] PictureExtensions = [".png", ".jpg", ".jpeg"];

    /// <summary>Whether front ends should show pictures. Not part of the game, so UNDO and saves leave it alone.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The scene where the player is, or null in the dark or nowhere.</summary>
    public Scene? Current() => game.CurrentPlace is { } place && game.Light.CanSee(game.Player) ? Of(place) : null;

    public Scene Of(Place place)
    {
        var features = game.FeaturesOf(place).Select(f => f.Kind.Name).ToList();
        var words = (place.Area?.Tags ?? []).Concat(place.Area?.Nouns ?? []).Concat(features).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Has(params string[] any) => any.Any(words.Contains);

        var setting = place.Kind switch
        {
            PlaceKind.Room or PlaceKind.Building => SceneSetting.Indoor,
            PlaceKind.Cave or PlaceKind.Tunnel => SceneSetting.Cave,
            _ => SceneSetting.Outdoor,
        };

        // On an island, the plan says what country this is.
        var biome = game.Overland.Island is { } island ? island.Plan.BiomeAt(island.CellAt(place.Anchor.X, place.Anchor.Y)) : (Biome?)null;
        var ground = biome switch
        {
            Biome.Heath => SceneGround.Heath,
            Biome.Moor => SceneGround.Moor,
            Biome.Marsh => SceneGround.Marsh,
            Biome.Coast or Biome.Ocean => SceneGround.Sand,
            Biome.Mountains => SceneGround.Rock,
            _ => Has("beach", "shore", "sand") ? SceneGround.Sand : Has("moor") ? SceneGround.Moor : Has("heath") ? SceneGround.Heath : Has("marsh", "bog") ? SceneGround.Marsh : SceneGround.Grass,
        };

        var trees = game.FeaturesOf(place).Where(f => f.Kind == FeatureKinds.Tree).Sum(f => f.Count);
        var settlement = place.Area?.Tags.Contains("settlement") == true || Has("village", "town", "city", "hamlet", "cottage", "cottages");
        var buildings = game.FeaturesOf(place).Count(f => f.Kind == FeatureKinds.Building || f.Kind == FeatureKinds.Walls);
        var furnishings = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (thing, cues) in Furnishing)
        {
            if (Has(cues))
            {
                furnishings.Add(thing);
            }
        }

        return new Scene
        {
            Key = place.Key,
            Name = place.Name,
            Setting = setting,
            Daylight = game.Clock.Daylight.DaylightAt(game.Clock.Now),
            Weather = game.Weather.Current.Id.Name,
            Season = game.Calendar.DateOf(game.Clock.Now).Season.Name,
            Ground = ground,
            Trees = Math.Min(trees, 12),
            Wood = biome == Biome.Forest || Has("wood", "woods", "forest", "copse", "grove"),
            River = Has("river", "stream", "brook", "ford"),
            Pond = Has("pond", "pool", "lake", "mere"),
            Sea = biome is Biome.Coast || Has("sea", "harbour", "harbor", "quay", "beach"),
            Bridge = Has("bridge"),
            Buildings = Math.Max(buildings, settlement ? 3 : Has("mill", "house", "inn", "smithy", "farm", "cottage", "chapel") ? 1 : 0),
            Tower = Has("tower", "keep", "castle"),
            Well = Has("well"),
            Boat = Has("boat", "ferry", "harbour", "quay"),
            Hills = biome is Biome.Hills or Biome.Moor || Has("hill", "hills", "ridge", "barrow"),
            Mountains = biome is Biome.Mountains || Has("mountain", "mountains", "crag", "peak"),
            Furnishings = furnishings,
            Picture = PictureFor(place),
            Seed = StableHash(place.Key),
        };
    }

    private static readonly (string Thing, string[] Cues)[] Furnishing =
    [
        ("bed", ["bed", "pallet", "bunk"]),
        ("hearth", ["hearth", "fire", "fireplace", "kitchen", "inn", "taproom", "tavern", "house", "cottage"]),
        ("barrels", ["inn", "taproom", "tavern", "barrel", "barrels", "cellar", "ale"]),
        ("anvil", ["anvil", "forge", "smithy"]),
        ("altar", ["altar", "shrine", "chapel", "temple"]),
        ("shelves", ["shelf", "shelves", "shop", "store", "books", "library"]),
    ];

    /// <summary>The pack's picture for a place, looked for in the packs from the story down to the base.</summary>
    private string? PictureFor(Place place) =>
        place.Area is { } area && game.Content.Places.TryGetValue(area.Id, out var definition) ? FileFor(game.Content, definition) : null;

    internal static string? FileFor(GameContent content, PlaceDefinition place)
    {
        if (place.Picture is not { Length: > 0 } relative || !PictureExtensions.Contains(Path.GetExtension(relative).ToLowerInvariant()))
        {
            return null;
        }

        foreach (var pack in content.Packs.Reverse())
        {
            if (pack.Folder is { } folder && Path.GetFullPath(Path.Combine(folder, relative)) is var path &&
                path.StartsWith(Path.GetFullPath(folder), StringComparison.Ordinal) && File.Exists(path))
            {
                return path;
            }
        }

        return null;
    }

    private static int StableHash(string text)
    {
        unchecked
        {
            var hash = (int)2166136261;
            foreach (var ch in text)
            {
                hash = (hash ^ ch) * 16777619;
            }

            return hash & 0x7fffffff;
        }
    }
}
