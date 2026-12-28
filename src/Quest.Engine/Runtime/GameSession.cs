using System.Globalization;
using Calendar = Quest.Engine.Time.Calendar;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Packs;
using Quest.Engine.Parsing;
using Quest.Engine.Skills;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Time;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>A status line for front ends.</summary>
public sealed record GameStatus(string Place, string Time, int Score, int MaxScore, int Turns);

/// <summary>How to start a game.</summary>
public sealed record GameOptions
{
    /// <summary>Every installed pack; the story's dependencies are found among them.</summary>
    public required IReadOnlyList<IPackSource> Packs { get; init; }

    /// <summary>The story pack to play.</summary>
    public required string Story { get; init; }

    public int Seed { get; init; } = 1;

    /// <summary>Where saves go. Null disables saving.</summary>
    public string? SaveDirectory { get; init; }

    /// <summary>The survival preset (peaceful, realistic, brutal...), or null for the story's default.</summary>
    public string? Survival { get; init; }

    /// <summary>The optional AI dialogue plug-in's endpoint, or null for templates only.</summary>
    public AiDialogueSettings? AiDialogue { get; init; }

    /// <summary>Play the story's world as a sandbox, without its main quest.</summary>
    public bool NoMainQuest { get; init; }

    /// <summary>The combat rules (dice-roll, hit-parry-avoid), or null for the story's choice.</summary>
    public string? Combat { get; init; }
}

/// <summary>
/// A running game: the engine's facade for every front end. Feed it lines with
/// <see cref="Submit"/>; it parses, acts through the handler registry, advances time, runs the world's
/// systems and narrates what changed.
/// </summary>
public sealed class GameSession
{
    public static readonly Id WeatherFact = Id.Of("base", "weather");
    public static readonly Id VisitedFact = Id.Of("base", "visited");
    public static readonly Id ScoreFact = Id.Of("base", "score");
    public static readonly Id TurnsFact = Id.Of("base", "turns");
    public static readonly Id SurvivalFact = Id.Of("base", "survival");

    /// <summary>The combat rules chosen at the start, when the player chose other than the story's; kept in the save.</summary>
    public static readonly Id CombatFact = Id.Of("base", "combat");

    /// <summary>Set when the game was started without the main quest; kept in the save.</summary>
    public static readonly Id NoMainQuestFact = Id.Of("base", "no-main-quest");

    private readonly HashSet<BlockPos> _dirty = [];
    private readonly Dictionary<string, (int Version, IReadOnlyList<Feature> Features)> _features = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _baselineFeatures = new(StringComparer.Ordinal);
    private readonly InputNormaliser _normaliser;
    private readonly CommandParser _parser;
    private readonly Queue<string> _recent = new();
    private readonly List<SkillImproved> _progress = [];
    private int _earnedSeen;
    private PendingQuestion? _pending;
    private IReadOnlyList<TalkOption>? _menu;
    private string? _lastLine;
    private readonly string? _survivalChoice;
    private readonly bool _noMainQuest;
    private readonly string? _combatChoice;

