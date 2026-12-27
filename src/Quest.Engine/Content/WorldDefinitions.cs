using Quest.Engine.Core;
using Quest.Engine.Packs;
using Quest.Engine.World;

namespace Quest.Engine.Content;

/// <summary>
/// An authored place: a Level 9 style room of prose plus tags, laid over the block world by bounds.
/// Bounds are <c>x0,y0 - x1,y1</c> in region blocks.
/// </summary>
public sealed record PlaceDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    public PlaceKind Kind { get; init; } = PlaceKind.Outdoor;

    public string? Bounds { get; init; }

    /// <summary><c>room</c> or <c>overland</c>.</summary>
    public string Tier { get; init; } = "room";

    /// <summary>Minutes to cross on foot.</summary>
    public double Crossing { get; init; } = 1;

    public Id Parent { get; init; }

    public string? Description { get; init; }

    /// <summary>A one-line description for returning visits.</summary>
    public string? Brief { get; init; }

    /// <summary>A picture of the place, a PNG or JPEG path inside the pack ("pictures/smithy.png").</summary>
    public string? Picture { get; init; }

    public IReadOnlyList<string> Nouns { get; init; } = [];

    public IReadOnlyList<string> Tags { get; init; } = [];

    public bool Landmark { get; init; }

    /// <summary>Items placed here at the start.</summary>
    public IReadOnlyList<Id> Items { get; init; } = [];

    /// <summary>A line added to the description in each season, by season name ("winter: The stream is iced at the edges.").</summary>
    public IReadOnlyDictionary<string, string> Seasons { get; init; } = new Dictionary<string, string>();

    /// <summary>Things that can be gathered here, item id (bare names in this pack) to how many.</summary>
    [PackIds]
    public IReadOnlyDictionary<string, int> Resources { get; init; } = new Dictionary<string, int>();

    /// <summary>What can interrupt a journey through here.</summary>
    public IReadOnlyList<EncounterDefinition> Encounters { get; init; } = [];
}

/// <summary>Something that can happen on the road.</summary>
public sealed record EncounterDefinition
{
    public required string Text { get; init; }

    /// <summary>Chance per hour of travel, 0 to 1. Tripled at night.</summary>
    public double Chance { get; init; } = 0.1;

    /// <summary>A creature that turns up, if any.</summary>
    public Id Creature { get; init; }

    public bool NightOnly { get; init; }
}

/// <summary>Where things are in a region: river, bridge, roads, buildings, woods and hills.</summary>
public sealed record RegionDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    public int Width { get; init; } = 128;

    public int Depth { get; init; } = 128;

    /// <summary>Where the player starts, <c>x,y</c>.</summary>
    public string? Start { get; init; }

    public RiverDefinition? River { get; init; }

    public IReadOnlyList<RoadDefinition> Roads { get; init; } = [];

    public IReadOnlyList<BuildingDefinition> Buildings { get; init; } = [];

    public IReadOnlyList<WoodDefinition> Woods { get; init; } = [];

    public IReadOnlyList<HillDefinition> Hills { get; init; } = [];
}

/// <summary>A river running south to north, meandering about <see cref="X"/>.</summary>
public sealed record RiverDefinition
{
    public int X { get; init; }

    public int Width { get; init; } = 5;

    public int Depth { get; init; } = 2;

    public int Meander { get; init; } = 4;

    /// <summary>Where the bridge crosses, as a y coordinate; omit for no bridge.</summary>
    public int? Bridge { get; init; }

    public int BridgeWidth { get; init; } = 3;

    /// <summary>A shallow ford at this y, if any.</summary>
    public int? Ford { get; init; }
}

public sealed record RoadDefinition
{
    /// <summary><c>x0,y0 - x1,y1</c>: a straight run of road.</summary>
    public required string From { get; init; }

    public int Width { get; init; } = 3;

    public Id Material { get; init; } = Id.Of("base", "gravel");
}

public sealed record BuildingDefinition
{
    public required string At { get; init; }

    public Id Walls { get; init; } = Id.Of("base", "masonry");

    public Id Roof { get; init; } = Id.Of("base", "thatch");

