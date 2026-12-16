using System.Diagnostics.CodeAnalysis;

namespace Quest.Engine.Core;

/// <summary>
/// The one place behaviour is looked up. Verbs, events, effects, conditions, combat rules and
/// save policies are handlers registered under a namespaced name; pack data refers to those
/// names and never to engine switches. The engine's own behaviours register here too, so the
/// extension path a V2 script host will use is exercised from day one.
/// </summary>
public sealed class HandlerRegistry
{
    private readonly Dictionary<(Type Kind, Id Name), Registration> _handlers = [];

    /// <summary>Registers a handler. Registering the same kind and name twice is an error.</summary>
    /// <typeparam name="THandler">The handler kind, usually an interface such as <c>IVerbHandler</c>.</typeparam>
    public void Register<THandler>(Id name, THandler handler, string source = "engine")
        where THandler : class
    {
        ArgumentNullException.ThrowIfNull(handler);
        var key = (typeof(THandler), name);
        if (_handlers.TryGetValue(key, out var existing))
        {
            throw new HandlerConflictException(
                $"{KindName(typeof(THandler))} handler '{name}' is already registered by {existing.Source}; " +
                $"{source} must override it explicitly.");
        }

        _handlers[key] = new Registration(handler, source);
    }

    /// <summary>Deliberately replaces an existing handler, returning the one it replaced.</summary>
    public THandler Override<THandler>(Id name, THandler handler, string source)
        where THandler : class
    {
        ArgumentNullException.ThrowIfNull(handler);
        var key = (typeof(THandler), name);
        if (!_handlers.TryGetValue(key, out var existing))
        {
            throw new HandlerNotFoundException($"Cannot override {KindName(typeof(THandler))} handler '{name}': nothing is registered under that name.");
        }

        _handlers[key] = new Registration(handler, source);
        return (THandler)existing.Handler;
    }

    public THandler Resolve<THandler>(Id name)
        where THandler : class =>
        TryResolve<THandler>(name, out var handler)
            ? handler
            : throw new HandlerNotFoundException($"No {KindName(typeof(THandler))} handler is registered as '{name}'.");

    public bool TryResolve<THandler>(Id name, [NotNullWhen(true)] out THandler? handler)
        where THandler : class
    {
        if (_handlers.TryGetValue((typeof(THandler), name), out var registration))
        {
            handler = (THandler)registration.Handler;
            return true;
        }

        handler = null;
        return false;
    }

    public bool Contains<THandler>(Id name)
        where THandler : class => _handlers.ContainsKey((typeof(THandler), name));

    /// <summary>The names registered for one kind of handler, in a stable order.</summary>
    public IReadOnlyList<Id> NamesOf<THandler>()
        where THandler : class =>
        [.. _handlers.Keys.Where(k => k.Kind == typeof(THandler)).Select(k => k.Name).Order()];

    /// <summary>Who registered a handler: <c>engine</c>, or a pack id.</summary>
    public string SourceOf<THandler>(Id name)
        where THandler : class => _handlers[(typeof(THandler), name)].Source;

    private static string KindName(Type kind) =>
        kind.IsInterface && kind.Name.StartsWith('I') ? kind.Name[1..] : kind.Name;

    private sealed record Registration(object Handler, string Source);
}

/// <summary>A group of built-in handlers that register together.</summary>
public interface IEngineModule
{
    void Register(HandlerRegistry registry);
}

public sealed class HandlerConflictException(string message) : InvalidOperationException(message);

public sealed class HandlerNotFoundException(string message) : KeyNotFoundException(message);
