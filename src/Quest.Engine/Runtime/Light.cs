using Quest.Engine.State;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

public enum LightLevel
{
    /// <summary>You can't see a thing.</summary>
    Dark,

    /// <summary>Starlight, twilight, or daylight leaking into a cave mouth.</summary>
    Dim,

    /// <summary>A lamp, a fire, or daylight through a doorway.</summary>
    Lit,

    /// <summary>Open daylight.</summary>
    Daylight,
}

/// <summary>Light and darkness: daylight by the clock and weather, lit places, and carried lamps.</summary>
public sealed class LightModel(GameSession game)
{
    public LightLevel LevelFor(Entity actor)
    {
        var place = game.PlaceOf(actor);
        if (place is null)
        {
            return LightLevel.Dark;
        }

        var carried = game.Items.AllCarried(actor).Any(i => i.Flag(Props.Lit))
            || game.Items.ItemsIn(place).Any(i => i.Flag(Props.Lit));
        var level = Ambient(place);
        return carried && level < LightLevel.Lit ? LightLevel.Lit : level;
    }

    public bool CanSee(Entity actor) => LevelFor(actor) != LightLevel.Dark;

    /// <summary>How light a place is on its own, without lamps.</summary>
    public LightLevel Ambient(Place place)
    {
        var daylight = game.Clock.Daylight.DaylightAt(game.Clock.Now) * game.Weather.Current.Light;
        switch (place.Kind)
        {
            case PlaceKind.Outdoor:
                return daylight >= 0.25 ? LightLevel.Daylight : LightLevel.Dim;
            case PlaceKind.Room:
                if (place.Area?.Tags.Contains("lit") == true)
                {
                    return LightLevel.Lit;
                }

                return daylight >= 0.35 ? LightLevel.Lit : LightLevel.Dark;
            default:
                // Caves and tunnels catch a little daylight only near a way out.
                var nearDaylight = daylight >= 0.35 && place.Portals.Any(p => p.To.Kind == PlaceKind.Outdoor) && place.Cells.Count <= 24;
                return nearDaylight ? LightLevel.Dim : LightLevel.Dark;
        }
    }

    /// <summary>How far you can see, in blocks.</summary>
    public double SightRange(Entity actor)
    {
        var weather = game.Weather.Current;
        var place = game.PlaceOf(actor);
        var outdoors = place?.Kind == PlaceKind.Outdoor;
        return LevelFor(actor) switch
        {
            LightLevel.Daylight => 96 * weather.Sight,
            LightLevel.Lit when outdoors => 8,
            LightLevel.Lit => 16,
            LightLevel.Dim => outdoors ? 16 * weather.Sight : 4,
            _ => 0,
        };
    }
}