    public GameSession(GameContent content, int seed = 1, string? saveDirectory = null, string? survival = null, bool noMainQuest = false, string? combat = null)
    {
        _combatChoice = combat;
        Content = content;
        _survivalChoice = survival;
        _noMainQuest = noMainQuest;
        Seed = seed;
        SaveDirectory = saveDirectory;
        Random = new Random(seed);
        Handlers = new HandlerRegistry();
        foreach (var module in BuiltIns.Modules)
        {
            module.Register(Handlers);
        }

        Events = new EventBus();
        var calendar = content.Setting("calendar") is { } cal ? content.Calendars.GetValueOrDefault(Id.Qualify(cal, "base")) : content.Calendars.Values.FirstOrDefault();
        Calendar = new Calendar(calendar ?? Calendar.Default, int.TryParse(content.Setting("calendar-start"), out var first) ? first : null);
        var seasonal = calendar is not null;
        var daylight = new DaylightSettings(
            Number("sunrise", 6),
            Number("sunset", 19))
        {
            Seasonal = seasonal ? t => (Calendar.Sunrise(t), Calendar.Sunset(t)) : null,
        };
        Clock = new GameClock(Events, ParseStartTime(content.Setting("start-time")), daylight);

        Layout = content.Setting("island") is not null
            ? new IslandGenerator(new IslandPlan(IslandPlan.Choose(content), seed), seed)
            : new RegionGenerator(
                (content.Setting("region") is { } r ? content.Get<RegionDefinition>(Id.Parse(r)) : content.Regions.Values.FirstOrDefault())
                    ?? new RegionDefinition { Id = Id.Of("base", "nowhere"), Name = "nowhere", Width = 32, Depth = 32 },
                seed);
        Blocks = new VoxelWorld(new MaterialPalette(content.Materials.Values), Layout);
        World = new WorldState(Events, Clock) { Blocks = Blocks };
        Ledger = new Ledger.Ledger(World, new StatCatalogue(content.Stats.Values));
        Stats = new StatService(World, Ledger.Stats, Handlers);
        Skills = new SkillService(Ledger, Stats, content.Skills);
        Perks = new PerkService(Ledger, Skills, Stats);
        Areas = [.. content.Places.Values.Where(p => p.Bounds is not null).Select(ToArea), .. Layout.Areas.Select(Authored)];
        Places = new PlaceGraph(Blocks, Areas, Layout.Streamed ? WindowAround(Layout.Start) : null);
        Recogniser = new FeatureRecogniser(Blocks);
        Visibility = new Visibility(Blocks);
        Lexicon = Lexicon.From(content);
        _normaliser = new InputNormaliser(Lexicon);
        _parser = new CommandParser(Lexicon);
        Resolver = new ReferenceResolver(new ParserContext());
        Items = new ItemService(this);
        Doors = new DoorService(this);
        Equipment = new Equipment(this);
        Stealth = new Stealth(this);
        Knowledge = new Knowledge(this);
        Magic = new Magic(this);
        People = new PeopleService(this);
        Conversation = new Conversation(this);
        Gossip = new Gossip(this);
        Factions = new Factions(this);
        Radiant = new Radiant(this);
        Talk = new TalkMenu(this);
        Ai = new AiDialogue(this);
        Market = new Market(this);
        Scope = new ScopeBuilder(this);
        Light = new LightModel(this);
        Weather = new WeatherService(this);
        Overland = new Overland(this);
        Maps = new Mapping.Cartographer(this);
        Pictures = new Pictures.Illustrator(this);
        Purse = new Purse(this);
        Transport = new Transport(this);
        Chips = new Chips(this);
        Describer = new Describer(this);
        Debug = new DebugCommands(this);
        Feedback = new Feedback(this);
        Events.Subscribe<BlocksChanged>(e => _dirty.UnionWith(e.Positions));

        Lexicon.Learn(content.Items.Values.SelectMany(i => i.Nouns.Concat(i.Adjectives).Append(i.Name)));
        Lexicon.Learn(content.Places.Values.SelectMany(p => p.Nouns.Append(p.Name)));
        Lexicon.Learn(Layout.Areas.SelectMany(a => a.Nouns.Append(a.Name)));
        Lexicon.Learn(content.Transport.Values.SelectMany(t => t.Nouns.Concat(t.Name.Split(' '))));
        Lexicon.Learn(content.Recipes.Values.Select(r => r.Id.Name));
        Lexicon.Learn(FeatureWords);
        Lexicon.Learn(Market.CreditWords);
        Lexicon.Learn(content.Factions.Values.SelectMany(f => f.Nouns.Concat(f.Name.Split(' ')).Append(f.Member)));
        Lexicon.Learn(content.Faiths.Values.SelectMany(f => f.Nouns.Concat(f.Name.Split(' ')).Append(f.Follower)));

        Player = SetUp();
        Events.Subscribe<SkillImproved>(Improved);
        Rename();
        foreach (var place in Places.Places)
        {
            _baselineFeatures[place.Key] = [.. FeaturesOf(place).Select(f => f.Key)];
        }

        Ledger.Commit();
    }

    public static GameSession Start(GameOptions options)
    {
        var game = new GameSession(PackLoader.Load(options.Packs, options.Story), options.Seed, options.SaveDirectory, options.Survival, options.NoMainQuest, options.Combat);
        if (options.AiDialogue is { } ai)
        {
            game.Ai.Provider = new OpenAiCompatibleProvider(ai);
            game.Ai.Timeout = ai.Timeout;
        }

        return game;
    }

    /// <summary>Whether the story's quests are in play; false in a sandbox game started without them.</summary>
    public bool MainQuest => !World.HasFact(new FactKey(NoMainQuestFact, EntityId.None));

    /// <summary>The survival preset in play, chosen at the start and kept in the save.</summary>
    public SurvivalDefinition? Survival =>
        World.Fact(new FactKey(SurvivalFact, EntityId.None)) is { } id && Id.TryParse(id, out var key)
            ? Content.Survival.GetValueOrDefault(key)
            : null;

    public GameContent Content { get; }

    public int Seed { get; }

    public string? SaveDirectory { get; }

    public Random Random { get; }

    public HandlerRegistry Handlers { get; }

    public EventBus Events { get; }

    public GameClock Clock { get; }

    /// <summary>The story's calendar: dates, seasons, day length and the year's temperatures.</summary>
    public Calendar Calendar { get; }

    /// <summary>The generated world: an authored region, or a whole island streamed round the player.</summary>
    public IWorldLayout Layout { get; }

    /// <summary>Journeys, landmarks and signposts across a generated island.</summary>
    public Overland Overland { get; }

    /// <summary>What the player has seen, drawn up as a map.</summary>
    public Mapping.Cartographer Maps { get; }

    /// <summary>Location pictures: what each place looks like, and whether to show them.</summary>
    public Pictures.Illustrator Pictures { get; }

    /// <summary>Coins as money: totals, paying with change, and saying sums.</summary>
    public Purse Purse { get; }

