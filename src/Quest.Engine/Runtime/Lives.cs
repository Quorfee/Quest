using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Time;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>What an NPC has decided to do: where, doing what, and which need it meets.</summary>
public sealed record NpcActivity(string Key, string At, string Doing, bool Sleep, string? Meets);

/// <summary>
/// NPCs living their own lives: core needs (hunger, thirst, rest, warmth, safety, company) feed a
/// small action tree, and when no need presses they follow their occupation's schedule between
/// home, work and the inn. They react to the time, the weather and danger, and the player sees
/// them come and go.
/// </summary>
public sealed partial class PeopleService
{
    internal static readonly Id ActivityProp = Id.Of("base", "activity");
    internal static readonly Id SinceProp = Id.Of("base", "activity-since");
    internal static readonly Id LastMealProp = Id.Of("base", "last-meal");
    internal static readonly Id LastDrinkProp = Id.Of("base", "last-drink");
    internal static readonly Id WokeProp = Id.Of("base", "woke");
    internal static readonly Id LastCompanyProp = Id.Of("base", "last-company");
    public static readonly Id Asleep = Id.Of("base", "asleep");

    /// <summary>The core needs, in the order the action tree weighs them.</summary>
    public static readonly string[] CoreNeeds = ["safety", "rest", "hunger", "thirst", "warmth", "company"];

    /// <summary>A need at or above this moves someone to see to it.</summary>
    public const double Pressing = 60;

    /// <summary>The ordinary working day, for occupations that don't give their own.</summary>
    public static readonly IReadOnlyList<ScheduleBlock> OrdinaryDay =
    [
        new() { Hours = "21-6", At = "home", Sleep = true },
        new() { Hours = "6-7", At = "home", Doing = ["having breakfast"] },
        new() { Hours = "7-18", At = "work" },
        new() { Hours = "18-21", At = "leisure" },
    ];

    /// <summary>The stretch of their day they are in now.</summary>
    public ScheduleBlock ScheduleAt(Entity npc, int hour)
    {
        var day = OccupationOf(npc) is { Schedule.Count: > 0 } occupation ? occupation.Schedule : OrdinaryDay;
        return day.FirstOrDefault(b => InHours(b.Hours, hour)) ?? new ScheduleBlock { Hours = "0-24", At = "home" };
    }

    /// <summary>"8-18" holds 8 to 17; "21-6" holds 21 to 5.</summary>
    internal static bool InHours(string hours, int hour)
    {
        var parts = hours.Split('-', StringSplitOptions.TrimEntries);
        var from = int.Parse(parts[0], CultureInfo.InvariantCulture);
        var to = parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : from + 1;
        return from <= to ? hour >= from && hour < to : hour >= from || hour < to;
    }

