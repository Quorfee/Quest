using Quest.Engine.Core;

namespace Quest.Engine.Tests.Core;

public class HandlerRegistryTests
{
    private interface IGreeter
    {
        string Greet();
    }

    private sealed class Greeter(string text) : IGreeter
    {
        public string Greet() => text;
    }

    private static readonly Id Hello = Id.Parse("base:hello");

    [Fact]
    public void Resolves_a_registered_handler_by_kind_and_name()
    {
        var registry = new HandlerRegistry();
        registry.Register<IGreeter>(Hello, new Greeter("hi"));

        Assert.Equal("hi", registry.Resolve<IGreeter>(Hello).Greet());
        Assert.True(registry.Contains<IGreeter>(Hello));
        Assert.Equal("engine", registry.SourceOf<IGreeter>(Hello));
    }

    [Fact]
    public void Registering_the_same_name_twice_is_a_conflict()
    {
        var registry = new HandlerRegistry();
        registry.Register<IGreeter>(Hello, new Greeter("hi"));

        var ex = Assert.Throws<HandlerConflictException>(() => registry.Register<IGreeter>(Hello, new Greeter("yo"), "village"));
        Assert.Contains("engine", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Override_replaces_deliberately_and_returns_the_previous_handler()
    {
        var registry = new HandlerRegistry();
        var original = new Greeter("hi");
        registry.Register<IGreeter>(Hello, original);

        var replaced = registry.Override<IGreeter>(Hello, new Greeter("yo"), "village");

        Assert.Same(original, replaced);
        Assert.Equal("yo", registry.Resolve<IGreeter>(Hello).Greet());
        Assert.Equal("village", registry.SourceOf<IGreeter>(Hello));
    }

    [Fact]
    public void Override_of_a_missing_handler_fails() =>
        Assert.Throws<HandlerNotFoundException>(() => new HandlerRegistry().Override<IGreeter>(Hello, new Greeter("x"), "p"));

    [Fact]
    public void Kinds_are_separate_namespaces()
    {
        var registry = new HandlerRegistry();
        registry.Register<IGreeter>(Hello, new Greeter("hi"));
        registry.Register<object>(Hello, new object());

        Assert.Single(registry.NamesOf<IGreeter>());
        Assert.False(registry.TryResolve<IDisposable>(Hello, out _));
        Assert.Throws<HandlerNotFoundException>(() => registry.Resolve<IDisposable>(Hello));
    }

    [Fact]
    public void Modules_register_through_the_same_path()
    {
        var registry = new HandlerRegistry();
        IEngineModule module = new GreeterModule();
        module.Register(registry);

        Assert.Equal([Id.Parse("base:a"), Id.Parse("base:b")], registry.NamesOf<IGreeter>());
    }

    private sealed class GreeterModule : IEngineModule
    {
        public void Register(HandlerRegistry registry)
        {
            registry.Register<IGreeter>(Id.Parse("base:b"), new Greeter("b"));
            registry.Register<IGreeter>(Id.Parse("base:a"), new Greeter("a"));
        }
    }
}