    /// <summary>Carts and coaches between settlements on an island.</summary>
    public Transport Transport { get; }

    /// <summary>Touch-screen chips built from the verbs, exits and things in scope.</summary>
    public Chips Chips { get; }

    /// <summary>
    /// The most chunks to hold in memory before far, unchanged ones are dropped (they regenerate on
    /// demand). Front ends on small devices set it lower.
    /// </summary>
    public int ChunkBudget { get; set; } = 6000;

    /// <summary>Blocks from the player to the edge of the place-graph window in a streamed world.</summary>
    public int StreamRadius { get; set; } = 80;

    /// <summary>Background generation of the chunks just beyond the window; done when nothing is pending.</summary>
    public Task Streaming { get; private set; } = Task.CompletedTask;

    public VoxelWorld Blocks { get; }

    public WorldState World { get; }

    public Ledger.Ledger Ledger { get; }

    public StatService Stats { get; }

    public SkillService Skills { get; }

    /// <summary>Perks along the skill trees: chosen by the player, earned by everyone else.</summary>
    public PerkService Perks { get; }

    public IReadOnlyList<AreaDefinition> Areas { get; }

    public PlaceGraph Places { get; }

    public FeatureRecogniser Recogniser { get; }

    public Visibility Visibility { get; }

    public Lexicon Lexicon { get; }

    public ReferenceResolver Resolver { get; }

    public ItemService Items { get; }

    public DoorService Doors { get; }

    /// <summary>What people wear and wield, armour, and what worn things give their wearer.</summary>
    public Equipment Equipment { get; }

    /// <summary>Sneaking, ownership, crime and the bounty on the player's head.</summary>
    public Stealth Stealth { get; }

    /// <summary>Knowledge dealt out per seed: plants' virtues and the words of magic, and what the player believes.</summary>
    public Knowledge Knowledge { get; }

    /// <summary>Natural magic: spells spoken in the seeded language, each with its equal reaction.</summary>
    public Magic Magic { get; }

    public PeopleService People { get; }

    public Conversation Conversation { get; }

    /// <summary>News and rumours: what NPCs have seen the player do, and how it spreads.</summary>
    public Gossip Gossip { get; }

    public Factions Factions { get; }

    public Radiant Radiant { get; }

    /// <summary>"Talk to X": the generated menu of things to say.</summary>
    public TalkMenu Talk { get; }

    /// <summary>The optional AI dialogue plug-in; off unless a front end gives it a provider.</summary>
    public AiDialogue Ai { get; }

    /// <summary>Shops, prices and debts.</summary>
    public Market Market { get; }

    public ScopeBuilder Scope { get; }

    public LightModel Light { get; }

    public WeatherService Weather { get; }

    public Describer Describer { get; }

    /// <summary>Slash commands for testing and bug reports: /dump, /goto, /craft, /snapshot, /undo.</summary>
    public DebugCommands Debug { get; }

    /// <summary>A playtester's notes, kept in a file on their own device.</summary>
    public Feedback Feedback { get; }

    /// <summary>Turns the slash commands on. Front ends set it from a --debug switch.</summary>
    public bool DebugMode { get; set; }

    /// <summary>The last few lines the player typed, oldest first, for bug reports.</summary>
    public IReadOnlyCollection<string> RecentInput => _recent;

    public Entity Player { get; private set; }

    /// <summary>The story is over (the player died or won); only meta commands work.</summary>
    public bool Over { get; internal set; }

    /// <summary>Verbs whose handler isn't registered, so packs can be checked.</summary>
    public IReadOnlyList<Id> MissingVerbHandlers =>
        [.. Content.Verbs.Values.Select(HandlerName).Where(h => h != AgainVerb && !Handlers.Contains<IVerbHandler>(h))];

    /// <summary>"again" is the session's own: it replays the last line rather than acting.</summary>
    internal static readonly Id AgainVerb = Id.Of("base", "again");

    /// <summary>The story pack's id, which a save must match.</summary>
    public string StoryId => Content.Packs[^1].Id;

    public string Title => Content.Setting("title") ?? Content.Packs[^1].Name;

    public int Turns => int.TryParse(World.Fact(new FactKey(TurnsFact, Player.Id)), CultureInfo.InvariantCulture, out var t) ? t : 0;

    public int Score => int.TryParse(World.Fact(new FactKey(ScoreFact, Player.Id)), CultureInfo.InvariantCulture, out var s) ? s : 0;

    /// <summary>The <c>max-score</c> setting, or else every quest stage's points added up.</summary>
    public int MaxScore => (int)Number("max-score", Content.Quests.Values.Sum(q => q.Stages.Sum(s => s.Points)));

    public Place? CurrentPlace => PlaceOf(Player);

    /// <summary>What a status bar shows: where you are, when it is, and the score.</summary>
    public GameStatus Status => new(
        Light.CanSee(Player) ? Text.Title(CurrentPlace?.Name ?? "Nowhere") : "Darkness",
        Clock.Now.ToString(),
        Score,
        MaxScore,
        Turns);