    public Id Floor { get; init; } = Id.Of("base", "planks");

    /// <summary>The side the door is on: north, east, south or west.</summary>
    public string Door { get; init; } = "south";

    public int Height { get; init; } = 3;

    /// <summary>Internal walls splitting it into rooms: <c>x</c> or <c>y</c> lines, each with a doorway.</summary>
    public IReadOnlyList<string> Partitions { get; init; } = [];

    /// <summary>A door hung in the front doorway; without one the doorway stands open.</summary>
    public DoorFitting? Fitted { get; init; }
}

/// <summary>A door hung in a doorway: which door item, how it starts, its key and its owner.</summary>
public sealed record DoorFitting
{
    public Id Item { get; init; } = Id.Of("base", "door");

    /// <summary>open, closed or locked.</summary>
    public string State { get; init; } = "closed";

    /// <summary>The key item (or group) that fits its lock, if it has one.</summary>
    public Id Key { get; init; }

    /// <summary>The NPC who owns it: they carry the key and lock up at night.</summary>
    public Id Owner { get; init; }
}

public sealed record WoodDefinition
{
    public required string At { get; init; }

    /// <summary>Trees per square block.</summary>
    public double Density { get; init; } = 0.05;
}

public sealed record HillDefinition
{
    public required string At { get; init; }

    public int Height { get; init; } = 8;

    public Id Material { get; init; } = Id.Of("base", "stone");

    /// <summary>A cave carved into the hill: <c>x0,y0 - x1,y1</c>, with a passage out on <see cref="Mouth"/>.</summary>
    public string? Cave { get; init; }

    public string Mouth { get; init; } = "south";
}

/// <summary>A UK weather state: how it reads, what it does to sight and comfort, and what tends to follow.</summary>
public sealed record WeatherDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    /// <summary>How the sky reads outdoors ("A thin drizzle drifts across the fields.").</summary>
    public required string Outdoor { get; init; }

    /// <summary>How it reads from inside ("Rain patters on the roof.").</summary>
    public string? Indoor { get; init; }

    /// <summary>Said when this weather sets in.</summary>
    public string? Arrives { get; init; }

    /// <summary>Multiplies outdoor sight range: fog 0.15, mist 0.4.</summary>
    public double Sight { get; init; } = 1;

    /// <summary>Multiplies daylight: heavy cloud makes for a gloomy afternoon.</summary>
    public double Light { get; init; } = 1;

    /// <summary>Wet weather soaks you if you stay out in it.</summary>
    public bool Wet { get; init; }

    /// <summary>Degrees this weather adds to (or takes from) the day's temperature.</summary>
    public double Temperature { get; init; }

    /// <summary>What it becomes at or below freezing: rain falls as snow, drizzle as sleet.</summary>
    public Id Frozen { get; init; }

    /// <summary>Warmth lost per hour outdoors, before clothing.</summary>
    public double Chill { get; init; }

    /// <summary>Weather id (bare names in this pack) to relative chance of changing to it each hour.</summary>
    [PackIds]
    public IReadOnlyDictionary<string, double> Next { get; init; } = new Dictionary<string, double>();
}

/// <summary>
/// A survival preset for the Temporal meters (Peaceful, Realistic, Brutal): how fast needs grow and
/// whether going without can hurt or kill. The <c>survival</c> setting names the default; players can
/// pick another when they start.
/// </summary>
public sealed record SurvivalDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    public string? Description { get; init; }

    /// <summary>Hunger, thirst and fatigue gained per hour awake.</summary>
    public double Hunger { get; init; } = 4;

    public double Thirst { get; init; } = 5;

    public double Fatigue { get; init; } = 3;

    /// <summary>Warmth lost to weather, times this.</summary>
    public double Cold { get; init; } = 1;

    /// <summary>Health lost per hour for each need that is at its worst (starving, parched, freezing, exhausted).</summary>
    public double Harm { get; init; } = 2;

    /// <summary>Needs never take Health below this. 0 means they can kill.</summary>
    public double Floor { get; init; } = 15;

    /// <summary>Health regained per hour of sleep while no need is at its worst.</summary>
    public double Healing { get; init; } = 4;
}

