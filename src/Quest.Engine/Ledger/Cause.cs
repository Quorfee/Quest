using Quest.Engine.Core;
using Quest.Engine.State;
using Quest.Engine.Time;

namespace Quest.Engine.Ledger;

/// <summary>
/// Why something changed, in words the narrator can use ("your cloak is soaked from the river
/// crossing"), plus an optional machine-readable kind and the entity responsible.
/// </summary>
public sealed record Cause(string Text, Id Kind = default, EntityId Agent = default)
{
    public static Cause Of(string text) => new(text);

    public override string ToString() => Text;
}

public enum DurationKind
{
    Permanent,
    Timed,
    Conditional,
}

/// <summary>How long a ledger entry's effect lasts: for ever, until a time, or while a condition holds.</summary>
public readonly record struct Duration(DurationKind Kind, GameTime Until = default, Id Condition = default)
{
    public static Duration Permanent => new(DurationKind.Permanent);

    public static Duration UntilTime(GameTime until) => new(DurationKind.Timed, until);

    public static Duration For(GameTime now, TimeSpan span) => new(DurationKind.Timed, now + span);

    /// <summary>Active while the named condition handler says so, for the entity the modifier is on.</summary>
    public static Duration While(Id condition) => new(DurationKind.Conditional, Condition: condition);

    public bool HasExpired(GameTime now) => Kind == DurationKind.Timed && now >= Until;

    public override string ToString() => Kind switch
    {
        DurationKind.Timed => $"until {Until}",
        DurationKind.Conditional => $"while {Condition}",
        _ => "permanent",
    };
}

/// <summary>A named rule that is true or false for an entity right now ("outdoors", "wet").</summary>
public interface IConditionHandler
{
    bool IsMet(WorldState world, EntityId subject);
}
