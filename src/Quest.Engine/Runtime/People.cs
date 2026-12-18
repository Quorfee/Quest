using Quest.Engine.Ledger;
using Quest.Engine.State;

namespace Quest.Engine.Runtime;

/// <summary>NPCs and creatures: how they are named and how their presence reads.</summary>
public sealed partial class PeopleService(GameSession game)
{
    public GameSession Game { get; } = game;

    public IReadOnlyList<string> Nouns(Entity being) =>
        [.. (being.Property(NounsProp)?.Split(',') ?? []).Append(being.Name.Split(' ')[^1]).Distinct()];

    public IReadOnlyList<string> Adjectives(Entity being) =>
        [.. (being.Property(AdjectivesProp)?.Split(',') ?? []).Concat(being.Name.Split(' ')[..^1]).Distinct()];

    /// <summary>"Aldric the miller is here, sweeping flour." or "A grey wolf is here."</summary>
    public string Presence(Entity being)
    {
        var name = being.Flag(Props.Proper) ? being.Name : Text.Capitalise(Game.Items.Indefinite(being));
        if (being.Flag(Props.Dead))
        {
            return $"The body of {Game.Items.Definite(being)} lies here.";
        }

        var title = being.Property(TitleProp) is { } t ? $" the {t}" : string.Empty;
        var doing = being.Property(Props.Doing) is { } d ? $", {d}" : string.Empty;
        return $"{name}{title} is here{doing}.";
    }

    /// <summary>What you see when you examine them.</summary>
    public string Describe(Entity being) =>
        being.Property(DescriptionProp) ?? $"You see nothing unusual about {Game.Items.Definite(being)}.";

    internal static readonly Quest.Engine.Core.Id DescriptionProp = Quest.Engine.Core.Id.Of("base", "description");
    internal static readonly Quest.Engine.Core.Id NounsProp = Quest.Engine.Core.Id.Of("base", "nouns");
    internal static readonly Quest.Engine.Core.Id AdjectivesProp = Quest.Engine.Core.Id.Of("base", "adjectives");
    internal static readonly Quest.Engine.Core.Id TitleProp = Quest.Engine.Core.Id.Of("base", "title");

    /// <summary>Puts the story's people and creatures into the world.</summary>
    internal void Populate(Cause cause) => PopulateCore(cause);

    partial void PopulateCore(Cause cause);
}
