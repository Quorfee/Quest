using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Parsing;
using Quest.Engine.State;
using Quest.Engine.Time;
using Quest.Engine.World;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>
/// Two-tier movement. Inside places you move room by room in a minute or so; between notable places a
/// move becomes an overland journey taking hours, walked in quarter-hour steps that the road can
/// interrupt. Night travel is quicker on the daylight but far riskier.
/// </summary>
internal sealed class MovementVerbs : IEngineModule
{
    public static readonly Id Journey = Id.Of("base", "journey");

    public void Register(HandlerRegistry registry)
    {
        registry.Register<IVerbHandler>(BuiltIns.Base("go"), new Verb(Go));
        registry.Register<IVerbHandler>(BuiltIns.Base("enter"), new Verb(Enter));
        registry.Register<IVerbHandler>(BuiltIns.Base("leave"), new Verb(Leave));
        registry.Register<IVerbHandler>(BuiltIns.Base("continue"), new Verb(Continue));
        registry.Register<IVerbHandler>(BuiltIns.Base("ride"), new Verb(Ride));
        registry.Register<IVerbHandler>(BuiltIns.Base("fares"), new Verb(Fares));
        registry.Register<IVerbHandler>(BuiltIns.Base("name"), new Verb(Name));
    }

    private static readonly string[] NameLead = ["this place", "this building", "this room", "the place", "it", "here", "as", "to", "is", "be"];

    /// <summary>"name this place the Rookery", "call it Mossgate": names a place you built or found.</summary>
    private static void Name(ActionContext c)
    {
        var game = c.Game;
        if (game.PlaceOf(c.Actor) is not { } place || c.Actor.Position is not { } at)
        {
            c.Fail("There's nowhere here to name.");
            return;
        }

        var words = (c.Frame.Topic ?? string.Empty).Trim();
        var stripped = true;
        while (stripped)
        {
            stripped = false;
            foreach (var lead in NameLead)
            {
                if (words.StartsWith(lead + " ", StringComparison.OrdinalIgnoreCase))
                {
                    words = words[(lead.Length + 1)..].TrimStart();
                    stripped = true;
                }
            }
        }

        if (words.Length == 0)
        {
            c.Fail("What do you want to call it? Try: name this place Mossgate.");
            return;
        }

        var name = string.Join(' ', words.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select((w, i) => i == 0 && w is "the" ? "the" : w is "of" or "the" or "and" ? w : char.ToUpperInvariant(w[0]) + w[1..]));
        if (!game.NamePlace(place, at, name, c.Cause($"you name {place.Name}")))
        {
            c.Fail($"This place already has a name: {place.Name}.");
            return;
        }

        game.Lexicon.Learn(name.Split(' '));
        c.Say($"From now on, this place is {name}.");
    }

    /// <summary>"ride the cart to Penford", "catch the coach to Ashwick".</summary>
    private static void Ride(ActionContext c)
    {
        var game = c.Game;
        if (c.Actor.Position is not { } at || game.Overland.SettlementAt(at) is not { } here)
        {
            c.Fail("Carts and coaches only stop in towns and villages.");
            return;
        }

        var rides = game.Transport.From(here);
        if (rides.Count == 0)
        {
            c.Fail($"Nothing stops in {here.Name} to carry passengers.");
            return;
        }

        var named = game.Transport.Named(c.Frame.Text);
        if (named.Count > 0 && !rides.Any(r => named.Contains(r.Service)))
        {
            c.Fail($"{Text.Capitalise(named[0].Name)} doesn't stop in {here.Name}.");
            return;
        }

        var to = game.Overland.Named(c.Frame.Text.Replace(here.Name, string.Empty, StringComparison.OrdinalIgnoreCase));
        if (to is null)
        {
            c.Fail($"Where to? {string.Join(' ', game.Transport.Timetable(here))}");
            return;
        }

        var options = rides.Where(r => r.To == to && (named.Count == 0 || named.Contains(r.Service))).OrderBy(r => r.Wait).ThenBy(r => r.Fare).ToList();
        if (options.Count == 0)
        {
            c.Fail(named.Count > 0
                ? $"{Text.Capitalise(named[0].Name)} doesn't go to {to.Name} from here."
                : $"Nothing goes from here to {to.Name}. You'll have to walk.");
            return;
        }

        game.Transport.Take(c, options[0]);
    }