    /// <summary>How pressing each core need is for them, 0 to 100, weighted by their species and leanings.</summary>
    public IReadOnlyDictionary<string, double> NeedsOf(Entity npc, ISet<Place>? dangerous = null)
    {
        var now = Game.Clock.Now;
        double Hours(Id prop) => long.TryParse(npc.Property(prop), CultureInfo.InvariantCulture, out var at)
            ? Math.Max(0, (now.TotalSeconds - at) / (double)GameTime.SecondsPerHour)
            : 2;
        var weights = SpeciesOf(npc)?.Needs ?? new Dictionary<string, double>();
        double Weigh(string need, double value) => Math.Clamp(value * weights.GetValueOrDefault(need, 1), 0, 100);

        var place = Game.PlaceOf(npc);
        dangerous ??= DangerousPlaces();
        var block = ScheduleAt(npc, now.Hour);
        var weather = npc.Position is { } p ? Game.Weather.At(p) : Game.Weather.Front;
        var outdoors = place is { IsCovered: false } || (block.At == "work" && WorksOutdoors(npc));
        var exposed = outdoors && ((weather.Wet && weather.Sight <= 0.65) || Game.Weather.Temperature(npc.Position, weather) < 0);
        var sociable = Leans(npc, "chatty") ? 1.5 : Leans(npc, "terse") ? 0.5 : 1;

        return new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["safety"] = Weigh("safety", place is not null && dangerous.Contains(place) ? 100 : 0),
            ["rest"] = Weigh("rest", npc.Flag(Asleep) ? 0 : Hours(WokeProp) * 5),
            ["hunger"] = Weigh("hunger", Hours(LastMealProp) * 10),
            ["thirst"] = Weigh("thirst", Hours(LastDrinkProp) * 12),
            ["warmth"] = Weigh("warmth", exposed ? 75 : 0),
            ["company"] = Weigh("company", Hours(LastCompanyProp) * 3 * sociable),
        };
    }

    /// <summary>The action tree: the most pressing need first, then the schedule.</summary>
    public NpcActivity Decide(Entity npc, ISet<Place>? dangerous = null)
    {
        var needs = NeedsOf(npc, dangerous);
        var block = ScheduleAt(npc, Game.Clock.Now.Hour);
        var inn = Haunts(npc, "inn") && InnFor(npc) is not null;
        var evening = Game.Clock.Now.Hour >= 17;

        if (needs["safety"] >= Pressing && !Leans(npc, "brave"))
        {
            return new("hide@home", "home", "keeping well out of the way", false, "safety");
        }

        if (block.Sleep || needs["rest"] >= 90)
        {
            return new("sleep@home", "home", "fast asleep", true, "rest");
        }

        if (needs["hunger"] >= Pressing)
        {
            var at = inn && (evening || Leans(npc, "chatty")) ? "inn" : "home";
            return new($"eat@{at}", at, at == "inn" ? "eating a bowl of stew" : "eating", false, "hunger");
        }

        if (needs["thirst"] >= Pressing)
        {
            var at = inn && evening ? "inn" : "home";
            return new($"drink@{at}", at, at == "inn" ? "nursing a mug of ale" : "having a drink", false, "thirst");
        }

        if (needs["warmth"] >= Pressing)
        {
            var weather = npc.Position is { } p ? Game.Weather.At(p) : Game.Weather.Front;
            return new("shelter@home", "home", weather.Wet ? $"sheltering from the {weather.Name}" : "warming up indoors", false, "warmth");
        }

        if (needs["company"] >= Pressing && inn && block.At != "work")
        {
            return new("company@inn", "inn", "chatting by the fire", false, "company");
        }

        var where = block.At switch
        {
            "leisure" => inn && (Leans(npc, "chatty") || needs["company"] >= Pressing / 2) ? "inn" : "home",
            "inn" when !inn => "home",
            "work" when WorkOf(npc) is null => "home",
            var a => a,
        };
        var doing = block.Doing.Count > 0 ? Pick(npc, block.Doing)
            : where switch
            {
                "work" => OccupationOf(npc) is { Doing.Count: > 0 } o ? Pick(npc, o.Doing) : "at work",
                "inn" => "sitting with a mug of ale",
                _ => "pottering about at home",
            };
        return new($"{block.Hours}@{where}", where, doing, false, where == "inn" ? "company" : null);
    }

    /// <summary>Whether their species goes to such a place at all.</summary>
    public bool Haunts(Entity npc, string at) => SpeciesOf(npc) is not { Haunts.Count: > 0 } species || species.Haunts.Contains(at);

    /// <summary>Where they go for a drink and company: a place tagged "inn", or on an island the innkeeper's house in their settlement.</summary>
    public BlockPos? InnFor(Entity npc)
    {
        var inn = Game.Content.Places.Values.Where(p => p.Tags.Contains("inn")).OrderBy(p => p.Id).FirstOrDefault();
        if (inn is not null && Game.Places.Find(inn.Id.ToString()) is { Cells.Count: > 0 } place)
        {
            var cells = place.Cells.OrderBy(c => c.X).ThenBy(c => c.Y).ThenBy(c => c.Z).ToList();
            return cells[(int)(npc.Id.Value % cells.Count)];
        }

        var settlement = npc.Property(HouseholdProp)?.Split('#')[0];
        if (settlement is null)
        {
            return null;
        }

        var keeper = Game.World.Entities.FirstOrDefault(e =>
            e.Kind == EntityKind.Npc && !e.Flag(Props.Dead) &&
            e.Property(HouseholdProp)?.Split('#')[0] == settlement &&
            OccupationOf(e)?.Id.Name == "innkeeper");
        return keeper is null ? null : HomeOf(keeper);
    }

    private bool WorksOutdoors(Entity npc)
    {
        if (TierOf(npc) == Tiers.Template)
        {
            return OccupationOf(npc)?.Works != "indoors";
        }

        return WorkOf(npc) is { } work && Game.PlaceOf(work) is { IsCovered: false };
    }

    /// <summary>Places with something hostile and alive in them.</summary>
    internal HashSet<Place> DangerousPlaces() =>
        [.. Game.World.Entities
            .Where(e => e.Kind is EntityKind.Creature or EntityKind.Npc && e.Flag(Props.Hostile) && !e.Flag(Props.Dead) && e.Position is not null)
            .Select(e => Game.PlaceOf(e))
            .OfType<Place>()];

    private string Pick(Entity npc, IReadOnlyList<string> options) =>
        options[(int)((npc.Id.Value + Game.Clock.Now.Hour) % options.Count)];

    /// <summary>Everyone starts the story fed, watered and rested an hour or two ago.</summary>
    private void Rested(Entity npc, Cause cause)
    {
        if (npc.Property(LastMealProp) is not null)
        {
            return;
        }

        var now = Game.Clock.Now.TotalSeconds;
        var earlier = (now - (2 * GameTime.SecondsPerHour)).ToString(CultureInfo.InvariantCulture);
        foreach (var prop in new[] { LastMealProp, LastDrinkProp, LastCompanyProp })
        {
            Game.Ledger.SetProperty(npc.Id, prop, earlier, cause);
        }

        Game.Ledger.SetProperty(npc.Id, WokeProp, (now - (3 * GameTime.SecondsPerHour)).ToString(CultureInfo.InvariantCulture), cause);
    }

    /// <summary>Sets someone about what they have decided on. Returns where it took them, or null if they stayed put.</summary>
    private BlockPos? TakeUp(Entity npc, NpcActivity next, Cause cause)
    {
        var ledger = Game.Ledger;
        ledger.SetProperty(npc.Id, ActivityProp, next.Key, cause);
        ledger.SetProperty(npc.Id, SinceProp, Game.Clock.Now.TotalSeconds.ToString(CultureInfo.InvariantCulture), cause);
        ledger.SetProperty(npc.Id, Props.Doing, next.Doing, cause);
        ledger.SetFlag(npc.Id, Asleep, next.Sleep, cause);
        var target = next.At switch
        {
            "home" => HomeOf(npc),
            "work" => WorkOf(npc),
            "inn" => InnFor(npc),
            _ => null,
        };
        if (target is not { } to || to == npc.Position)
        {
            return null;
        }

        ledger.SetPosition(npc.Id, to, cause);
        return to;
    }

    /// <summary>Moves everyone on with their day after the player acts, and tells the player who comes and goes.</summary>
    internal void Live(GameOutput output)
    {
        var now = Game.Clock.Now;
        var stamp = now.TotalSeconds.ToString(CultureInfo.InvariantCulture);
        var cause = Cause.Of("the day goes on");
        var dangerous = DangerousPlaces();
        var playerPlace = Game.CurrentPlace;
        var sees = playerPlace is not null && Game.Light.CanSee(Game.Player);
        var left = new List<Entity>();
        var came = new List<Entity>();
        var ledger = Game.Ledger;

        foreach (var npc in Game.World.Entities.Where(e => e.Kind == EntityKind.Npc && !e.Flag(Props.Dead) && !e.Flag(Props.Hostile) && e.Position is not null).OrderBy(e => e.Id.Value).ToList())
        {
            // A guard waiting on your answer to an arrest stays put.
            if (Game.Player.Property(LawSystem.Arrest)?.Split('|')[0] == npc.Id.Value.ToString(CultureInfo.InvariantCulture))
            {
                continue;
            }

            // Someone who yielded stays on their knees while you stand over them; once you've gone, they pick themselves up.
            if (npc.Flag(Morale.Yielded))
            {
                if (Game.PlaceOf(npc) == playerPlace)
                {
                    continue;
                }

                ledger.SetFlag(npc.Id, Morale.Yielded, false, cause);
                ledger.SetProperty(npc.Id, Props.Doing, null, cause);
            }

            Rested(npc, cause);

            // Needs being met by what they are already doing.
            var current = npc.Property(ActivityProp);
            var since = long.TryParse(npc.Property(SinceProp), CultureInfo.InvariantCulture, out var s) ? s : now.TotalSeconds;
            var settled = now.TotalSeconds - since >= 30 * GameTime.SecondsPerMinute;
            if (current is not null && settled)
            {
                if (current.StartsWith("eat@", StringComparison.Ordinal))
                {
                    ledger.SetProperty(npc.Id, LastMealProp, stamp, cause);
                    ledger.SetProperty(npc.Id, LastDrinkProp, stamp, cause);
                }
                else if (current.StartsWith("drink@", StringComparison.Ordinal))
                {
                    ledger.SetProperty(npc.Id, LastDrinkProp, stamp, cause);
                }

                if (current.EndsWith("@inn", StringComparison.Ordinal))
                {
                    ledger.SetProperty(npc.Id, LastCompanyProp, stamp, cause);
                }
            }

            if (npc.Flag(Asleep))
            {
                ledger.SetProperty(npc.Id, WokeProp, stamp, cause);
            }

            var next = Decide(npc, dangerous);
            if (next.Key == current)
            {
                continue;
            }

            var from = Game.PlaceOf(npc);
            if (TakeUp(npc, next, cause) is not { } to)
            {
                continue;
            }

            var into = Game.PlaceOf(to);
            if (sees && from == playerPlace && into != playerPlace)
            {
                left.Add(npc);
            }
            else if (sees && into == playerPlace && from != playerPlace)
            {
                came.Add(npc);
            }
        }

        Mingle(cause);
        Game.Gossip.Spread(cause);

        foreach (var npc in left.Where(n => n.Property(ActivityProp) == "shelter@home").ToList())
        {
            output.Notice($"{Subject(npc)} pulls up a collar and hurries off to get out of the {Game.Weather.At(npc.Position!.Value).Name}.");
            left.Remove(npc);
        }

        if (left.Count > 0)
        {
            output.Say(left.Count == 1
                ? $"{Subject(left[0])} {(left[0].Property(ActivityProp)?.EndsWith("@home", StringComparison.Ordinal) == true ? "heads off home" : "leaves")}."
                : $"{Text.Capitalise(Text.List(left.Select(Called)))} leave.");
        }

        if (came.Count > 0)
        {
            output.Say(came.Count == 1 ? Entrance(came[0]) : $"{Text.Capitalise(Text.List(came.Select(n => HasSeen(n) ? Called(n) : Stranger(n))))} come along.");
        }
    }
}

/// <summary>Moves NPCs through their days.</summary>
internal sealed class NpcLifeSystem : ITurnSystem
{
    public void AfterAction(GameSession game, GameOutput output, TimeSpan elapsed) => game.People.Live(output);
}