/// <summary>
/// The story's calendar: a compressed year of named months and seasons, each season with its typical
/// temperature and day length, plus festivals. The default is a 56-day year of eight 7-day months and
/// four 14-day seasons, fast enough to watch the land change.
/// </summary>
public sealed record CalendarDefinition : IDefinition
{
    public required Id Id { get; init; }

    public IReadOnlyList<MonthDefinition> Months { get; init; } = [];

    /// <summary>Seasons in order through the year; each starts on its <c>start</c> day of the year.</summary>
    public IReadOnlyList<SeasonDefinition> Seasons { get; init; } = [];

    public IReadOnlyList<FestivalDefinition> Festivals { get; init; } = [];

    /// <summary>The day of the year that game day 1 falls on (stories set this with the <c>calendar-start</c> setting).</summary>
    public int Start { get; init; } = 1;

    /// <summary>The year game day 1 falls in.</summary>
    public int FirstYear { get; init; } = 1;

    /// <summary>What the years are counted from ("of the Settlement").</summary>
    public string? Era { get; init; }
}

public sealed record MonthDefinition
{
    public required string Name { get; init; }

    public int Days { get; init; } = 7;
}

public sealed record SeasonDefinition
{
    public required string Name { get; init; }

    /// <summary>Day of the year it begins, from 1.</summary>
    public int Start { get; init; } = 1;

    /// <summary>Typical midday temperature at sea level in the middle of the season, in °C.</summary>
    public double Temperature { get; init; } = 10;

    /// <summary>Sunrise and sunset hours in the middle of the season.</summary>
    public double Sunrise { get; init; } = 6;

    public double Sunset { get; init; } = 19;

    /// <summary>A line for the season outdoors ("Frost silvers the grass.").</summary>
    public string? Outdoor { get; init; }
}

public sealed record FestivalDefinition
{
    public required string Name { get; init; }

    /// <summary>Day of the year.</summary>
    public int Day { get; init; }

    public string? Text { get; init; }
}

/// <summary>
/// A procedurally generated island (plan decision 11). Generation is staged: heightmap and coastline,
/// then climate, hydrology, settlements by logic, roads with crossings, and set pieces, all on a coarse
/// plan from the seed; block chunks are generated from the plan on demand.
/// </summary>
public sealed record IslandDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    /// <summary>Plan cells along each side.</summary>
    public int Size { get; init; } = 96;

    /// <summary>Blocks along each side of a plan cell.</summary>
    public int Cell { get; init; } = 64;

    /// <summary>Blocks from sea level to the highest peak.</summary>
    public int Height { get; init; } = 120;

    /// <summary>Blocks from sea level down to the deepest sea floor.</summary>
    public int SeaDepth { get; init; } = 24;

    /// <summary>How much of the square is land: higher makes a bigger island.</summary>
    public double Land { get; init; } = 0.8;

    /// <summary>Drainage (in rain-weighted cells) a stream needs before it shows as a river.</summary>
    public double RiverThreshold { get; init; } = 40;

    /// <summary>Drainage above which a river is too deep to ford and needs a bridge.</summary>
    public double FordLimit { get; init; } = 160;

    public int Cities { get; init; } = 2;

    public int Towns { get; init; } = 5;

    public int Villages { get; init; } = 14;

    public int Hamlets { get; init; } = 20;

    /// <summary>Syllables for place names: one start and one end, sometimes a middle.</summary>
    public IReadOnlyList<string> NameStarts { get; init; } =
        ["Ash", "Brack", "Cald", "Dun", "Elm", "Fen", "Gar", "Holl", "Ivy", "Kel", "Lang", "Mor", "Nor", "Oak", "Pen", "Rook", "Sel", "Thorn", "Ul", "Wend", "Wick", "Yarrow"];

    public IReadOnlyList<string> NameMiddles { get; init; } = ["en", "ing", "er", "le"];

    public IReadOnlyList<string> NameEnds { get; init; } =
        ["ford", "bridge", "by", "ton", "wick", "stead", "mouth", "ham", "thorpe", "dale", "combe", "hithe", "barrow", "mere"];

    /// <summary>Authored set pieces placed where the geography suits them.</summary>
    public IReadOnlyList<SetPieceRule> SetPieces { get; init; } = [];

    /// <summary>
    /// Game minutes to walk one plan cell along a road by day. Rough ground, hills and the dark take
    /// longer. The default makes neighbouring villages a few hours apart and the island days across.
    /// </summary>
    public double MinutesPerCell { get; init; } = 20;
}

