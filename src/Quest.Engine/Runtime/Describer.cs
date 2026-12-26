using Quest.Engine.Parsing;
using Quest.Engine.State;
using Quest.Engine.Time;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>What the player perceives at a moment, so changes can be narrated.</summary>
public sealed record Perception(
    string? PlaceKey,
    LightLevel Light,
    IReadOnlyDictionary<Direction, string> Exits,
    IReadOnlyDictionary<string, string> Visible,
    IReadOnlyDictionary<string, string> Features,
    string Weather,
    DayPhase Phase,
    bool Outdoors);

/// <summary>
/// Narrates a place from its prose, features, light, weather and contents, from where the player
/// stands, and after each action reports only what changed.
/// </summary>
public sealed class Describer(GameSession game)
{
    private static readonly HashSet<string> SalientKinds = ["wall", "structure", "tree", "wood", "bridge", "hill", "river", "pond", "well", "tower", "boat"];

    public Perception Perceive(Entity actor)
    {
        var place = game.PlaceOf(actor);
        var light = game.Light.LevelFor(actor);
        var canSee = light != LightLevel.Dark;
        return new Perception(
            place?.Key,
            light,
            place is null || !canSee ? new Dictionary<Direction, string>() : place.Portals.GroupBy(p => p.Direction).ToDictionary(g => g.Key, g => g.First().To.Key),
            canSee ? game.VisiblePlaces(actor).Where(p => place?.Portals.All(x => x.To != p) != false).ToDictionary(p => p.Key, p => p.Name) : [],
            canSee && place is not null ? game.FeaturesOf(place).Where(f => SalientKinds.Contains(f.Kind.Name)).GroupBy(f => f.Key).ToDictionary(g => g.Key, g => g.First().Name) : [],
            game.Weather.Current.Id.ToString(),
            game.Clock.Phase,
            place?.Kind == PlaceKind.Outdoor);
    }

    /// <summary>Describes where the actor is. <paramref name="full"/> gives the whole description, not the brief one.</summary>
    public void Describe(Entity actor, GameOutput output, bool full)
    {
        if (actor == game.Player)
        {
            game.Arrive();
        }

        var place = game.PlaceOf(actor);
        if (place is null)
        {
            output.Add(OutputKind.Prose, "You are nowhere at all.");
            return;
        }

        if (!game.Light.CanSee(actor))
        {
            output.Add(OutputKind.Heading, "Darkness");
            output.Add(OutputKind.Prose, "It is pitch dark. You can't see your hand in front of your face.");
            return;
        }

        output.Heading(Text.Title(place.Name), actor == game.Player ? game.Pictures.Of(place) : null);
        var prose = new List<string>();
        var area = place.Area;
        var authored = area?.Description is not null;
        var brief = game.Content.Places.GetValueOrDefault(area?.Id ?? default)?.Brief;
        if (full || !game.HasVisited(place))
        {
            prose.Add(authored ? area!.Description! : Generated(place));
        }
        else if (brief is not null)
        {
            prose.Add(brief);
        }

        // Things the player made or changed are always worth a mention; for unauthored places, all features are.
        var features = (authored ? game.NewFeaturesOf(place) : game.NewFeaturesOf(place).Concat(place.Kind == PlaceKind.Outdoor ? game.FeaturesOf(place) : []))
            .Where(f => f.Kind.Name is not ("walls" or "roof" or "floor"))
            .DistinctBy(f => f.Key)
            .ToList();
        if (features.Count > 0 && (full || !game.HasVisited(place)))
        {
            prose.Add($"Here you can see {Text.List(features.Select(f => f.Name))}.");
        }

        if (full || !game.HasVisited(place))
        {
            prose.Add(Barriers(place));
            prose.Add(Atmosphere(place));
        }

        output.Add(OutputKind.Prose, string.Join(' ', prose.Where(p => p.Length > 0)));
        output.Add(OutputKind.Prose, Views(actor, place, full));
        output.Add(OutputKind.Prose, Exits(place));
        output.Add(OutputKind.Prose, Contents(actor, place, full));
    }

