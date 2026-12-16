namespace Quest.Engine.State;

/// <summary>Identifies one thing in a running world: the player, an NPC, an item, a place.</summary>
public readonly record struct EntityId(long Value)
{
    public static EntityId None => default;

    public bool IsNone => Value == 0;

    public override string ToString() => IsNone ? "none" : $"#{Value}";
}