    /// <summary>The opening: title, introduction and the first description.</summary>
    public GameOutput Begin()
    {
        var output = new GameOutput();
        output.Add(OutputKind.Title, Title);
        output.Add(OutputKind.Prose, Content.Setting("intro") ?? string.Empty);
        if (!MainQuest && Content.Quests.Count > 0)
        {
            output.Add(OutputKind.Notice, "(You're playing without the main quest: the world is yours to wander.)");
        }

        Describer.Describe(Player, output, full: true);
        MarkVisited();
        QuestSystem.Advance(this, output);
        Ledger.Commit();
        return output;
    }

    /// <summary>Plays one line of input: one or more commands.</summary>
    public GameOutput Submit(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        line = line.Trim();
        var output = new GameOutput();
        if (!Feedback.Take(line, output))
        {
            output = Respond(line);
            Feedback.Remember(line, output.Text);
        }

        return output;
    }

    private GameOutput Respond(string line)
    {
        var output = new GameOutput();
        if (line.Length == 0)
        {
            output.Error("I beg your pardon?");
            return output;
        }

        if (line[0] == '/')
        {
            if (DebugMode)
            {
                Debug.Run(line, output);
            }
            else
            {
                output.Error("I beg your pardon?");
            }

            return output;
        }

        _recent.Enqueue(line);
        while (_recent.Count > 20)
        {
            _recent.Dequeue();
        }

        if (_menu is { } menu && int.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out var choice))
        {
            _menu = null;
            if (choice < 1 || choice > menu.Count)
            {
                output.Error($"Choose a number from 1 to {menu.Count.ToString(CultureInfo.InvariantCulture)}.");
                _menu = menu;
                return output;
            }

            if (menu[choice - 1].Command is not { } command)
            {
                output.Notice("Say what you want: SAY something (\"say how's the harvest?\"), ASK them ABOUT something, or GIVE them something.");
                return output;
            }

            return Respond(command);
        }

        _menu = null;
        if (_pending is { } pending && TryAnswer(pending, line, output))
        {
            return output;
        }

        _pending = null;
        var commands = _normaliser.Split(line);
        if (commands.Count == 0)
        {
            output.Error("I beg your pardon?");
            return output;
        }

        foreach (var tokens in commands)
        {
            var parsed = _parser.Parse(tokens);
            if (parsed.Frame is not { } frame)
            {
                output.Error(parsed.Error!);
                break;
            }

            if (frame.Verb == Id.Of("base", "again"))
            {
                if (_lastLine is null)
                {
                    output.Error("There is nothing to do again.");
                    break;
                }

                var again = Respond(_lastLine);
                foreach (var block in again.Blocks)
                {
                    output.Add(block.Kind, block.Text);
                }

                return output;
            }

            Execute(frame, output);
            if (output.HasErrors || output.Quit)
            {
                break;
            }
        }

