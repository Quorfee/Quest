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

    /// <summary>The most people named one by one in a description before the rest are summed up.</summary>
    public const int CrowdSize = 5;

    /// <summary>
    /// Sentences for everyone present: alike creatures together ("Three crows are here..."), and in a
    /// crowd the people who matter by name and the rest summed up by trade.
    /// </summary>
    public IReadOnlyList<string> Presences(IReadOnlyList<Entity> beings)
    {
        var lines = new List<string>();
        var people = beings.Where(b => b.Kind == EntityKind.Npc && !b.Flag(Props.Dead)).ToList();
        var named = people.Count <= CrowdSize
            ? people
            : [.. people.Where(p => TierOf(p) != Tiers.Template || p.Flag(Props.Hostile)).Concat(people.Where(p => TierOf(p) == Tiers.Template && !p.Flag(Props.Hostile)).Take(3))];
        var herds = beings
            .Where(b => b.Kind == EntityKind.Creature && !b.Flag(Props.Dead) && !b.Flag(Props.Proper))
            .GroupBy(b => (b.Name, Doing: b.Property(Props.Doing), Hostile: b.Flag(Props.Hostile)))
            .ToDictionary(g => g.First(), g => g.Count());
        foreach (var being in beings)
        {
            if (being.Kind == EntityKind.Npc && !being.Flag(Props.Dead) && !named.Contains(being))
            {
                continue;
            }

            if (herds.TryGetValue(being, out var count) && count > 1)
            {
                var doing = being.Property(Props.Doing) is { } d ? $", {d}" : string.Empty;
                lines.Add($"{Text.Capitalise(Text.Number(count))} {Text.Plural(being.Name)} are here{doing}.");
            }
            else if (being.Kind != EntityKind.Creature || being.Flag(Props.Dead) || being.Flag(Props.Proper) || herds.ContainsKey(being))
            {
                lines.Add(Presence(being));
            }
        }

        var rest = people.Except(named).ToList();
        if (rest.Count > 0)
        {
            var trades = rest
                .GroupBy(p => p.Property(TitleProp) ?? "folk")
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key, StringComparer.Ordinal)
                .Take(3)
                .Select(g => g.Count() == 1 ? $"{Text.Article(g.Key)} {g.Key}" : Text.Plural(g.Key))
                .ToList();
            lines.Add($"{Text.Capitalise(Text.Number(rest.Count))} other {(rest.Count == 1 ? "person is" : "people are")} about here, among them {Text.List(trades)}.");
        }

        return lines;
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