    /// <summary>"fares", "timetable": what leaves from here, when, and for how much.</summary>
    private static void Fares(ActionContext c)
    {
        var game = c.Game;
        if (c.Actor.Position is not { } at || game.Overland.SettlementAt(at) is not { } here)
        {
            c.Fail("There's no timetable out here.");
            return;
        }

        var lines = game.Transport.Timetable(here).ToList();
        c.Say(lines.Count == 0 ? $"Nothing stops in {here.Name} to carry passengers." : string.Join(' ', lines));
    }

    /// <summary>"continue": takes up a journey that was interrupted.</summary>
    private static void Continue(ActionContext c)
    {
        var game = c.Game;
        if (game.Overland.JourneyTarget(c.Actor) is { } town)
        {
            c.Say($"You set off again for {town.Name}.");
            game.Overland.Travel(c, town);
            return;
        }

        if (c.Actor.Property(Journey) is { } journey && journey.Split('|') is [var key, _] &&
            game.Places.Find(key) is { } destination && game.PlaceOf(c.Actor) is { } here && game.Places.Route(here, destination) is { Count: > 0 } route)
        {
            c.Say($"You set off again for {destination.Name}.");
            foreach (var step in route)
            {
                var before = c.Elapsed ?? TimeSpan.Zero;
                c.Elapsed = null;
                var stopped = Traverse(c, step, quiet: step != route[^1]);
                c.Elapsed = before + (c.Elapsed ?? step.Time);
                if (stopped)
                {
                    break;
                }
            }

            return;
        }

        c.Fail("You aren't on a journey. Say where you want to go.");
    }

    private static void Go(ActionContext c)
    {
        var place = c.Game.PlaceOf(c.Actor);
        if (place is null)
        {
            c.Fail("You can't move from here.");
            return;
        }

        if (c.Frame.Direction is { } direction)
        {
            var portal = place.Exit(direction)
                ?? (direction == Direction.In ? place.Portals.FirstOrDefault(p => p.To.IsCovered) : null)
                ?? (direction == Direction.Out ? place.Portals.FirstOrDefault(p => !p.To.IsCovered) : null);
            if (portal is null)
            {
                c.Fail(c.Game.Light.CanSee(c.Actor) ? "You can't go that way." : "You blunder about in the dark but find no way through.");
                return;
            }

            Traverse(c, portal);
            return;
        }

        // "go to the inn", "go inn", "travel to the old wood".
        var phrase = c.Frame.Find("to", "towards", "into", "through") ?? c.Frame.DirectObject;
        if (phrase is null)
        {
            c.Fail("Where do you want to go?");
            return;
        }

        // A town or village far across the island: an overland journey on the island's plan.
        if (c.Game.Overland.Active && c.Game.Overland.Named(phrase.Text) is { } town &&
            c.Game.Places.Find(c.Game.Overland.Island!.Areas.First(a => a.Name == town.Name).Id.ToString()) is not { Cells.Count: > 0 })
        {
            if (!c.Game.Overland.Known(c.Actor).Contains(town))
            {
                c.Fail($"You don't know the way to {town.Name}. Signposts, and what you can see from open ground, will tell you where the roads go.");
                return;
            }

            c.Game.Overland.Travel(c, town);
            return;
        }

        var destination = FindPlace(c, phrase);
        if (destination is null)
        {
            return;
        }

        if (destination == place)
        {
            c.Fail("You're already there.");
            return;
        }

        var route = c.Game.Places.Route(place, destination);
        if (route is null || route.Count == 0)
        {
            c.Fail($"You can't see a way to get to {destination.Name} from here.");
            return;
        }

        var total = TimeSpan.Zero;
        var completed = true;
        foreach (var step in route)
        {
            var before = c.Elapsed ?? TimeSpan.Zero;
            c.Elapsed = null;
            var stopped = Traverse(c, step, quiet: route.Count > 1 || step != route[^1]);
            total = before + (c.Elapsed ?? step.Time);
            c.Elapsed = total;
            if (stopped)
            {
                completed = false;
                break;
            }
        }

        if (completed && route.Count > 1)
        {
            var via = route.Take(route.Count - 1).Select(p => p.To.Name).Distinct().ToList();
            c.Say($"You make your way by {Text.List(via)} to {destination.Name}, {Span(total)} on foot.");
        }
    }

