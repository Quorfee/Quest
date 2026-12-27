using System.Globalization;
using System.Text.RegularExpressions;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Runtime;
using Quest.Engine.Skills;
using Quest.Engine.Sounds;
using Quest.Engine.World;

namespace Quest.Engine.Packs;

/// <summary>
/// What checking a pack found. Errors stop the pack working; warnings are things that load but
/// probably aren't what the author meant.
/// </summary>
public sealed record PackReport(string Pack, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    /// <summary>What the pack holds, by kind: "3 places", "1 quest".</summary>
    public IReadOnlyList<string> Contents { get; init; } = [];

    /// <summary>Whether the pack is a story, and so was started and played for a few turns.</summary>
    public bool Played { get; init; }

    public bool Ok => Errors.Count == 0;
}

/// <summary>
/// Checks a pack more closely than loading does, for its author: handler names, settings, files,
/// quests that can't be finished, places nobody can reach. A story is also started and looked round.
/// </summary>
public static partial class PackChecker
{
    /// <summary>Settings the engine reads. Anything else in <c>settings:</c> is likely a slip.</summary>
    private static readonly string[] KnownSettings =
    [
        "calendar", "calendar-start", "combat", "ferry-fare", "front-speed", "intro", "island", "lapse", "magic-culture",
        "max-score", "purse", "region", "sandbox", "save-policy", "seeded-knowledge", "start", "start-time", "sunrise",
        "sunset", "survival", "title", "weather",
    ];

    /// <summary>Checks one of the packs available, by id, along with what it depends on.</summary>
    public static PackReport Check(IReadOnlyList<IPackSource> available, string packId)
    {
        ArgumentNullException.ThrowIfNull(available);
        GameContent content;
        try
        {
            content = PackLoader.Load(available, packId);
        }
        catch (PackLoadException e)
        {
            return new PackReport(packId, e.Errors, []);
        }

        var check = new Checking(content, packId);
        check.Settings();
        check.Handlers();
        check.Files();
        check.Quests();
        check.Unused();
        var played = check.IsStory && check.Errors.Count == 0;
        if (played)
        {
            check.Play();
        }

        return new PackReport(packId, [.. check.Errors.Distinct()], [.. check.Warnings.Distinct()])
        {
            Contents = check.Contents(),
            Played = played,
        };
    }

    [GeneratedRegex(@"\{([^{}]*)\}")]
    private static partial Regex Slot();

    private sealed class Checking(GameContent content, string packId)
    {
        private readonly PackManifest _manifest = content.Packs.Single(p => p.Id == packId);

        // The engine's own handlers, without starting a game.
        private readonly HandlerRegistry _handlers = EngineHandlers();

        public List<string> Errors { get; } = [];

        public List<string> Warnings { get; } = [];

        public bool IsStory => _manifest.Settings.ContainsKey("title");

        public List<string> Contents()
        {
            var counts = new List<string>();
            void Count<T>()
                where T : class, IDefinition
            {
                var n = Mine<T>().Count() + content.Groups<T>().Keys.Count(id => IsMine<T>(id));
                if (n > 0)
                {
                    var kind = ContentKinds.For<T>();
                    counts.Add($"{n.ToString(CultureInfo.InvariantCulture)} {(n == 1 ? kind.Singular : Plural(kind))}");
                }
            }

            Count<PlaceDefinition>();
            Count<RegionDefinition>();
            Count<IslandDefinition>();
            Count<NpcDefinition>();
            Count<CreatureDefinition>();
            Count<ItemDefinition>();
            Count<RecipeDefinition>();
            Count<QuestDefinition>();
            Count<RadiantDefinition>();
            Count<OccupationDefinition>();
            Count<CultureDefinition>();
            Count<FactionDefinition>();
            Count<FaithDefinition>();
            Count<MaterialDefinition>();
            Count<VerbDefinition>();
            Count<SkillDefinition>();
            Count<WeatherDefinition>();
            Count<TravelEventDefinition>();
            Count<PhraseDefinition>();
            return counts;
        }

        private static string Plural(ContentKind kind) => kind.Key == "radiant" ? "radiant quests" : kind.Key.Replace('-', ' ');

