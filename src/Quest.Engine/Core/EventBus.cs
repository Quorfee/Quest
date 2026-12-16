namespace Quest.Engine.Core;

/// <summary>Something that happened in the world. Subscribers can listen for a type or any base type.</summary>
public abstract record GameEvent;

/// <summary>
/// Synchronous publish and subscribe for world events. Events published while another event is
/// being dispatched are queued and delivered afterwards, in order, so handlers never see a
/// half-finished cascade and the outcome is deterministic.
/// </summary>
public sealed class EventBus
{
    private readonly List<Subscription> _subscriptions = [];
    private readonly Queue<GameEvent> _queue = new();
    private bool _dispatching;

    public IDisposable Subscribe<TEvent>(Action<TEvent> handler)
        where TEvent : GameEvent
    {
        ArgumentNullException.ThrowIfNull(handler);
        var subscription = new Subscription(this, typeof(TEvent), e => handler((TEvent)e));
        _subscriptions.Add(subscription);
        return subscription;
    }

    public void Publish(GameEvent gameEvent)
    {
        ArgumentNullException.ThrowIfNull(gameEvent);
        _queue.Enqueue(gameEvent);
        if (_dispatching)
        {
            return;
        }

        _dispatching = true;
        try
        {
            while (_queue.TryDequeue(out var next))
            {
                // Snapshot so a handler can unsubscribe (or subscribe) safely mid-dispatch.
                foreach (var subscription in _subscriptions.ToArray())
                {
                    if (subscription.Active && subscription.EventType.IsInstanceOfType(next))
                    {
                        subscription.Invoke(next);
                    }
                }
            }
        }
        finally
        {
            _queue.Clear();
            _dispatching = false;
        }
    }

    private sealed class Subscription(EventBus bus, Type eventType, Action<GameEvent> invoke) : IDisposable
    {
        public Type EventType { get; } = eventType;

        public bool Active { get; private set; } = true;

        public void Invoke(GameEvent gameEvent) => invoke(gameEvent);

        public void Dispose()
        {
            if (Active)
            {
                Active = false;
                bus._subscriptions.Remove(this);
            }
        }
    }
}