    /// <summary>"a minute", "about 20 minutes", "about two hours".</summary>
    internal static string Span(TimeSpan time) => time.TotalMinutes switch
    {
        < 1.5 => "a minute",
        < 50 => $"about {Math.Round(time.TotalMinutes)} minutes",
        < 75 => "about an hour",
        _ => FormattableString.Invariant($"about {Math.Round(time.TotalHours * 2) / 2:0.#} hours"),
    };

    private static void Enter(ActionContext c)
    {
        var place = c.Game.PlaceOf(c.Actor);
        if (place is null)
        {
            c.Fail("There's nothing to enter.");
            return;
        }

        if (c.Frame.DirectObject is { } phrase)
        {
            var target = FindPlace(c, phrase);
            if (target is null)
            {
                return;
            }

            var portal = place.Portals.FirstOrDefault(p => p.To == target);
            if (portal is null)
            {
                c.Fail($"You can't get into {target.Name} from here.");
                return;
            }

            Traverse(c, portal);
            return;
        }

        var inward = place.Portals.Where(p => p.To.IsCovered).ToList();
        if (inward.Count == 1)
        {
            Traverse(c, inward[0]);
        }
        else
        {
            c.Fail(inward.Count == 0 ? "There's nowhere to go in from here." : $"Enter which: {Text.List(inward.Select(p => p.To.Name))}?");
        }
    }

    private static void Leave(ActionContext c)
    {
        var place = c.Game.PlaceOf(c.Actor);
        if (place is null || !place.IsCovered)
        {
            c.Fail("You're already out in the open.");
            return;
        }

        var outward = place.Portals.FirstOrDefault(p => !p.To.IsCovered) ?? (place.Portals.Count > 0 ? place.Portals[0] : null);
        if (outward is null)
        {
            c.Fail("There's no way out.");
            return;
        }

        Traverse(c, outward);
    }