    public void ReportChanges(Perception before, Entity actor, GameOutput output, bool alreadyDescribed)
    {
        var after = Perceive(actor);
        if (before.PlaceKey != after.PlaceKey)
        {
            if (!alreadyDescribed)
            {
                var place = game.PlaceOf(actor);
                var returning = place is not null && game.HasVisited(place) && game.Light.CanSee(actor);
                if (returning)
                {
                    output.Add(OutputKind.Message, $"You return to {place!.Name}.");
                }

                Describe(actor, output, full: place is not null && !game.HasVisited(place));
            }

            return;
        }

        if ((before.Light == LightLevel.Dark) != (after.Light == LightLevel.Dark))
        {
            if (after.Light == LightLevel.Dark)
            {
                output.Notice("It is now pitch dark.");
            }
            else
            {
                output.Notice("You can see again.");
                Describe(actor, output, full: true);
            }

            return;
        }

        foreach (var (direction, key) in after.Exits.Where(e => !before.Exits.TryGetValue(e.Key, out var k) || k != e.Value))
        {
            var to = game.Places.Find(key);
            output.Notice($"A way opens to the {direction.Name()}{(to is null ? string.Empty : $", {Into(to)}")}.");
        }

        foreach (var direction in before.Exits.Keys.Where(d => !after.Exits.ContainsKey(d)))
        {
            output.Notice($"The way {direction.Name()} is closed off.");
        }

        var opened = after.Visible
            .Where(v => !before.Visible.ContainsKey(v.Key) && !before.Visible.Values.Contains(v.Value))
            .DistinctBy(v => v.Value)
            .Select(v => $"{v.Value} {Towards(actor, game.Places.Find(v.Key))}".Trim())
            .ToList();
        if (opened.Count > 0)
        {
            output.Notice($"You can now see {Text.List(opened)}.");
        }

        foreach (var (key, name) in after.Features.Where(f => !before.Features.ContainsKey(f.Key)))
        {
            output.Notice($"There is now {name} here.");
        }

        foreach (var (key, name) in before.Features.Where(f => !after.Features.ContainsKey(f.Key)))
        {
            output.Notice($"{Text.Capitalise(name)} is gone.");
        }

        if (before.Phase != after.Phase && after.Outdoors)
        {
            output.Notice(after.Phase switch
            {
                DayPhase.Dawn => "The sky greys towards dawn.",
                DayPhase.Morning => "The sun is up.",
                DayPhase.Dusk => "The sun is going down.",
                DayPhase.Evening => "Dusk thickens into evening.",
                DayPhase.Night => "Night has fallen.",
                _ => string.Empty,
            });
        }
    }

    private string Generated(Place place)
    {
        if (place.IsCovered && game.People.PremisesOf(place)?.Description is { } premises)
        {
            return premises;
        }

        var features = game.FeaturesOf(place);
        string? Find(string kind) => features.FirstOrDefault(f => f.Kind.Name == kind)?.Name;
        var walls = Find("walls");
        var roof = Find("roof");
        return place.Kind switch
        {
            PlaceKind.Room => Text.Sentence($"{(place.Cells.Count <= 9 ? "A cramped room" : "A room")}{(walls is null ? string.Empty : $" with {walls}")}") + (roof is null ? string.Empty : $" Overhead is {roof}."),
            PlaceKind.Tunnel => Text.Sentence($"A narrow tunnel{(walls is null ? string.Empty : $", {walls} pressing close on either side")}"),
            PlaceKind.Cave => Text.Sentence($"A cave{(walls is null ? string.Empty : $" of {walls}")}") + (roof is null ? string.Empty : $" Above you is {roof}."),
            _ => "Open country, rough grass and scattered stones under a wide sky.",
        };
    }

    private string Atmosphere(Place place)
    {
        var atmosphere = Weathered(place);
        if (game.Content.Calendars.Count > 0 && place.Area is { } area
            && game.Content.Places.GetValueOrDefault(area.Id)?.Seasons.GetValueOrDefault(game.Calendar.DateOf(game.Clock.Now).Season.Name) is { } seasonal)
        {
            atmosphere = $"{seasonal} {atmosphere}".Trim();
        }

        return atmosphere;
    }

    private string Weathered(Place place)
    {
        var weather = game.Weather.Current;
        if (place.Kind == PlaceKind.Outdoor)
        {
            var phase = game.Clock.Phase switch
            {
                DayPhase.Dawn => "Dawn is breaking.",
                DayPhase.Dusk => "The light is failing.",
                DayPhase.Evening => "Evening is drawing in.",
                DayPhase.Night => "It is night.",
                _ => string.Empty,
            };
            return $"{phase} {weather.Outdoor}".Trim();
        }

        return place.Kind == PlaceKind.Room ? weather.Indoor ?? string.Empty : string.Empty;
    }