        _lastLine = line;
        return output;
    }

    /// <summary>The place an entity is in, by its position or what is carrying it.</summary>
    public Place? PlaceOf(Entity entity)
    {
        var e = entity;
        while (!e.Location.IsNone && World.Find(e.Location) is { } holder)
        {
            e = holder;
        }

        return e.Position is { } p ? PlaceOf(p) : null;
    }

    public Place? PlaceOf(BlockPos position) => Places.PlaceAt(position) ?? Places.NearestPlace(position);

    /// <summary>People and creatures standing in a place.</summary>
    public IEnumerable<Entity> BeingsIn(Place place) =>
        World.Entities
            .Where(e => e.Kind is EntityKind.Npc or EntityKind.Creature or EntityKind.Player && e.Location.IsNone && e.Position is { } p && PlaceOf(p) == place)
            .OrderBy(e => e.Id.Value);

    /// <summary>Recognised features of a place, cached until the place graph changes.</summary>
    public IReadOnlyList<Feature> FeaturesOf(Place place)
    {
        if (_features.TryGetValue(place.Key, out var cached) && cached.Version == Places.Version)
        {
            return cached.Features;
        }

        var features = Recogniser.Recognise(place);
        _features[place.Key] = (Places.Version, features);
        return features;
    }

    /// <summary>Features of a place that weren't there when the world was made: things the player changed.</summary>
    public IEnumerable<Feature> NewFeaturesOf(Place place)
    {
        if (Layout.Streamed && !_baselineFeatures.ContainsKey(place.Key) &&
            !place.Cells.Select(c => c.Chunk).Distinct().Any(c => Blocks.IsLoaded(c) && Blocks.ChunkAt(c).Modified))
        {
            // First seen after the world was made, as the player travelled: what is there is how it
            // was made, since nobody has changed its blocks.
            _baselineFeatures[place.Key] = [.. FeaturesOf(place).Select(f => f.Key)];
        }

        return FeaturesOf(place).Where(f => !_baselineFeatures.TryGetValue(place.Key, out var baseline) || !baseline.Contains(f.Key));
    }

    public IReadOnlyList<Place> VisiblePlaces(Entity actor)
    {
        var place = PlaceOf(actor);
        if (place is null || actor.Position is not { } eye)
        {
            return [];
        }

        return Visibility.VisiblePlaces(Places, place, eye, Light.SightRange(actor), Doors.IsClosed);
    }

    public bool HasVisited(Place place) => World.HasFact(new FactKey(VisitedFact, Player.Id, PlaceEntity(place, create: false)?.Id ?? default));

    /// <summary>The entity standing for a place, so facts (visited, known) can refer to it.</summary>
    public Entity? PlaceEntity(Place place, bool create = true)
    {
        var existing = World.Entities.FirstOrDefault(e => e.Kind == EntityKind.Place && e.Property(Props.PlaceKey) == place.Key);
        if (existing is not null || !create)
        {
            return existing;
        }

        var entity = Ledger.Spawn(EntityKind.Place, place.Name, EntityId.None, Cause.Of("a place is remembered"));
        Ledger.SetProperty(entity.Id, Props.PlaceKey, place.Key, Cause.Of("a place is remembered"));
        return entity;
    }

    public void AddScore(int points, GameOutput output, string? why = null)
    {
        Ledger.SetFact(new FactKey(ScoreFact, Player.Id), (Score + points).ToString(CultureInfo.InvariantCulture), Cause.Of(why ?? "score"));
        output.Add(OutputKind.Score, $"[Your score has gone up by {points} point{(points == 1 ? string.Empty : "s")}.]");
    }

    internal void SetPending(PendingQuestion pending) => _pending = pending;

    /// <summary>Waits for the player to choose from a talk menu by number.</summary>
    internal void SetMenu(IReadOnlyList<TalkOption> menu) => _menu = menu;

    /// <summary>Where a suspended game waits: one file per story, apart from the player's own saves.</summary>
    public string? SuspendPath => SaveDirectory is null ? null : Path.Combine(SaveDirectory, "suspended" + SaveGame.Extension);

    /// <summary>
    /// Saves the game as it stands because the app is going away (a phone pausing it), whatever the
    /// pack's save policy: this isn't a save the player can come back to twice, as <see cref="Resume"/>
    /// deletes it. Returns false when there's nowhere to put it or nothing worth keeping.
    /// </summary>
    public bool Suspend()
    {
        if (SuspendPath is not { } path || Over)
        {
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        SaveGame.Write(this, path);
        return true;
    }

    /// <summary>Picks up a suspended game, if there is one, and deletes it. Null when there was none to resume.</summary>
    public GameOutput? Resume()
    {
        if (SuspendPath is not { } path || !File.Exists(path))
        {
            return null;
        }

        try
        {
            return Open(path);
        }
        catch (SaveGameException)
        {
            // A suspended game from an older version, or cut short: start afresh rather than fail.
            return null;
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// Opens the player's place in a save of this story and seed (see <see cref="SaveGame.Inspect"/>).
    /// Throws <see cref="SaveGameException"/> if it can't be read, after which this session is no longer fit to play.
    /// </summary>
    public GameOutput Open(string path)
    {
        var output = new GameOutput();
        SaveGame.Read(this, path);
        output.Add(OutputKind.Title, Title);
        output.Add(OutputKind.Notice, "You pick up where you left off.");
        Describer.Describe(Player, output, full: true);
        return output;
    }

    /// <summary>Called once a saved game has replaced the world's state.</summary>
    internal void Restored(EntityId player, bool over)
    {
        Player = World[player];
        Over = over;
        Places.Reset();
        Follow(force: true);
        People.Relearn();
        Rename(force: true);
        _dirty.Clear();
        _features.Clear();
        _pending = null;
        _menu = null;
        _lastLine = null;
    }

    /// <summary>Updates the place graph for blocks changed since the last call.</summary>
    internal void Settle()
    {
        if (_dirty.Count > 0)
        {
            Places.Update([.. _dirty]);
            _dirty.Clear();
        }

        Follow();
        Rename();
    }

    /// <summary>A name the player gave a place, kept on a marker where they stood when they named it.</summary>
    public static readonly Id GivenName = Id.Of("base", "given-name");

    private int _namedVersion = -1;

    /// <summary>
    /// Names places the graph only knows by kind: a room recognised as a building becomes "a cottage"
    /// or "a barn", and a place the player named takes that name. Redone when the graph changes.
    /// </summary>
    internal void Rename(bool force = false)
    {
        if (_namedVersion == Places.Version && !force)
        {
            return;
        }

        _namedVersion = Places.Version;
        foreach (var place in Places.Places.Where(p => p.Area is null && p.Kind == PlaceKind.Room && p.Cells.Count > 0))
        {
            if (FeaturesOf(place).FirstOrDefault(f => f.Kind == FeatureKinds.Building || f.Kind == FeatureKinds.Tower) is { } building)
            {
                place.Name = building.Name;
            }
        }

        foreach (var marker in World.Entities.Where(e => e.Kind == EntityKind.Place && e.Position is not null && e.Property(GivenName) is not null))
        {
            if (Places.PlaceAt(marker.Position!.Value) is { Area: null } place)
            {
                place.Name = marker.Property(GivenName)!;
            }
        }
    }

    /// <summary>Gives the place a name of the player's choosing. False if it already has an authored one.</summary>
    public bool NamePlace(Place place, BlockPos where, string name, Cause cause)
    {
        if (place.Area is not null)
        {
            return false;
        }

        MarkPlace(where, name, cause);
        Rename(force: true);
        return true;
    }

    /// <summary>Leaves a marker that names whatever unauthored place it is in, from the next <see cref="Rename"/>.</summary>
    internal Entity MarkPlace(BlockPos where, string name, Cause cause)
    {
        var marker = Ledger.Spawn(EntityKind.Place, name, EntityId.None, cause);
        Ledger.SetPosition(marker.Id, where, cause);
        Ledger.SetProperty(marker.Id, GivenName, name, cause);
        _namedVersion = -1;
        return marker;
    }

    /// <summary>
    /// In a streamed world, moves the place graph's window with the player once they near its edge,
    /// starts generating the chunks beyond it in the background, and drops far chunks when over budget.
    /// </summary>
    internal void Follow(bool force = false)
    {
        if (!Layout.Streamed || Player?.Position is not { } at)
        {
            return;
        }

        var window = Places.Window;
        var margin = StreamRadius / 2;
        var inside = at.X - window.Min.X >= margin && window.Max.X - at.X >= margin &&
                     at.Y - window.Min.Y >= margin && window.Max.Y - at.Y >= margin &&
                     at.Z - window.Min.Z >= 4 && window.Max.Z - at.Z >= 8;
        if (inside && !force)
        {
            return;
        }

        Places.Recentre(WindowAround(at));
        _features.Clear();
        var ahead = Places.Window;
        var ring = new BlockBounds(ahead.Min.Offset(-margin, -margin, 0), ahead.Max.Offset(margin, margin, 0));
        if (Blocks.LoadedCount > ChunkBudget)
        {
            var keep = ring.Chunks().ToHashSet();
            Blocks.Unload(keep.Contains);
        }

        var have = ahead.Chunks().ToHashSet();
        Streaming = Blocks.Prefetch(ring.Chunks().Where(c => !have.Contains(c)));
    }

    private BlockBounds WindowAround(BlockPos at)
    {
        var r = StreamRadius;
        var (low, high) = Layout.GroundRange(at.X - r, at.Y - r, at.X + r, at.Y + r);
        return new BlockBounds(
            new BlockPos(at.X - r, at.Y - r, Math.Min(low, at.Z) - 4),
            new BlockPos(at.X + r, at.Y + r, Math.Max(high, at.Z) + 12));
    }

    internal void MarkVisited()
    {
        if (CurrentPlace is { } place && PlaceEntity(place) is { } entity)
        {
            Ledger.SetFact(new FactKey(VisitedFact, Player.Id, entity.Id), "true", Cause.Of($"you reach {place.Name}"));
        }

        // In a town you remember it, and where its signpost says the roads go.
        if (Overland.Active && Player.Position is { } at && Overland.SettlementAt(at) is { } town)
        {
            Overland.Learn(Player, Overland.Signposted(town).Append(town), Cause.Of($"you reach {town.Name}"));
        }

        if (Overland.Active && Player.Position is { } here)
        {
            Overland.LearnSites(Player, Overland.SettlementAt(here), CurrentPlace, Cause.Of("you hear of it"));
            Maps.Explore(here, Mapping.Cartographer.SightCells, Cause.Of("you look about you"));
        }

        Arrive();
    }

    /// <summary>
    /// Makes the people of the settlement the player has come to and the wildlife of the place, if
    /// they haven't been made yet, so they are there by the time it is described.
    /// </summary>
    internal void Arrive()
    {
        if (Player?.Position is not { } at)
        {
            return;
        }

        if (Overland.Active && Overland.SettlementAt(at) is { } town)
        {
            People.Populate(town, Cause.Of($"the folk of {town.Name}"));
        }

        Rename();

        if (CurrentPlace is { } here)
        {
            Furnish(here);
            People.Stock(here, Cause.Of($"the wildlife of {here.Name}"));
        }
    }

    /// <summary>
    /// On an island, puts an authored place's things and creatures in it when the player first comes
    /// there: until then it is beyond the part of the world the game holds.
    /// </summary>
    private void Furnish(Place place)
    {
        if (!Layout.Streamed || place.Area is not { } area || !Content.Places.TryGetValue(area.Id, out var definition) || place.Cells.Count == 0)
        {
            return;
        }

        var done = new FactKey(Id.Of("base", "furnished"), EntityId.None, PlaceEntity(place)?.Id ?? EntityId.None);
        if (done.Other == EntityId.None || World.HasFact(done))
        {
            return;
        }

        var cause = Cause.Of($"what is in {place.Name}");
        Ledger.SetFact(done, "true", cause);
        var cells = place.Cells.OrderBy(c => c.Y).ThenBy(c => c.X).ThenBy(c => c.Z).ToList();
        var dice = PeopleService.Seeded(Seed, $"place:{definition.Id}");
        foreach (var item in definition.Items)
        {
            Items.Spawn(item, cause, position: cells[dice.Next(cells.Count)]);
        }

        foreach (var creature in Content.Creatures.Values.Where(c => c.Places.Contains(definition.Id)).OrderBy(c => c.Id))
        {
            People.SpawnCreature(creature.Id, place.Anchor, cause);
        }
    }

    internal static Id HandlerName(VerbDefinition verb) => Id.Qualify(verb.Handler ?? verb.Id.Name, "base");

    internal void Execute(CommandFrame frame, GameOutput output)
    {
        if (!Content.Verbs.TryGetValue(frame.Verb, out var verb))
        {
            output.Error("I don't know how to do that.");
            return;
        }

        if (!Handlers.TryResolve<IVerbHandler>(HandlerName(verb), out var handler))
        {
            output.Error("That isn't something you can do in this story.");
            return;
        }

        if (Over && !verb.Meta)
        {
            output.Error("The story is over. You can UNDO, RESTORE a saved game or QUIT.");
            return;
        }

        if (verb.Meta)
        {
            handler.Execute(new ActionContext(this, frame, Player, output));
            return;
        }

        Ledger.BeginTurn();
        var before = Describer.Perceive(Player);
        var context = new ActionContext(this, frame, Player, output);
        handler.Execute(context);
        Settle();
        if (context.Failed)
        {
            FlushProgress(output);
            return;
        }

        if (verb.Sound is { Length: > 0 } sound)
        {
            output.Sound(sound);
        }

        // Narrate what the action changed (a new place, light) before the world answers it.
        Describer.ReportChanges(before, Player, output, context.Described);
        MarkVisited();
        before = Describer.Perceive(Player);

        var elapsed = context.Elapsed ?? Clock.Timing.ActionCost(Clock.Tier);
        Ledger.Advance(elapsed, Cause.Of(frame.Text));
        Ledger.SetFact(new FactKey(TurnsFact, Player.Id), (Turns + 1).ToString(CultureInfo.InvariantCulture), Cause.Of("a turn passes"));
        foreach (var name in Handlers.NamesOf<ITurnSystem>())
        {
            Handlers.Resolve<ITurnSystem>(name).AfterAction(this, output, elapsed);
            Settle();
        }

        if (Turns % 50 == 0)
        {
            Ledger.Compact();
        }

        Describer.ReportChanges(before, Player, output, alreadyDescribed: false);
        MarkVisited();
        FlushProgress(output);
    }

    /// <summary>Notes a skill the player has improved, to tell them once the action is told.</summary>
    private void Improved(SkillImproved e)
    {
        if (e.Entity == Player.Id)
        {
            _progress.Add(e);
        }
    }

    /// <summary>Tells the player which skills improved this turn, and when a perk is theirs to choose.</summary>
    private void FlushProgress(GameOutput output)
    {
        if (_progress.Count == 0)
        {
            return;
        }

        var unspent = Perks.Unspent(Player.Id);
        var earned = Perks.Earned(Player.Id);
        foreach (var improved in _progress.GroupBy(p => p.Skill).Select(g => g.Last()))
        {
            var name = Content.Skills.GetValueOrDefault(improved.Skill)?.Name ?? improved.Skill.Name;
            output.Notice($"[Your {name} has improved to {improved.Level.ToString(CultureInfo.InvariantCulture)}.]");
        }

        if (unspent > 0 && earned > _earnedSeen)
        {
            output.Notice(unspent == 1
                ? "[You have earned a perk. Type PERKS to choose one.]"
                : $"[You have {unspent.ToString(CultureInfo.InvariantCulture)} perks to choose. Type PERKS.]");
        }

        _earnedSeen = earned;
        _progress.Clear();
    }

    private bool TryAnswer(PendingQuestion pending, string line, GameOutput output)
    {
        var tokens = InputNormaliser.Tokenise(line).Where(t => t is not ("," or ".")).ToList();
        if (tokens.Count == 0 || Lexicon.IsVerbStart(tokens, 0))
        {
            return false;
        }

        _pending = null;
        var refined = ReferenceResolver.Refine(pending.Item, tokens, Lexicon);
        var phrase = pending.Phrase with { Items = [.. pending.Phrase.Items.Select(i => i == pending.Item ? refined : i)] };
        var frame = pending.Frame.DirectObject == pending.Phrase
            ? pending.Frame with { DirectObject = phrase }
            : pending.Frame with
            {
                Prepositions = [.. pending.Frame.Prepositions.Select(p => p.Noun == pending.Phrase ? p with { Noun = phrase } : p)],
            };
        Execute(frame, output);
        _lastLine = frame.Text;
        return true;
    }

    private Entity SetUp()
    {
        var cause = Cause.Of("the story begins");
        var player = Ledger.Spawn(EntityKind.Player, "you", EntityId.None, cause);
        var start = Content.Setting("start") is { } s && Places.Find(Id.Qualify(s, Content.Packs[^1].Id).ToString()) is { } place
            ? place.Anchor
            : Layout.Start;
        Ledger.SetPosition(player.Id, start, cause);
        if (Content.Setting("purse") is { } purse)
        {
            Purse.Give(player, Purse.Parse(purse), cause);
        }
        Ledger.SetFact(new FactKey(WeatherFact, EntityId.None), Content.Setting("weather") ?? Weather.Default.Id.ToString(), cause);
        var survival = _survivalChoice ?? Content.Setting("survival") ?? "realistic";
        var preset = Id.Qualify(survival, "base");
        if (!Content.Survival.ContainsKey(preset))
        {
            throw new ArgumentException($"There is no survival preset '{survival}'. Choose from: {string.Join(", ", Content.Survival.Keys.Select(k => k.Name))}.");
        }

        Ledger.SetFact(new FactKey(SurvivalFact, EntityId.None), preset.ToString(), cause);
        if (_combatChoice is { } combat)
        {
            var rules = Id.Qualify(combat, "base");
            if (!Handlers.Contains<ICombatHandler>(rules))
            {
                throw new ArgumentException($"There are no combat rules called '{combat}'. Choose from: {string.Join(", ", Handlers.NamesOf<ICombatHandler>().Select(n => n.Name))}.");
            }

            Ledger.SetFact(new FactKey(CombatFact, EntityId.None), rules.ToString(), cause);
        }

        if (_noMainQuest)
        {
            Ledger.SetFact(new FactKey(NoMainQuestFact, EntityId.None), "true", cause);
        }

        // An island's authored places are furnished when the player comes to them.
        foreach (var definition in Content.Places.Values.Where(_ => !Layout.Streamed).OrderBy(p => p.Id))
        {
            if (Places.Find(definition.Id.ToString()) is not { } at || at.Cells.Count == 0)
            {
                continue;
            }

            var cells = at.Cells.OrderBy(c => c.Y).ThenBy(c => c.X).ThenBy(c => c.Z).ToList();
            foreach (var item in definition.Items)
            {
                Items.Spawn(item, cause, position: cells[Random.Next(cells.Count)]);
            }
        }

        Doors.Fit(Layout.Doorways, cause);
        People.Populate(cause);
        Doors.HandOutKeys(cause);
        return player;
    }

    /// <summary>A place the layout has put in the world, told in the pack's own words where it has some.</summary>
    private AreaDefinition Authored(AreaDefinition area) =>
        Content.Places.TryGetValue(area.Id, out var place)
            ? area with
            {
                Name = place.Name,
                Description = place.Description,
                Nouns = place.Nouns,
                Tags = [.. area.Tags.Concat(place.Tags)],
                Landmark = area.Landmark || place.Landmark,
                Crossing = TimeSpan.FromMinutes(place.Crossing),
            }
            : area;

    private AreaDefinition ToArea(PlaceDefinition place)
    {
        var (x0, y0, x1, y1) = RegionGenerator.ParseRect(place.Bounds!);
        return new AreaDefinition
        {
            Id = place.Id,
            Name = place.Name,
            Bounds = new BlockBounds(new BlockPos(x0, y0, Layout.Bounds.Min.Z), new BlockPos(x1, y1, Layout.Bounds.Max.Z)),
            Kind = place.Kind,
            Tier = place.Tier == "overland" ? TravelTier.Overland : TravelTier.Room,
            Crossing = TimeSpan.FromMinutes(place.Crossing),
            Description = place.Description,
            Nouns = place.Nouns,
            Tags = place.Tags,
            Landmark = place.Landmark,
            Parent = place.Parent,
        };
    }

    private double Number(string key, double fallback) =>
        Content.Setting(key) is { } text && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : fallback;

    internal static GameTime ParseStartTime(string? text)
    {
        // "day 1, 08:00" or "08:00".
        if (string.IsNullOrWhiteSpace(text))
        {
            return GameTime.At(1, 8);
        }

        var time = text.Split(',').Last().Trim().Split(':');
        var day = text.Contains(',', StringComparison.Ordinal)
            ? int.Parse(new string(text.Split(',')[0].Where(char.IsDigit).ToArray()), CultureInfo.InvariantCulture)
            : 1;
        return GameTime.At(day, int.Parse(time[0], CultureInfo.InvariantCulture), time.Length > 1 ? int.Parse(time[1], CultureInfo.InvariantCulture) : 0);
    }

    private static readonly string[] FeatureWords =
    [
        "wall", "walls", "roof", "ceiling", "floor", "ground", "tree", "trees", "trunk", "wood", "woods", "river",
        "water", "stream", "pond", "pool", "bridge", "hill", "rise", "slope", "outcrop", "structure", "heap", "here",
        "room", "cave", "tunnel", "outdoor", "thatched", "wooden", "rocky", "grassy", "tall", "stone", "door", "doorway",
    ];
}
