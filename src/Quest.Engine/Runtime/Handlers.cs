using Quest.Engine.Core;
using Quest.Engine.State;

namespace Quest.Engine.Runtime;

/// <summary>Carries out a verb. Verbs in pack data name their handler; the engine's own register like any other.</summary>
public interface IVerbHandler
{
    void Execute(ActionContext context);
}

/// <summary>
/// An item behaviour (edible, wearable, container, light source...). Verbs offer themselves to each
/// behaviour an item has; a behaviour that handles the verb returns true.
/// </summary>
public interface IItemBehaviour
{
    bool Handle(Id verb, ItemContext context);
}

/// <summary>An item, the behaviour's parameters from pack data, and the action it is part of.</summary>
public sealed record ItemContext(ActionContext Action, Entity Item, IReadOnlyDictionary<string, string> Parameters)
{
    public string? Get(string key) => Parameters.GetValueOrDefault(key);

    public double Number(string key, double fallback = 0) =>
        Parameters.TryGetValue(key, out var text) && double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
}

/// <summary>A combat rule set. Packs choose one with the <c>combat</c> setting.</summary>
public interface ICombatHandler
{
    void Attack(ActionContext context, Entity attacker, Entity defender, Entity? weapon);
}

/// <summary>When saving is allowed. Packs choose with the <c>save-policy</c> setting.</summary>
public interface ISavePolicy
{
    /// <summary>Null if saving is allowed now, otherwise the reason it isn't.</summary>
    string? WhyNot(GameSession game);
}

/// <summary>Something that runs after every action that takes time: weather, hunger, creatures, quests.</summary>
public interface ITurnSystem
{
    void AfterAction(GameSession game, GameOutput output, TimeSpan elapsed);
}
