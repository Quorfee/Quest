using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Time;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>
/// Paid travel on an island: carriers' carts to the next village, stage coaches between towns and
/// cities. Each service is pack data (where it stops, its fare per cell of road, its pace and its
/// departures). A ride passes game time like walking, only quicker and dearer; fellow passengers
/// talk, and what they name, and every settlement passed, becomes known.
/// </summary>
public sealed class Transport(GameSession game)
{
    /// <summary>A ride on offer from here.</summary>
    public sealed record Ride(TransportDefinition Service, Settlement To, IReadOnlyList<PlanCell> Route, double Fare, TimeSpan Wait);

    private static string KindName(Settlement s) => s.Kind.ToString().ToLowerInvariant();

    /// <summary>Every ride leaving the settlement the actor is in.</summary>
    public IReadOnlyList<Ride> From(Settlement here)
    {
        var overland = game.Overland;
        if (overland.Island is not { } island)
        {
            return [];
        }

        var rides = new List<Ride>();
        foreach (var service in game.Content.Transport.Values.OrderBy(t => t.Id))
        {
            if (!service.Serves.Contains(KindName(here)))
            {
                continue;
            }

            var stops = service.NextStopOnly ? overland.Signposted(here) : island.Plan.Settlements.Where(s => s != here);
            foreach (var to in stops.Where(s => service.Serves.Contains(KindName(s))))
            {
                if (overland.RoadRoute(here.Cell, to.Cell) is { Count: > 1 } route)
                {
                    var fare = Math.Max(1, Math.Ceiling(service.Fare * (route.Count - 1)));
                    rides.Add(new Ride(service, to, route, fare, Wait(service)));
                }
            }
        }

        return rides;
    }

    /// <summary>Time until the service next leaves.</summary>
    public TimeSpan Wait(TransportDefinition service)
    {
        var hour = game.Clock.Now.HourOfDay;
        var waits = service.Departs.Select(d => d >= hour ? d - hour : d + 24 - hour).DefaultIfEmpty(0);
        return TimeSpan.FromHours(waits.Min());
    }

    /// <summary>The services named in what the player typed: "cart", "the coach".</summary>
    public IReadOnlyList<TransportDefinition> Named(string text) =>
        [.. game.Content.Transport.Values.Where(t => t.Nouns.Append(t.Name).Any(n => text.Contains(n, StringComparison.OrdinalIgnoreCase)))];

    /// <summary>Takes a ride: pays, waits for the departure, travels and arrives.</summary>
    public void Take(ActionContext c, Ride ride)
    {
        var island = game.Overland.Island!;
        var plan = island.Plan;
        var name = ride.Service.Name;
        if (!game.Purse.Pay(c.Actor, ride.Fare, c.Cause($"you pay for {name}")))
        {
            c.Fail($"The fare to {ride.To.Name} is {game.Purse.Describe(ride.Fare)}, and you have only {game.Purse.Describe(game.Purse.Total(c.Actor))}.");
            return;
        }

        var waited = ride.Wait < TimeSpan.FromMinutes(5)
            ? $"You pay {game.Purse.Describe(ride.Fare)} and climb aboard {name} just as it leaves."
            : $"You pay {game.Purse.Describe(ride.Fare)} and wait {Verbs.MovementVerbs.Span(ride.Wait)} for {name} to leave.";
        c.Say(waited);

        var time = TimeSpan.Zero;
        for (var i = 0; i + 1 < ride.Route.Count; i++)
        {
            time += TimeSpan.FromMinutes(plan.Definition.MinutesPerCell * game.Overland.Cost(ride.Route[i], ride.Route[i + 1]) * ride.Service.Pace);
        }

        // A sight from the road, and talk from a fellow passenger.
        var sights = game.Content.TravelEvents.Values
            .Where(e => e.Road != false && !e.Stop && e.Creature.IsEmpty && e.Night != true && e.Biomes.Count == 0 && e.Weather.Count == 0)
            .OrderBy(e => e.Id)
            .ToList();
        if (sights.Count > 0 && game.Random.NextDouble() < 0.6)
        {
            c.Say(sights[game.Random.Next(sights.Count)].Text);
        }

        var learned = new List<Settlement>();
        if (ride.Service.Passengers.Count > 0 && ride.Service.Rumours.Count > 0)
        {
            var known = game.Overland.Known(c.Actor);
            var unknown = plan.Settlements.Where(s => !known.Contains(s) && s != ride.To).OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
            var subject = unknown.Count > 0 ? unknown[game.Random.Next(unknown.Count)] : plan.Settlements[game.Random.Next(plan.Settlements.Count)];
            var who = ride.Service.Passengers[game.Random.Next(ride.Service.Passengers.Count)];
            var rumour = ride.Service.Rumours[game.Random.Next(ride.Service.Rumours.Count)].Replace("{town}", subject.Name, StringComparison.Ordinal);
            c.Say($"Your fellow passenger, {who}, passes the time with talk. \"{rumour}\"");
            if (ride.Service.Rumours.Any(r => r.Contains("{town}", StringComparison.Ordinal)))
            {
                learned.Add(subject);
            }
        }

        // Every settlement on the way is now known.
        learned.AddRange(plan.Settlements.Where(s => ride.Route.Contains(s.Cell)));
        learned.AddRange(game.Overland.Signposted(ride.To));

        var arrive = game.Clock.Now + ride.Wait + time;
        var dark = game.Clock.Daylight.DaylightAt(arrive) < 0.2;
        c.Say(dark
            ? $"After {Verbs.MovementVerbs.Span(time)} on the road, {name} sets you down in {ride.To.Name} in the dark."
            : $"After {Verbs.MovementVerbs.Span(time)} on the road, {name} sets you down in {ride.To.Name}.");
        var cause = c.Cause($"you ride to {ride.To.Name}");
        game.Ledger.SetPosition(c.Actor.Id, island.StartIn(ride.To), cause);
        game.Ledger.SetProperty(c.Actor.Id, Verbs.MovementVerbs.Journey, null, cause);
        game.Ledger.SetTier(TravelTier.Room, cause);
        game.Overland.Learn(c.Actor, learned.Append(ride.To), cause);
        c.Elapsed = ride.Wait + time;
    }

    /// <summary>"The carrier's cart leaves at 7 and 13 for Penford (3 copper) and Morford (5 copper)."</summary>
    public IEnumerable<string> Timetable(Settlement here)
    {
        foreach (var group in From(here).GroupBy(r => r.Service))
        {
            var times = Text.List(group.Key.Departs.Order().Select(h => $"{h:00}:00"));
            var stops = group.OrderBy(r => r.Fare).Take(6).Select(r => $"{r.To.Name} ({game.Purse.Describe(r.Fare)})").ToList();
            var more = group.Count() > stops.Count ? $", and {group.Count() - stops.Count} more" : string.Empty;
            yield return $"{Text.Capitalise(group.Key.Name)} leaves at {times} for {Text.List(stops)}{more}.";
        }
    }
}