/// <summary>
/// Something that can happen on an overland journey: a passing shower, a carter, a fallen tree, or
/// wolves after dark. Most are only told; some cost time, and some stop the journey.
/// </summary>
public sealed record TravelEventDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Text { get; init; }

    /// <summary>Chance per hour of travel, 0 to 1. Tripled at night.</summary>
    public double Chance { get; init; } = 0.1;

    /// <summary>coast, grassland, forest, heath, moor, marsh, hills or mountains; anywhere if empty.</summary>
    public IReadOnlyList<string> Biomes { get; init; } = [];

    /// <summary>Only on a road (true), only off one (false), or either.</summary>
    public bool? Road { get; init; }

    /// <summary>Only at night (true), only by day (false), or either.</summary>
    public bool? Night { get; init; }

    /// <summary>Weather ids it needs; any weather if empty.</summary>
    public IReadOnlyList<Id> Weather { get; init; } = [];

    /// <summary>Minutes it costs: sheltering from a downpour, going round a fallen tree.</summary>
    public double Delay { get; init; }

    /// <summary>Stops the journey where it happens; you can carry on afterwards.</summary>
    public bool Stop { get; init; }

    /// <summary>A creature that turns up. The journey stops.</summary>
    public Id Creature { get; init; }
}

/// <summary>Where a set piece may go: a biome, something it must be near, and how far from people.</summary>
public sealed record SetPieceRule
{
    /// <summary>The authored place this becomes.</summary>
    public required Id Place { get; init; }

    /// <summary>coast, grassland, forest, heath, moor, marsh, hills or mountains; any if empty.</summary>
    public IReadOnlyList<string> Biomes { get; init; } = [];

    /// <summary>river, coast, road, lake or settlement, if it must be beside one.</summary>
    public string? Near { get; init; }

    /// <summary>The least distance in plan cells from any settlement.</summary>
    public int Remote { get; init; }

    /// <summary>Prefer high ground (a tower, a cairn) or low (a ford shrine).</summary>
    public bool High { get; init; }
}

/// <summary>
/// A paid service between settlements on an island: a carrier's cart to the next village, a stage
/// coach between towns and cities. Departures, fares and pace are data; routes follow the roads.
/// </summary>
public sealed record TransportDefinition : IDefinition
{
    public required Id Id { get; init; }

    /// <summary>"the carrier's cart".</summary>
    public required string Name { get; init; }

    /// <summary>Words the player may call it by.</summary>
    public IReadOnlyList<string> Nouns { get; init; } = [];

    /// <summary>Settlement kinds it stops at: hamlet, village, town, city.</summary>
    public IReadOnlyList<string> Serves { get; init; } = ["village", "town", "city"];

    /// <summary>Only to the next stop along each road (a carrier), or anywhere it serves (a coach).</summary>
    public bool NextStopOnly { get; init; }

    /// <summary>Fare in the smallest coin for each plan cell of road.</summary>
    public double Fare { get; init; } = 1;

    /// <summary>Journey time against walking the same road by day: 0.5 is twice as fast.</summary>
    public double Pace { get; init; } = 1;

    /// <summary>Hours of the day it leaves.</summary>
    public IReadOnlyList<int> Departs { get; init; } = [8];

    /// <summary>Who you might share the ride with, for rumours on the way.</summary>
    public IReadOnlyList<string> Passengers { get; init; } = [];

    /// <summary>What fellow passengers say. {town} is a settlement they name, which you then know of.</summary>
    public IReadOnlyList<string> Rumours { get; init; } = [];
}
