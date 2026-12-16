using Quest.Engine.Core;

namespace Quest.Engine.Tests.Core;

public class EventBusTests
{
    private sealed record Rang(int N) : GameEvent;

    private sealed record Echoed(int N) : GameEvent;

    [Fact]
    public void Delivers_to_subscribers_of_the_type_and_its_base_types()
    {
        var bus = new EventBus();
        var typed = new List<int>();
        var all = new List<GameEvent>();
        bus.Subscribe<Rang>(e => typed.Add(e.N));
        bus.Subscribe<GameEvent>(all.Add);

        bus.Publish(new Rang(1));
        bus.Publish(new Echoed(2));

        Assert.Equal([1], typed);
        Assert.Equal(2, all.Count);
    }

    [Fact]
    public void Events_raised_during_dispatch_are_queued_until_the_current_event_finishes()
    {
        var bus = new EventBus();
        var log = new List<string>();
        bus.Subscribe<Rang>(e =>
        {
            log.Add($"rang {e.N} start");
            bus.Publish(new Echoed(e.N));
            log.Add($"rang {e.N} end");
        });
        bus.Subscribe<Echoed>(e => log.Add($"echo {e.N}"));

        bus.Publish(new Rang(7));

        Assert.Equal(["rang 7 start", "rang 7 end", "echo 7"], log);
    }

    [Fact]
    public void Disposing_a_subscription_stops_delivery()
    {
        var bus = new EventBus();
        var count = 0;
        var subscription = bus.Subscribe<Rang>(_ => count++);

        bus.Publish(new Rang(1));
        subscription.Dispose();
        bus.Publish(new Rang(2));

        Assert.Equal(1, count);
    }

    [Fact]
    public void A_throwing_handler_does_not_leave_the_bus_stuck()
    {
        var bus = new EventBus();
        var delivered = 0;
        var subscription = bus.Subscribe<Rang>(_ => throw new InvalidOperationException("boom"));

        Assert.Throws<InvalidOperationException>(() => bus.Publish(new Rang(1)));
        subscription.Dispose();
        bus.Subscribe<Rang>(_ => delivered++);
        bus.Publish(new Rang(2));

        Assert.Equal(1, delivered);
    }
}
