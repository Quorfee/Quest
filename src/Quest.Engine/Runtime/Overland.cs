using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Parsing;
using Quest.Engine.State;
using Quest.Engine.Time;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>
/// Long journeys across a generated island, worked out on the island's plan rather than block by
/// block: "go to Ashwick" follows the roads if they lead there, or strikes across country if not,
/// and takes hours. Things happen on the way (a passing carter, a downpour, something in the dark);
/// night travel is slower and riskier; off the road, fog or darkness can get you lost. From open
/// ground you can see far landmarks (a city's walls, a village's smoke, snow on the heights), and a
/// signpost in each settlement names the places its roads lead to.
/// </summary>
public sealed class Overland(GameSession game)
{
    /// <summary>Settlements the player has been to or seen signposted, as names joined by '|'.</summary>
    public static readonly Id KnownProperty = Id.Of("base", "known-settlements");

    /// <summary>Marks an overland journey in <see cref="Verbs.MovementVerbs.Journey"/>.</summary>
    public const string JourneyPrefix = "overland:";

    private const double NightPace = 1.5;
    private const int FlavourLimit = 2;

    private HashSet<(PlanCell, PlanCell)>? _roadSteps;
    private Conditions _conditions = new(10, false, false);

    /// <summary>What the season and weather are doing to the going, worked out once a journey.</summary>
    private readonly record struct Conditions(double SeaTemperature, bool Snowing, bool Flooding)
    {
        /// <summary>Air temperature at a height: colder by about two degrees every hundred blocks.</summary>
        public double At(double height) => SeaTemperature - (0.0195 * height);
    }

    private Conditions Survey(BlockPos at)
    {
        var weather = game.Weather.Current;
        var sea = game.Weather.Temperature(new BlockPos(at.X, at.Y, 1));
        var flooding = weather.Wet && weather.Id.Name is "rain" or "storm";
        return new Conditions(sea, weather.Id.Name is "snow" or "blizzard", flooding);
    }

    public IslandGenerator? Island => game.Layout as IslandGenerator;

    public bool Active => Island is not null;

    /// <summary>The settlement whose area holds a position, if any.</summary>
    public Settlement? SettlementAt(BlockPos position)
    {
        if (Island is not { } island)
        {
            return null;
        }

        var area = island.Areas.FirstOrDefault(a => a.Tags.Contains("settlement") && a.Bounds.ContainsColumn(position.X, position.Y));
        return area is null ? null : island.Plan.Settlements.FirstOrDefault(s => s.Name == area.Name);
    }

    /// <summary>The settlements the roads out of this one lead to, as a signpost would name them.</summary>
    public IReadOnlyList<Settlement> Signposted(Settlement from)
    {
        if (Island is not { } island)
        {
            return [];
        }

        var ends = new List<Settlement>();
        foreach (var road in island.Plan.Roads)
        {
            var other = road.Cells[0] == from.Cell ? road.Cells[^1] : road.Cells[^1] == from.Cell ? road.Cells[0] : (PlanCell?)null;
            if (other is { } cell && island.Plan.Settlements.FirstOrDefault(s => s.Cell == cell) is { } to && !ends.Contains(to))
            {
                ends.Add(to);
            }
        }

        return ends;
    }

    /// <summary>Settlements the player can head for: visited, signposted, or in sight now.</summary>
    public IReadOnlyList<Settlement> Known(Entity actor)
    {
        if (Island is not { } island)
        {
            return [];
        }

        var names = Remembered(actor);
        if (actor.Position is { } at && SettlementAt(at) is { } here)
        {
            names.Add(here.Name);
            names.UnionWith(Signposted(here).Select(s => s.Name));
        }

        names.UnionWith(Landmarks(actor).Where(l => l.Settlement is not null).Select(l => l.Settlement!.Name));
        return [.. island.Plan.Settlements.Where(s => names.Contains(s.Name))];
    }