        public void Settings()
        {
            foreach (var key in _manifest.Settings.Keys.Where(k => !KnownSettings.Contains(k)).Order(StringComparer.Ordinal))
            {
                Warnings.Add($"pack.yaml: nothing reads the setting '{key}'.{Suggestion.For(key, KnownSettings)}");
            }

            void Handler<T>(string key)
                where T : class
            {
                if (Mine(key) is { } name && Try(key, () => Id.Qualify(name, "base")) is { } id && !_handlers.Contains<T>(id))
                {
                    Errors.Add($"pack.yaml: {key} '{name}' isn't one the engine has. Use {string.Join(", ", _handlers.NamesOf<T>().Select(n => n.Name))}.");
                }
            }

            void Defined<T>(string key, string ns)
                where T : class, IDefinition
            {
                if (Mine(key) is { } name && Try(key, () => Id.Qualify(name, ns)) is { } id && !content.Of<T>().ContainsKey(id))
                {
                    Errors.Add($"pack.yaml: {key} is '{name}', but no loaded pack defines that {ContentKinds.For<T>().Singular}.{Suggestion.For(id, content.Of<T>().Keys)}");
                }
            }

            Handler<ICombatHandler>("combat");
            Handler<ISavePolicy>("save-policy");
            Defined<SurvivalDefinition>("survival", "base");
            Defined<IslandDefinition>("island", "base");
            Defined<CalendarDefinition>("calendar", "base");

            // These two are read as whole ids, so a bare name would not be found.
            foreach (var key in new[] { "region", "weather" })
            {
                if (Mine(key) is { } name && !Id.TryParse(name, out _))
                {
                    Errors.Add($"pack.yaml: {key} is '{name}'; write it in full, such as '{(key == "region" ? packId : "base")}:{name}'.");
                }
            }

            if (Mine("region") is { } region && Id.TryParse(region, out _))
            {
                Defined<RegionDefinition>("region", packId);
            }

            if (Mine("weather") is { } weather && Id.TryParse(weather, out _))
            {
                Defined<WeatherDefinition>("weather", "base");
            }

            if (Mine("start-time") is { } time)
            {
                Try("start-time", () => GameSession.ParseStartTime(time));
            }

            foreach (var key in new[] { "calendar-start", "ferry-fare", "max-score", "sunrise", "sunset" })
            {
                if (Mine(key) is { } number && !double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                {
                    Errors.Add($"pack.yaml: {key} is '{number}', which isn't a number.");
                }
            }

            if (Mine("start") is { } start && Try("start", () => Id.Qualify(start, packId)) is { } place)
            {
                if (!content.Places.ContainsKey(place))
                {
                    Errors.Add($"pack.yaml: start is '{start}', but no loaded pack defines that place.{Suggestion.For(place, content.Places.Keys)}");
                }
            }

            if (IsStory && content.Setting("island") is null && content.Regions.Count == 0)
            {
                Errors.Add("The story has nowhere to happen: define a region, or play on an island with the setting 'island: base:island'.");
            }
        }

        public void Handlers()
        {
            foreach (var item in Mine<ItemDefinition>().Concat(content.Groups<ItemDefinition>().Values.Where(g => IsMine<ItemDefinition>(g.Id))))
            {
                foreach (var name in item.Behaviours.Keys)
                {
                    if (Try($"Item '{item.Id}'", () => Id.Qualify(name, "base")) is { } id && !_handlers.Contains<IItemBehaviour>(id))
                    {
                        var known = _handlers.NamesOf<IItemBehaviour>().Select(n => n.Name).ToList();
                        Errors.Add($"Item '{item.Id}' has behaviour '{name}', which the engine doesn't have.{Suggestion.For(name, known)} The behaviours are: {string.Join(", ", known)}.");
                    }
                }
            }

            foreach (var verb in Mine<VerbDefinition>())
            {
                var handler = GameSession.HandlerName(verb);
                if (verb.Id != GameSession.AgainVerb && !_handlers.Contains<IVerbHandler>(handler))
                {
                    Errors.Add($"Verb '{verb.Id}' is carried out by '{handler}', which the engine doesn't have.{Suggestion.For(handler, _handlers.NamesOf<IVerbHandler>())} Packs can add words for the engine's verbs, not new actions.");
                }
            }

            var words = content.Verbs.Values.SelectMany(v => v.Words.Select(w => (Word: w, Verb: v.Id))).GroupBy(w => w.Word, StringComparer.OrdinalIgnoreCase);
            foreach (var clash in words.Where(w => w.Count() > 1 && w.Any(v => IsMine<VerbDefinition>(v.Verb))))
            {
                Warnings.Add($"'{clash.Key}' means more than one verb: {string.Join(", ", clash.Select(v => v.Verb))}.");
            }
        }

        public void Files()
        {
            foreach (var place in Mine<PlaceDefinition>().Where(p => p.Picture is not null))
            {
                if (_manifest.Folder is not null && Pictures.Illustrator.FileFor(content, place) is null)
                {
                    Warnings.Add($"Place '{place.Id}' has picture '{place.Picture}', which isn't a PNG or JPEG file in the pack.");
                }
            }

            if (_manifest.Folder is { } folder && Path.Combine(folder, "sounds") is var sounds && Directory.Exists(sounds))
            {
                foreach (var file in Directory.EnumerateFiles(sounds).Order(StringComparer.Ordinal))
                {
                    try
                    {
                        if (!file.EndsWith(".wav", StringComparison.Ordinal))
                        {
                            Warnings.Add($"sounds/{Path.GetFileName(file)}: only .wav files are played.");
                            continue;
                        }

                        _ = WaveFile.Read(File.ReadAllBytes(file), SoundSynth.SampleRate);
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
                    {
                        Errors.Add($"sounds/{Path.GetFileName(file)}: {e.Message}");
                    }
                }
            }

            var library = new SoundLibrary(content.Packs);
            foreach (var verb in Mine<VerbDefinition>().Where(v => v.Sound is { } s && library.Get(s) is null))
            {
                Warnings.Add($"Verb '{verb.Id}' plays the sound '{verb.Sound}', which neither the game nor the pack has.");
            }
        }

        public void Quests()
        {
            var set = FactsSet();
            var tags = content.Npcs.Values.SelectMany(n => n.Roles).ToHashSet(StringComparer.Ordinal);
            foreach (var quest in Mine<QuestDefinition>())
            {
                var owner = $"Quest '{quest.Id}'";
                if (quest.Stages.Count == 0)
                {
                    Errors.Add($"{owner} has no stages.");
                    continue;
                }

                foreach (var twice in quest.Stages.GroupBy(s => s.Id, StringComparer.Ordinal).Where(g => g.Count() > 1))
                {
                    Errors.Add($"{owner} has more than one stage called '{twice.Key}'.");
                }

                foreach (var (name, role) in quest.Roles)
                {
                    var wanted = role.Pick.Count > 0 ? role.Pick : [role.Role ?? name];
                    foreach (var tag in wanted.Where(t => !tags.Contains(t)).Distinct())
                    {
                        Errors.Add($"{owner} role '{name}' looks for someone with 'roles: [{tag}]', and no NPC has it.{Suggestion.For(tag, tags)}");
                    }
                }

                var reached = Reachable(quest);
                foreach (var stage in quest.Stages)
                {
                    var at = $"{owner} stage '{stage.Id}'";
                    if (!reached.Contains(stage.Id))
                    {
                        Warnings.Add($"{at} can never be reached: no stage leads to it.");
                    }

                    Conditions(quest, stage, at, set);
                    foreach (var text in new[] { stage.Text, stage.TextRecast, stage.Journal }.Concat(stage.Fallbacks.Select(f => f.Text)).OfType<string>())
                    {
                        foreach (var slot in Slot().Matches(text).Select(m => m.Groups[1].Value))
                        {
                            var role = slot.EndsWith(":where", StringComparison.Ordinal) ? slot[..^6] : slot;
                            if (!quest.Roles.ContainsKey(role))
                            {
                                Warnings.Add($"{at} says '{{{slot}}}', which isn't one of the quest's roles, so it will be shown as it is.{Suggestion.For(role, quest.Roles.Keys)}");
                            }
                        }
                    }
                }
            }

            // A story may go on for ever, but one with quests usually means one of them to finish it.
            if (IsStory && Mine<QuestDefinition>().Any() && !Mine<QuestDefinition>().Any(q => q.Stages.Any(s => s.Ends && Reachable(q).Contains(s.Id))))
            {
                Warnings.Add("No quest stage has 'ends: true', so the story never finishes.");
            }
        }

        public void Unused()
        {
            var found = new HashSet<Id>();
            void Add(IEnumerable<Id> ids) => found.UnionWith(ids);
            void Named(IEnumerable<string> names, Id owner) => Add(names.Where(n => n is not ("any" or "trade")).Select(n => Id.Qualify(n, owner.Namespace)));

            Add(content.Materials.Values.Select(m => m.Yields));
            Add(content.Recipes.Values.Select(r => r.Makes));
            Add(content.Npcs.Values.SelectMany(n => n.Items));
            Add(content.Creatures.Values.SelectMany(c => c.Loot.Concat(c.DenLoot).Append(c.Den)));
            foreach (var place in content.Places.Values)
            {
                Add(place.Items);
                Named(place.Resources.Keys, place.Id);
            }

            foreach (var occupation in content.Occupations.Values)
            {
                Add(occupation.Items);
                Named(occupation.Sells.Keys, occupation.Id);
            }

            foreach (var quest in content.Quests.Values)
            {
                foreach (var stage in quest.Stages)
                {
                    Add(stage.Gives);
                    Named(stage.Plants.Keys, quest.Id);
                }
            }

            foreach (var building in content.Regions.Values.SelectMany(r => r.Buildings).Select(b => b.Fitted).OfType<DoorFitting>())
            {
                Add([building.Item, building.Key]);
            }

            // A pack for other packs to build on may well define things it leaves them to place.
            foreach (var item in Mine<ItemDefinition>().Where(i => IsStory && i.Id.Namespace == packId && !i.Behaviours.ContainsKey("gatherable") && !i.Behaviours.ContainsKey("herb")))
            {
                if (!found.Any(f => !f.IsEmpty && content.IsA<ItemDefinition>(item.Id, f)))
                {
                    Warnings.Add($"Item '{item.Id}' is never found: put it in a place, or have someone carry, sell, drop or make it.");
                }
            }

            foreach (var creature in Mine<CreatureDefinition>().Where(c => c.Id.Namespace == packId && c.Places.Count == 0 && c.Habitats.Count == 0))
            {
                if (!content.TravelEvents.Values.Any(t => t.Creature == creature.Id) && !content.Places.Values.Any(p => p.Encounters.Any(e => e.Creature == creature.Id)))
                {
                    Warnings.Add($"Creature '{creature.Id}' never turns up: give it places or habitats, or name it in an encounter.");
                }
            }

            // On an island a place is put somewhere by a set piece; in a region by its bounds.
            var setPieces = content.Islands.Values.SelectMany(i => i.SetPieces).Select(s => s.Place).ToHashSet();
            var parents = content.Places.Values.Select(p => p.Parent).ToHashSet();
            foreach (var place in Mine<PlaceDefinition>().Where(p => p.Id.Namespace == packId && p.Bounds is null && !setPieces.Contains(p.Id) && !parents.Contains(p.Id)))
            {
                Warnings.Add($"Place '{place.Id}' is never in the world: give it bounds in a region, or name it in an island's set-pieces.");
            }
        }

        /// <summary>Starts the story with a few seeds, looks at every authored place, and takes a few turns.</summary>
        public void Play()
        {
            var seeds = content.Setting("island") is null ? new[] { 1 } : [1, 2, 3];
            foreach (var seed in seeds)
            {
                var doing = "starting";
                try
                {
                    var game = new GameSession(content, seed);
                    game.Begin();
                    if (game.CurrentPlace is null)
                    {
                        Errors.Add("The story starts somewhere nobody can stand. Check the region's 'start:' and the 'start' setting.");
                        return;
                    }

                    if (seed == seeds[0])
                    {
                        doing = "looking round";
                        Explore(game);
                    }

                    foreach (var line in new[] { "look", "inventory", "map", "journal", "wait", "north", "south" })
                    {
                        doing = $"playing '{line}'";
                        game.Submit(line);
                    }
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    // Whatever went wrong, the author needs to hear of it rather than see a stack trace.
                    Errors.Add($"The story failed when {doing} (seed {seed.ToString(CultureInfo.InvariantCulture)}): {e.Message}");
                    return;
                }
            }
        }

        private void Explore(GameSession game)
        {
            if (game.Layout.Streamed)
            {
                return;
            }

            var from = game.CurrentPlace!;
            foreach (var definition in Mine<PlaceDefinition>().Where(p => p.Bounds is not null))
            {
                if (game.Places.Find(definition.Id.ToString()) is not { Cells.Count: > 0 } place)
                {
                    // A village that is wholly covered by its own parts still gives them its name.
                    if (!content.Places.Values.Any(p => p.Parent == definition.Id))
                    {
                        Warnings.Add($"Place '{definition.Id}' has nowhere to stand in its bounds ({definition.Bounds}), so nobody will ever see it.");
                    }

                    continue;
                }

                if (game.Places.Route(from, place) is null)
                {
                    Warnings.Add($"Place '{definition.Id}' can't be walked to from the start, '{from.Name}'.");
                }
            }
        }

        private void Conditions(QuestDefinition quest, QuestStageDefinition stage, string at, HashSet<Id> set)
        {
            foreach (var (kind, value) in stage.When.SelectMany(w => w))
            {
                Id Named() => Id.Qualify(value, quest.Id.Namespace);
                switch (kind)
                {
                    case "has" or "gave" when content.Find<ItemDefinition>(Named()) is null:
                        Errors.Add($"{at} waits for '{kind}: {value}', but no loaded pack defines that item.{Suggestion.For(Named(), content.Items.Keys)}");
                        break;
                    case "in" when !content.Places.ContainsKey(Named()):
                        Errors.Add($"{at} waits for 'in: {value}', but no loaded pack defines that place.{Suggestion.For(Named(), content.Places.Keys)}");
                        break;
                    case "stage" or "not-stage" when quest.Stages.All(s => s.Id != value):
                        Errors.Add($"{at} waits for '{kind}: {value}', but the quest has no such stage.{Suggestion.For(value, quest.Stages.Select(s => s.Id))}");
                        break;
                    case "fact" when Named().Namespace == packId && !set.Contains(Named()):
                        Warnings.Add($"{at} waits for the fact '{value}', which nothing sets.{Suggestion.For(Named(), set)}");
                        break;
                    default:
                        break;
                }
            }
        }

        /// <summary>Every fact pack data can set on the player.</summary>
        private HashSet<Id> FactsSet() =>
        [
            .. content.Npcs.Values.SelectMany(n => n.Knowledge).Select(k => k.Sets),
            .. content.Occupations.Values.SelectMany(o => o.Knowledge).Select(k => k.Sets),
            .. content.Quests.Values.SelectMany(q => q.Stages).SelectMany(s => s.Sets.Concat(s.Fallbacks.Select(f => f.Sets))),
            .. content.Quests.Keys,
            .. content.Creatures.Values.Select(c => c.Defeated),
        ];

        /// <summary>The stages a quest can get to from its first, following <c>next</c> as the game does.</summary>
        private static HashSet<string> Reachable(QuestDefinition quest)
        {
            var reached = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Stack<string>([quest.Stages[0].Id]);
            while (pending.TryPop(out var id))
            {
                var index = quest.Stages.ToList().FindIndex(s => s.Id == id);
                if (index < 0 || !reached.Add(id) || quest.Stages[index].Ends)
                {
                    continue;
                }

                var next = quest.Stages[index].Next;
                foreach (var follower in next.Count > 0 ? next : [.. quest.Stages.Skip(index + 1).Take(1).Select(s => s.Id)])
                {
                    pending.Push(follower);
                }
            }

            return reached;
        }

        /// <summary>This pack's own value for a setting, so problems in the packs under it aren't blamed on it.</summary>
        private string? Mine(string setting) => _manifest.Settings.GetValueOrDefault(setting);

        /// <summary>What this pack defines or changes, of one kind.</summary>
        private IEnumerable<T> Mine<T>()
            where T : class, IDefinition =>
            content.Of<T>().Values.Where(d => IsMine<T>(d.Id)).OrderBy(d => d.Id);

        private bool IsMine<T>(Id id)
            where T : class, IDefinition =>
            content.ProvenanceOf<T>(id) is var from && (from.DefinedBy == packId || from.OverriddenBy == packId || from.ExtendedBy.Contains(packId));

        private T? Try<T>(string what, Func<T> read)
            where T : struct
        {
            try
            {
                return read();
            }
            catch (Exception e) when (e is FormatException or OverflowException)
            {
                Errors.Add($"{(what.Contains(' ', StringComparison.Ordinal) ? what : $"pack.yaml: {what}")}: {e.Message}");
                return null;
            }
        }

        private static HandlerRegistry EngineHandlers()
        {
            var handlers = new HandlerRegistry();
            foreach (var module in BuiltIns.Modules)
            {
                module.Register(handlers);
            }

            return handlers;
        }
    }
}