    /// <summary>Moves through a portal. Returns true if the journey was interrupted.</summary>
    internal static bool Traverse(ActionContext c, Portal portal, bool quiet = false)
    {
        var game = c.Game;
        if (game.Doors.DoorOn(portal) is { } door && !door.Flag(Props.Open))
        {
            var name = game.Items.Definite(door);
            if (game.Doors.IsLocked(door))
            {
                c.Fail($"{Text.Capitalise(name)} is locked.");
                return true;
            }

            c.Ledger.SetFlag(door.Id, Props.Open, true, c.Cause($"you open {name}"));
            c.Say($"You open {name}.");
        }

        var overland = portal.Time >= TimeSpan.FromMinutes(30) || portal.To.Tier == TravelTier.Overland || portal.From.Tier == TravelTier.Overland;
        if (!overland)
        {
            Arrive(c, portal, portal.Time);
            return false;
        }

        // An overland journey: quarter-hour steps, each with a chance of something happening on the road.
        game.Ledger.SetTier(TravelTier.Overland, c.Cause("setting out"));
        var step = game.Clock.Timing.OverlandStep;
        var elapsed = TimeSpan.Zero;
        var night = false;
        var definitions = new[] { portal.To, portal.From }
            .Select(p => p.Area is null ? null : game.Content.Places.GetValueOrDefault(p.Area.Id))
            .Where(d => d is not null)
            .ToList();
        while (elapsed < portal.Time)
        {
            var chunk = portal.Time - elapsed < step ? portal.Time - elapsed : step;
            elapsed += chunk;
            var when = game.Clock.Now + elapsed;
            night = game.Clock.Daylight.DaylightAt(when) < 0.2;
            var encounters = definitions.SelectMany(d => d!.Encounters).Where(e => !e.NightOnly || night).ToList();
            foreach (var encounter in encounters)
            {
                var chance = encounter.Chance * chunk.TotalHours * (night ? 3 : 1);
                if (game.Random.NextDouble() < chance)
                {
                    c.Elapsed = elapsed;
                    var half = elapsed.TotalMinutes / portal.Time.TotalMinutes < 0.5 ? "Not far" : "Well";
                    c.Output.Notice($"{half} along the way to {portal.To.Name}, {Lower(encounter.Text)}");
                    if (!encounter.Creature.IsEmpty)
                    {
                        game.People.SpawnCreature(encounter.Creature, portal.Cell, c.Cause("an encounter on the road"));
                    }

                    game.Ledger.SetPosition(c.Actor.Id, portal.Cell, c.Cause("travel is interrupted"));
                    game.Ledger.SetProperty(c.Actor.Id, Journey, $"{portal.To.Key}|{(portal.Time - elapsed).TotalMinutes.ToString(CultureInfo.InvariantCulture)}", c.Cause("travel is interrupted"));
                    return true;
                }
            }
        }

        if (!quiet)
        {
            var hours = portal.Time.TotalHours;
            var span = hours >= 1.5 ? $"{Math.Round(hours)} hours" : hours >= 0.75 ? "an hour" : "half an hour";
            c.Output.Add(OutputKind.Message, night
                ? $"You press on through the dark, and after {span} reach {portal.To.Name}."
                : $"You walk for {span} and reach {portal.To.Name}.");
        }

        Arrive(c, portal, portal.Time);
        return false;
    }

    private static void Arrive(ActionContext c, Portal portal, TimeSpan time)
    {
        var game = c.Game;
        var arrival = portal.Arrival;
        if (!portal.To.Contains(arrival))
        {
            arrival = portal.To.Cells.Count > 0 ? Place.NearestTo(portal.To.Cells, arrival) : portal.To.Anchor;
        }

        game.Ledger.SetPosition(c.Actor.Id, arrival, c.Cause($"you go {portal.Direction.Name()}"));
        game.Ledger.SetProperty(c.Actor.Id, Journey, null, c.Cause("you arrive"));
        game.Ledger.SetTier(portal.To.Tier, c.Cause($"you reach {portal.To.Name}"));
        c.Elapsed = time;
    }

    /// <summary>Finds a place by name among those you can see or have been to.</summary>
    private static Place? FindPlace(ActionContext c, NounPhrase phrase)
    {
        var game = c.Game;
        var known = game.Places.Places
            .Where(p => p.Cells.Count > 0 && (game.HasVisited(p) || game.VisiblePlaces(c.Actor).Contains(p) || p.Area is not null))
            .Select(p => new Referent($"p{p.Key}", p.Name, [.. (p.Area?.Nouns ?? []).Append(p.Name.Split(' ')[^1])], p.Name.Split(' '))
            {
                Salience = game.HasVisited(p) ? 1 : 0,
            })
            .ToList();
        switch (game.Resolver.Resolve(phrase, known))
        {
            case Resolution.Found { Referents: [var one] }:
                return game.Places.Find(one.Key[1..]);
            case Resolution.Found:
                c.Fail("You can only go to one place at a time.");
                return null;
            case Resolution.Ambiguous ambiguous:
                c.Ask(ambiguous, phrase);
                return null;
            default:
                c.Fail($"You don't know of anywhere called {phrase.Text}.");
                return null;
        }
    }

    private static string Lower(string text) => text.Length > 0 ? char.ToLowerInvariant(text[0]) + text[1..] : text;
}