    /// <summary>A settlement named in what the player typed, known to them or not.</summary>
    public Settlement? Named(string text) =>
        Island?.Plan.Settlements
            .Where(s => text.Contains(s.Name, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(s => s.Name.Length)
            .FirstOrDefault();

    /// <summary>Remembers settlements, as on arriving or reading a signpost.</summary>
    public void Learn(Entity actor, IEnumerable<Settlement> settlements, Cause cause) =>
        Remember(actor, settlements.Select(s => s.Name), cause);

    private void Remember(Entity actor, IEnumerable<string> places, Cause cause)
    {
        var names = Remembered(actor);
        var before = names.Count;
        names.UnionWith(places);
        if (names.Count != before)
        {
            game.Ledger.SetProperty(actor.Id, KnownProperty, string.Join('|', names.Order(StringComparer.Ordinal)), cause);
        }
    }

    private static HashSet<string> Remembered(Entity actor) =>
        actor.Property(KnownProperty) is { Length: > 0 } list ? [.. list.Split('|')] : [];

    // ---- Sites ------------------------------------------------------------------------------------

    /// <summary>Somewhere to head for on the island: a settlement, or a place a pack has put in the wilds.</summary>
    public sealed record Goal(string Name, PlanCell Cell, Settlement? Settlement);

    /// <summary>The set pieces packs have written a place for, by the name they gave it.</summary>
    public IReadOnlyList<Goal> Sites =>
        Island is { } island
            ? [.. island.Plan.SetPieces.Where(p => game.Content.Places.ContainsKey(p.Rule.Place)).Select(p => new Goal(game.Content.Places[p.Rule.Place].Name, p.Cell, null))]
            : [];

    /// <summary>The sites people in a settlement speak of: those nearer to it than to any other.</summary>
    public IReadOnlyList<Goal> SpokenOf(Settlement town) =>
        [.. Sites.Where(site => Island!.Plan.Settlements.MinBy(s => s.Cell.DistanceTo(site.Cell)) == town)];

    /// <summary>Remembers the sites a settlement's people speak of, and the one the player is standing in.</summary>
    internal void LearnSites(Entity actor, Settlement? town, Place? here, Cause cause)
    {
        var known = (town is null ? [] : SpokenOf(town)).Concat(Sites.Where(s => s.Name == here?.Area?.Name)).Select(s => s.Name).ToList();
        if (known.Count > 0)
        {
            Remember(actor, known, cause);
        }
    }

    /// <summary>The settlement or site named in what the player typed, known to them or not.</summary>
    public Goal? GoalNamed(string text)
    {
        if (Named(text) is { } town)
        {
            return new Goal(town.Name, town.Cell, town);
        }

        return Sites
            .Where(s => text.Contains(Bare(s.Name), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(s => s.Name.Length)
            .FirstOrDefault();
    }

    /// <summary>Whether the player knows the way to a settlement or site.</summary>
    public bool Knows(Entity actor, Goal goal) =>
        goal.Settlement is { } town ? Known(actor).Contains(town) : Remembered(actor).Contains(goal.Name);

    private static string Bare(string name) => name.StartsWith("the ", StringComparison.OrdinalIgnoreCase) ? name[4..] : name;

    // ---- Landmarks ---------------------------------------------------------------------------------

    /// <summary>Something seen far off: a settlement, or the high ground.</summary>
    public sealed record Landmark(string Text, Direction Direction, double Cells, Settlement? Settlement);

    /// <summary>Far landmarks in sight from where the actor stands, nearest first.</summary>
    public IReadOnlyList<Landmark> Landmarks(Entity actor)
    {
        if (Island is not { } island || actor.Position is not { } at || game.PlaceOf(actor) is { IsCovered: true })
        {
            return [];
        }

        var plan = island.Plan;
        var here = island.CellAt(at.X, at.Y);
        var current = SettlementAt(at);
        var night = game.Clock.Daylight.DaylightAt(game.Clock.Now) < 0.2;
        var sight = game.Weather.Current.Sight;
        var range = night ? 10 * Math.Min(1, sight * 2) : 28 * sight;
        if (range < 2)
        {
            return [];
        }

        var eye = Math.Max(at.Z, 0) + 2.0;
        var seen = new List<Landmark>();
        foreach (var s in plan.Settlements)
        {
            var cells = here.DistanceTo(s.Cell);
            var big = s.Kind >= SettlementKind.Town;
            if (s == current || cells < 2.5 || cells > range || (!big && (night || cells > 10)))
            {
                continue;
            }

            var (x, y) = island.Node(s.Cell);
            var top = Math.Max(island.SurfaceAt(x, y), 0) + (big ? 12 : 6);
            if (InSight(island, at, eye, x, y, top))
            {
                var name = night ? $"the lights of {s.Name}"
                    : s.Kind switch
                    {
                        SettlementKind.City => $"the walls and towers of {s.Name}",
                        SettlementKind.Town => $"the roofs of {s.Name}",
                        _ => $"the chimney smoke of {s.Name}",
                    };
                seen.Add(new Landmark(name, Towards(at, x, y), cells, s));
            }
        }

        // The high ground: the tallest peak in sight, if it stands well above you.
        if (!night)
        {
            var peak = plan.Cells()
                .Where(c => plan.BiomeAt(c) == Biome.Mountains && here.DistanceTo(c) <= range && here.DistanceTo(c) >= 3)
                .OrderByDescending(c => plan.Height[c.X, c.Y])
                .Take(12)
                .Select(c => (Cell: c, Node: island.Node(c)))
                .Where(p => island.SurfaceAt(p.Node.X, p.Node.Y) > eye + 20)
                .FirstOrDefault(p => InSight(island, at, eye, p.Node.X, p.Node.Y, island.SurfaceAt(p.Node.X, p.Node.Y)));
            if (peak.Node != default)
            {
                var snowy = island.SurfaceAt(peak.Node.X, peak.Node.Y) > island.Plan.Definition.Height * 0.82;
                seen.Add(new Landmark(snowy ? "snow-capped heights" : "bare grey fells", Towards(at, peak.Node.X, peak.Node.Y), here.DistanceTo(peak.Cell), null));
            }
        }

        return [.. seen.OrderBy(l => l.Cells)];
    }

    /// <summary>A sight line over the land, sampled every few blocks along the way.</summary>
    private static bool InSight(IslandGenerator island, BlockPos from, double eye, int x, int y, double top)
    {
        double dx = x - from.X, dy = y - from.Y;
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        var steps = Math.Max(1, (int)(length / 16));
        for (var i = 1; i < steps; i++)
        {
            var t = (double)i / steps;
            var ground = island.SurfaceAt(from.X + (int)(dx * t), from.Y + (int)(dy * t));
            if (ground > eye + ((top - eye) * t) + 1)
            {
                return false;
            }
        }

        return true;
    }

    private static Direction Towards(BlockPos from, int x, int y) => Directions.FromOffset(x - from.X, y - from.Y);

    /// <summary>One or two sentences for the look description, or empty.</summary>
    public string Describe(Entity actor, Place place)
    {
        if (!Active || actor.Position is not { } at)
        {
            return string.Empty;
        }

        var lines = new List<string>();
        var landmarks = Landmarks(actor);
        var towns = landmarks.Where(l => l.Settlement is not null).Take(3).ToList();
        if (towns.Count > 0)
        {
            var night = towns[0].Text.StartsWith("the lights", StringComparison.Ordinal);
            var list = Text.List(towns.Select(l => $"{l.Text} to the {l.Direction.Name()}"));
            lines.Add(night ? $"Far off in the dark you can make out {list}." : $"Far off you can see {list}.");
        }

        if (landmarks.FirstOrDefault(l => l.Settlement is null) is { } high)
        {
            lines.Add($"Away to the {high.Direction.Name()}, {high.Text} stand against the sky.");
        }

        if (place.Area?.Tags.Contains("settlement") == true && SettlementAt(at) is { } here && Signposted(here) is { Count: > 0 } ways)
        {
            var island = Island!;
            var from = island.Node(here.Cell);
            var list = Text.List(ways.Select(w => $"{w.Name} ({Directions.FromOffset(island.Node(w.Cell).X - from.X, island.Node(w.Cell).Y - from.Y).Name()})"));
            lines.Add($"A weathered signpost points the way to {list}.");
            if (SpokenOf(here) is { Count: > 0 } sites)
            {
                lines.Add($"Folk here speak of {Text.List(sites.Select(s => $"{s.Name} ({Directions.FromOffset(island.Node(s.Cell).X - from.X, island.Node(s.Cell).Y - from.Y).Name()})"))}.");
            }
        }

        return string.Join(' ', lines);
    }

    // ---- Journeys ----------------------------------------------------------------------------------

    /// <summary>The way from one plan cell to another: along roads where they go, else across country.</summary>
    public IReadOnlyList<PlanCell>? Route(PlanCell from, PlanCell to)
    {
        if (Island is not { } island)
        {
            return null;
        }

        if (game.Player.Position is { } at)
        {
            _conditions = Survey(at);
        }

        var plan = island.Plan;
        var open = new PriorityQueue<PlanCell, double>();
        var spent = new Dictionary<PlanCell, double> { [from] = 0 };
        var came = new Dictionary<PlanCell, PlanCell>();
        open.Enqueue(from, 0);
        while (open.TryDequeue(out var current, out _))
        {
            if (current == to)
            {
                var path = new List<PlanCell> { to };
                while (came.TryGetValue(path[^1], out var back))
                {
                    path.Add(back);
                }

                path.Reverse();
                return path;
            }

            for (var dx = -1; dx <= 1; dx++)
            {
                for (var dy = -1; dy <= 1; dy++)
                {
                    var next = current.Offset(dx, dy);
                    if ((dx == 0 && dy == 0) || !plan.Inside(next))
                    {
                        continue;
                    }

                    var cost = Cost(current, next);
                    if (double.IsInfinity(cost))
                    {
                        continue;
                    }

                    var total = spent[current] + cost;
                    if (!spent.TryGetValue(next, out var known) || total < known)
                    {
                        spent[next] = total;
                        came[next] = current;
                        open.Enqueue(next, total + next.DistanceTo(to));
                    }
                }
            }
        }

        return null;
    }

    /// <summary>The shortest way between two cells on roads alone, or null if no road joins them.</summary>
    public IReadOnlyList<PlanCell>? RoadRoute(PlanCell from, PlanCell to)
    {
        if (Island is null)
        {
            return null;
        }

        OnRoad(from, from);
        var next = _roadSteps!.GroupBy(s => s.Item1).ToDictionary(g => g.Key, g => g.Select(s => s.Item2).ToList());
        var spent = new Dictionary<PlanCell, double> { [from] = 0 };
        var came = new Dictionary<PlanCell, PlanCell>();
        var open = new PriorityQueue<PlanCell, double>();
        open.Enqueue(from, 0);
        while (open.TryDequeue(out var current, out var cost))
        {
            if (current == to)
            {
                var path = new List<PlanCell> { to };
                while (came.TryGetValue(path[^1], out var back))
                {
                    path.Add(back);
                }

                path.Reverse();
                return path;
            }

            if (cost > spent[current])
            {
                continue;
            }

            foreach (var n in next.GetValueOrDefault(current) ?? [])
            {
                var total = spent[current] + current.DistanceTo(n);
                if (!spent.TryGetValue(n, out var known) || total < known)
                {
                    spent[n] = total;
                    came[n] = current;
                    open.Enqueue(n, total);
                }
            }
        }

        return null;
    }

    /// <summary>Plan cells of effort to walk from one cell to its neighbour.</summary>
    public double Cost(PlanCell a, PlanCell b)
    {
        var plan = Island!.Plan;
        var step = a.X != b.X && a.Y != b.Y ? 1.414 : 1;
        var height = Math.Max(0, plan.Height[b.X, b.Y]) * plan.Definition.Height;
        var air = _conditions.At(height);

        // Snow closes the high passes: off the road the mountains can't be crossed, and the road is slow.
        var snowbound = plan.BiomeAt(b) == Biome.Mountains && (air <= -2 || (_conditions.Snowing && air <= 1));
        if (OnRoad(a, b))
        {
            // Ferries take you over lakes; the boatman's fee comes with paid transport. A ford in
            // flood means waiting for the water to drop.
            var ford = _conditions.Flooding && plan.Crossings.Any(c => c.Cell == b && c.Kind == CrossingKind.Ford) ? 4 : 0;
            return (step * (plan.BiomeAt(b) == Biome.Lake ? 2 : 1) * (snowbound ? 2 : 1)) + ford;
        }

        if (!plan.IsLand(b) || snowbound)
        {
            return double.PositiveInfinity;
        }

        var ground = plan.BiomeAt(b) switch
        {
            Biome.Mountains => 5,
            Biome.Marsh => 3,
            Biome.Hills => 2.2,
            Biome.Moor => 2,
            Biome.Forest => 1.8,
            Biome.Heath => 1.6,
            _ => 1.4,
        };

        // Off the road a river has to be waded or a crossing found, unless it has frozen over.
        var wade = plan.IsRiver(b) && air > 0 ? (_conditions.Flooding ? 5 : 2) : 0;
        return (step * ground) + wade;
    }

    public bool OnRoad(PlanCell a, PlanCell b)
    {
        if (_roadSteps is null)
        {
            _roadSteps = [];
            foreach (var road in Island!.Plan.Roads)
            {
                for (var i = 0; i + 1 < road.Cells.Count; i++)
                {
                    _roadSteps.Add((road.Cells[i], road.Cells[i + 1]));
                    _roadSteps.Add((road.Cells[i + 1], road.Cells[i]));
                }
            }
        }

        return _roadSteps.Contains((a, b));
    }

    /// <summary>
    /// Walks the actor to a settlement or site. Returns true if the journey was cut short (something on the
    /// road, or lost in fog), leaving the actor on the way and able to carry on.
    /// </summary>
    public bool Travel(ActionContext c, Goal to)
    {
        var island = Island!;
        var plan = island.Plan;
        var at = c.Actor.Position!.Value;
        var route = Route(island.CellAt(at.X, at.Y), to.Cell);
        if (route is null)
        {
            c.Fail($"You can't see any way to get to {to.Name} from here.");
            return true;
        }

        game.Ledger.SetTier(TravelTier.Overland, c.Cause("setting out"));
        var weather = game.Weather.Current;
        var elapsed = TimeSpan.Zero;
        var told = new HashSet<Id>();
        var nightAny = false;
        var events = game.Content.TravelEvents.Values.OrderBy(e => e.Id).ToList();
        for (var i = 0; i + 1 < route.Count; i++)
        {
            PlanCell a = route[i], b = route[i + 1];
            var road = OnRoad(a, b);
            var night = game.Clock.Daylight.DaylightAt(game.Clock.Now + elapsed) < 0.2;
            nightAny |= night;
            var minutes = plan.Definition.MinutesPerCell * Cost(a, b) * (night ? NightPace : 1);
            elapsed += TimeSpan.FromMinutes(minutes);
            var hours = minutes / 60;
            var biome = plan.BiomeAt(b).ToString();
            game.Maps.Explore(Mapping.Cartographer.Around(plan, b, 1), c.Cause("you pass that way"));
            Remark(c, told, a, b, road);

            // A ferry over a lake wants its fare, once each crossing.
            if (road && plan.BiomeAt(b) == Biome.Lake && plan.BiomeAt(a) != Biome.Lake)
            {
                var fare = double.TryParse(game.Content.Setting("ferry-fare"), NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : 2;
                if (!game.Purse.Pay(c.Actor, fare, c.Cause("you pay the ferryman")))
                {
                    var bank = island.DryNear(island.Node(a).X, island.Node(a).Y);
                    c.Output.Notice($"The ferryman wants {game.Purse.Describe(fare)} to take you over the water, and you haven't got it.");
                    Stop(c, to, bank, elapsed, "the ferryman turns you away");
                    return true;
                }

                c.Say($"You pay the ferryman {game.Purse.Describe(fare)}, and he rows you across the still water.");
            }

            foreach (var e in events)
            {
                if ((e.Biomes.Count > 0 && !e.Biomes.Contains(biome, StringComparer.OrdinalIgnoreCase)) ||
                    (e.Road is { } r && r != road) || (e.Night is { } n && n != night) ||
                    (e.Weather.Count > 0 && !e.Weather.Contains(weather.Id)))
                {
                    continue;
                }

                var stops = e.Stop || !e.Creature.IsEmpty;
                // Each sight at most once a journey, and only a couple in all, so the telling stays short.
                if ((!stops && (told.Count >= FlavourLimit || told.Contains(e.Id))) || game.Random.NextDouble() >= e.Chance * hours * (night ? 3 : 1))
                {
                    continue;
                }

                if (stops)
                {
                    var spot = island.DryNear(island.Node(b).X, island.Node(b).Y);
                    c.Output.Notice($"On the way to {to.Name}, {Lower(e.Text)}");
                    if (!e.Creature.IsEmpty)
                    {
                        game.People.SpawnCreature(e.Creature, spot.Offset(2, 0, 0) is var near && game.Blocks.IsOpen(near) ? near : spot, c.Cause("an encounter on the road"));
                    }

                    Stop(c, to, spot, elapsed, "travel is interrupted");
                    return true;
                }

                c.Say(e.Text);
                elapsed += TimeSpan.FromMinutes(e.Delay);
                told.Add(e.Id);
            }

            // Off the road, fog or the dark can turn you round.
            if (!road && (weather.Sight < 0.3 || night) && game.Random.NextDouble() < 0.25 * hours)
            {
                elapsed += TimeSpan.FromMinutes(60 + game.Random.Next(61));
                var astray = Astray(b, route);
                var spot = island.DryNear(island.Node(astray).X, island.Node(astray).Y);
                c.Output.Notice(weather.Sight < 0.3
                    ? $"The {weather.Name} closes in and you lose all sense of the way. When at last you find your bearings, you are somewhere off the way to {to.Name}."
                    : $"In the dark you lose the way, and stumble about for an hour before you find your bearings, somewhere off the way to {to.Name}.");
                Stop(c, to, spot, elapsed, "you get lost");
                return true;
            }
        }

        var span = Verbs.MovementVerbs.Span(elapsed);
        c.Output.Add(OutputKind.Message, nightAny
            ? $"You press on through the dark, and after {span} on the way you come to {to.Name}."
            : $"After {span} on the way you come to {to.Name}.");
        game.Ledger.SetPosition(c.Actor.Id, island.DryNear(island.Node(to.Cell).X, island.Node(to.Cell).Y), c.Cause($"you reach {to.Name}"));
        game.Ledger.SetProperty(c.Actor.Id, Verbs.MovementVerbs.Journey, null, c.Cause("you arrive"));
        game.Ledger.SetTier(TravelTier.Room, c.Cause($"you reach {to.Name}"));
        if (to.Settlement is { } town)
        {
            Learn(c.Actor, Signposted(town).Append(town), c.Cause($"you reach {to.Name}"));
        }

        c.Elapsed = elapsed;
        return false;
    }

    /// <summary>Tells of the season's mark on the way, once each a journey: a flooded ford, ice, snow.</summary>
    private void Remark(ActionContext c, HashSet<Id> told, PlanCell a, PlanCell b, bool road)
    {
        var plan = Island!.Plan;
        var air = _conditions.At(Math.Max(0, plan.Height[b.X, b.Y]) * plan.Definition.Height);
        (Id Key, string Text)? remark = null;
        if (road && _conditions.Flooding && plan.Crossings.Any(x => x.Cell == b && x.Kind == CrossingKind.Ford))
        {
            remark = (Id.Of("base", "flooded-ford"), "The ford is running high and brown with the rain, and you wait an hour on the bank for the water to drop.");
        }
        else if (!road && plan.IsRiver(b) && air <= 0)
        {
            remark = (Id.Of("base", "frozen-river"), "The river has frozen hard, and you cross on the ice, testing every step.");
        }
        else if (road && plan.BiomeAt(b) == Biome.Mountains && (air <= -2 || (_conditions.Snowing && air <= 1)))
        {
            remark = (Id.Of("base", "snowbound-pass"), "Snow lies deep on the pass, and you flounder through drifts with the wind in your face.");
        }

        if (remark is { } r && told.Add(r.Key))
        {
            c.Say(r.Text);
        }
    }

    private void Stop(ActionContext c, Goal to, BlockPos spot, TimeSpan elapsed, string why)
    {
        game.Ledger.SetPosition(c.Actor.Id, spot, c.Cause(why));
        game.Ledger.SetProperty(c.Actor.Id, Verbs.MovementVerbs.Journey, JourneyPrefix + to.Name, c.Cause(why));
        game.Ledger.SetTier(TravelTier.Room, c.Cause(why));
        c.Elapsed = elapsed;
    }

    /// <summary>A land cell a little off the route: where you are when you find your bearings.</summary>
    private PlanCell Astray(PlanCell near, IReadOnlyList<PlanCell> route)
    {
        var plan = Island!.Plan;
        var options = new List<PlanCell>();
        for (var dx = -3; dx <= 3; dx++)
        {
            for (var dy = -3; dy <= 3; dy++)
            {
                var c = near.Offset(dx, dy);
                if (plan.IsLand(c) && !route.Contains(c) && near.DistanceTo(c) >= 2)
                {
                    options.Add(c);
                }
            }
        }

        return options.Count > 0 ? options[game.Random.Next(options.Count)] : near;
    }

    /// <summary>Where an interrupted journey was heading.</summary>
    public Goal? JourneyTarget(Entity actor) =>
        actor.Property(Verbs.MovementVerbs.Journey) is { } journey && journey.StartsWith(JourneyPrefix, StringComparison.Ordinal)
            ? GoalNamed(journey[JourneyPrefix.Length..])
            : null;

    private static string Lower(string text) => text.Length > 0 ? char.ToLower(text[0], CultureInfo.InvariantCulture) + text[1..] : text;
}
