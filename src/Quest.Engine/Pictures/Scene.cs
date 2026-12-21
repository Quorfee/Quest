namespace Quest.Engine.Pictures;

/// <summary>Where a scene is: under the sky, inside, or underground.</summary>
public enum SceneSetting
{
    Outdoor,
    Indoor,
    Cave,
}

/// <summary>What the ground looks like outdoors.</summary>
public enum SceneGround
{
    Grass,
    Heath,
    Moor,
    Marsh,
    Sand,
    Rock,
}

/// <summary>
/// What a location's picture shows, worked out from the same facts the describer uses: the place,
/// what is recognised in its blocks, the time of day, the weather and the season. Front ends either
/// show the pack's own picture for the place (<see cref="Picture"/>) or paint this with
/// <see cref="ScenePainter"/>.
/// </summary>
public sealed record Scene
{
    /// <summary>The place it is a picture of, so a front end can tell when it has changed.</summary>
    public required string Key { get; init; }

    public required string Name { get; init; }

    public SceneSetting Setting { get; init; }

    /// <summary>Outdoor daylight, 0 (night) to 1 (full day).</summary>
    public double Daylight { get; init; } = 1;

    /// <summary>The weather's id: clear, fair, overcast, drizzle, rain, storm, mist, fog, sleet, snow, blizzard.</summary>
    public string Weather { get; init; } = "fair";

    /// <summary>spring, summer, autumn or winter.</summary>
    public string Season { get; init; } = "summer";

    public SceneGround Ground { get; init; }

    /// <summary>Single trees in view; a wood is many.</summary>
    public int Trees { get; init; }

    public bool Wood { get; init; }

    public bool River { get; init; }

    public bool Pond { get; init; }

    public bool Sea { get; init; }

    public bool Bridge { get; init; }

    public int Buildings { get; init; }

    public bool Tower { get; init; }

    public bool Well { get; init; }

    public bool Boat { get; init; }

    public bool Hills { get; init; }

    public bool Mountains { get; init; }

    /// <summary>Indoors: a bed, a hearth, barrels (an inn), an anvil (a forge).</summary>
    public IReadOnlySet<string> Furnishings { get; init; } = new HashSet<string>();

    /// <summary>The pack's own picture for this place, as a full path, if it has one.</summary>
    public string? Picture { get; init; }

    /// <summary>Picks the small things (where the trees stand, the stars) the same way every time.</summary>
    public int Seed { get; init; }
}