    private string Views(Entity actor, Place place, bool full)
    {
        var adjacent = place.Portals.Select(p => p.To).ToHashSet();
        // One mention per name: an area split by a river or a building is still one place to the eye.
        var adjacentNames = adjacent.Select(p => p.Name).Append(place.Name).ToHashSet(StringComparer.Ordinal);
        var distant = game.VisiblePlaces(actor)
            .Where(p => !adjacent.Contains(p) && !adjacentNames.Contains(p.Name))
            .DistinctBy(p => p.Name)
            .ToList();
        var lines = new List<string>();
        if (full && distant.Count > 0 && actor.Position is { } at)
        {
            // Near things are "further off"; far ones are "in the distance", and from high ground you
            // are told why you can see so much.
            var near = distant.Where(p => p.Anchor.HorizontalDistanceTo(at) <= FarAway).Take(4).ToList();
            var far = distant.Where(p => p.Anchor.HorizontalDistanceTo(at) > FarAway).Take(3).ToList();
            var high = game.Light.HeightAboveGround(actor) >= 4;
            if (near.Count > 0)
            {
                lines.Add($"Further off you can see {Text.List(near.Select(p => $"{p.Name} {Towards(actor, p)}".Trim()))}.");
            }

            if (far.Count > 0)
            {
                var list = Text.List(far.Select(p => $"{p.Name} {Towards(actor, p)}".Trim()));
                lines.Add(high ? $"From up here the land opens out, and in the distance you can make out {list}." : $"In the distance you can make out {list}.");
            }
        }

        if (full && actor.Position is { } eye)
        {
            var landmarks = game.Visibility.VisibleLandmarks(
                    // An authored place (Crow Hill) is already named above; only nameless landmarks get a line.
                    distant.Concat(adjacent).Where(p => p.Area is null && p != place).SelectMany(game.FeaturesOf).Where(f => f.Landmark),
                    eye,
                    game.Light.SightRange(actor) * 3)
                .Where(f => !game.Areas.Any(a => a.Kind == PlaceKind.Outdoor && a.Bounds.ContainsColumn(f.Bounds.Centre.X, f.Bounds.Centre.Y)))
                .DistinctBy(f => f.Name)
                .Take(2)
                .ToList();
            foreach (var landmark in landmarks)
            {
                var direction = Directions.FromOffset(landmark.Bounds.Centre.X - eye.X, landmark.Bounds.Centre.Y - eye.Y);
                lines.Add($"Away to the {direction.Name()} rises {landmark.Name}.");
            }
        }

        if (full && place.Kind == PlaceKind.Outdoor && game.Overland.Describe(actor, place) is { Length: > 0 } afar)
        {
            lines.Add(afar);
        }

        return string.Join(' ', lines);
    }

    private static string Exits(Place place)
    {
        if (place.Portals.Count == 0)
        {
            return "There is no obvious way out.";
        }

        // Ways to the same kind of somewhere go together: "north-east and west to open country".
        var exits = place.Portals
            .OrderBy(p => p.Direction)
            // Grouped by name, so both banks of a village split by its river read as one place.
            .GroupBy(p => (p.Kind == PortalKind.Door, p.To.Name))
            .Select(g =>
            {
                var directions = Text.List(g.Select(p => p.Direction.Name()));
                var first = g.First();
                return first.Kind == PortalKind.Door ? $"{directions} through a doorway {Into(first.To)}" : $"{directions} {Into(first.To)}";
            });
        return $"Exits: {Text.List(exits)}.";
    }

    /// <summary>
    /// Why the ways that aren't exits are closed: "Buildings crowd in close, hemming you in to the
    /// south and west." Without this, a missing exit reads as an unexplained void.
    /// </summary>
    private static string Barriers(Place place)
    {
        var open = place.Portals.Select(p => p.Direction).Where(Directions.IsCompass).Distinct().Order().ToList();
        var sentences = place.Barriers
            .GroupBy(b => b.Value, b => b.Key)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var directions = g.Order().ToList();
                var towards = $"to the {Text.List(directions.Select(d => d.Name()))}";
                return g.Key switch
                {
                    BarrierKind.Built when directions.Count >= 4 && open.Count > 0 && directions.Count + open.Count == 8 =>
                        $"Buildings crowd in close here, hemming you in on every side but the {Text.List(open.Select(d => d.Name()))}.",
                    BarrierKind.Built when directions.Count >= 3 => $"Buildings crowd in close here, hemming you in {towards}.",
                    BarrierKind.Built => $"Walls and buildings block the way {towards}.",
                    BarrierKind.Water => $"Deep water bars the way {towards}.",
                    BarrierKind.Steep => $"The ground rises too steeply to climb {towards}.",
                    BarrierKind.Trees => $"Trees grow too thickly to pass {towards}.",
                    BarrierKind.Drop => $"The ground falls away too sharply to follow {towards}.",
                    _ => $"{Text.Capitalise(towards)} the land gives out into trackless wild.",
                };
            });
        return string.Join(' ', sentences);
    }

    private static string Into(Place place) => place.IsCovered ? $"into {place.Name}" : $"to {place.Name}";

    private string Contents(Entity actor, Place place, bool full)
    {
        var parts = new List<string>();
        var items = game.Items.ItemsIn(place).ToList();
        if (items.Count > 0)
        {
            parts.Add($"You can see {game.Items.List(items)} here.");
        }

        parts.AddRange(game.People.Presences([.. game.BeingsIn(place).Where(b => b != actor)], full));

        return string.Join(' ', parts);
    }

    /// <summary>Blocks beyond which a place is "in the distance" rather than "further off".</summary>
    private const double FarAway = 40;

    private static string Towards(Entity actor, Place? place)
    {
        if (place is null || actor.Position is not { } eye)
        {
            return string.Empty;
        }

        var target = place.Anchor;
        return $"to the {Directions.FromOffset(target.X - eye.X, target.Y - eye.Y).Name()}";
    }
}
