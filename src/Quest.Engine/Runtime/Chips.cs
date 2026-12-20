using Quest.Engine.Content;
using Quest.Engine.Parsing;
using Quest.Engine.State;

namespace Quest.Engine.Runtime;

/// <summary>What a chip stands for, so a front end can lay chips out and colour them.</summary>
public enum ChipKind
{
    /// <summary>A command on its own: look, inventory, wait.</summary>
    Action,

    /// <summary>A way out: go north.</summary>
    Direction,

    /// <summary>Something you can see or carry. Tapping it offers <see cref="Chips.VerbsFor"/>.</summary>
    Thing,

    /// <summary>A command about a thing: take the lamp.</summary>
    Verb,

    /// <summary>Something to ask a person about.</summary>
    Topic,
}

/// <summary>
/// One button on a touch screen. <see cref="Command"/> is exactly what a player could have typed, so a
/// chip goes through the parser like any other line and builds the same frame. A chip with
/// <see cref="Then"/> needs a second thing first ("unlock the door" then "with the iron key").
/// </summary>
public sealed record Chip(string Label, string Command, ChipKind Kind)
{
    /// <summary>For a thing: the scope key to pass to <see cref="Chips.VerbsFor"/> and <see cref="Chips.Topics"/>.</summary>
    public string? Key { get; init; }

    /// <summary>The tags the thing has (carried, door, edible...), for front ends that want them.</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>The ways to finish this command, when it wants a second thing.</summary>
    public IReadOnlyList<Chip> Then { get; init; } = [];
}

/// <summary>
/// Builds chips from the parser's own data: the quick verbs, the exits, the things in scope, and
/// for each thing the verbs whose <see cref="VerbDefinition.For"/> tags it matches. Packs choose which
/// verbs show for what, so new verbs and item behaviours get chips without front-end changes.
/// </summary>
public sealed class Chips(GameSession game)
{
    /// <summary>The most topic tiles offered for one person.</summary>
    public const int MaxTopics = 12;

    // Features worth a chip: things to go to or look at, not the walls, floor and ceiling of every room.
    private static readonly HashSet<string> ChipFeatures = ["tree", "wood", "bridge", "hill", "river", "pond", "well", "tower", "boat", "structure"];

    /// <summary>Quick verbs that make sense right now, then the exits.</summary>
    public IReadOnlyList<Chip> Actions()
    {
        var chips = new List<Chip>();
        foreach (var verb in OrderedVerbs().Where(v => v.Quick && Useful(v)))
        {
            var word = verb.Words[0];
            chips.Add(new Chip(Capital(word), word, ChipKind.Action));
        }

        if (game.CurrentPlace is { } place && game.Light.CanSee(game.Player))
        {
            foreach (var direction in place.Portals.Select(p => p.Direction).Distinct().Order())
            {
                chips.Add(new Chip(Capital(direction.Name()), $"go {direction.Name()}", ChipKind.Direction));
            }
        }

        return chips;
    }

    /// <summary>The things in scope worth a chip: what you carry, what is here, people, doors and features. One chip per name.</summary>
    public IReadOnlyList<Chip> Things() =>
        Referents()
            .GroupBy(r => r.Referent.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Select(r => new Chip(Capital(r.Referent.Name), r.Referent.Name, ChipKind.Thing) { Key = r.Referent.Key, Tags = r.Tags })
            .ToList();

    /// <summary>The verbs offered for one thing, each a full command or with <see cref="Chip.Then"/> to finish it.</summary>
    public IReadOnlyList<Chip> VerbsFor(string key)
    {
        var all = Referents();
        var thing = all.FirstOrDefault(r => r.Referent.Key == key);
        if (thing.Referent is null)
        {
            return [];
        }

        var chips = new List<Chip>();
        foreach (var verb in OrderedVerbs().Where(v => Matches(v.For, thing.Tags)))
        {
            var word = verb.Words[0];
            var command = $"{word} {Noun(thing.Referent)}";
            var then = verb.With is null
                ? []
                : all.Where(r => r.Referent.Key != key && Matches(verb.WithFor, r.Tags))
                    .GroupBy(r => r.Referent.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(g => g.First())
                    .Select(r => new Chip($"{Capital(verb.With)} {r.Referent.Name}", $"{command} {verb.With} {Noun(r.Referent)}", ChipKind.Verb))
                    .ToList();
            chips.Add(new Chip(Capital(word), command, ChipKind.Verb) { Then = then });
        }

        return chips;
    }

    /// <summary>
    /// The talk menu as tiles: the same intents "talk to" offers (a drink, the news, a compliment,
    /// an insult, goodbye), each tapping the command that says it.
    /// </summary>
    public IReadOnlyList<Chip> Talk(string key)
    {
        var thing = Referents().FirstOrDefault(r => r.Referent.Key == key);
        if (thing.Referent is null || game.World.Find(thing.Referent.Entity) is not { Kind: EntityKind.Npc } npc)
        {
            return [];
        }

        return [.. game.Talk.Options(npc)
            .Where(o => o.Command is not null && o.Intent != "knowledge")
            .Select(o => new Chip(o.Line, o.Command!, ChipKind.Topic))];
    }

    /// <summary>Topic tiles for a person: what they are known for first, then themselves, the people and places they know.</summary>
    public IReadOnlyList<Chip> Topics(string key)
    {
        var thing = Referents().FirstOrDefault(r => r.Referent.Key == key);
        if (thing.Referent is null || game.World.Find(thing.Referent.Entity) is not { Kind: EntityKind.Npc } npc)
        {
            return [];
        }

        var name = Noun(thing.Referent);
        return game.Conversation.KnowledgeOf(npc)
            .Where(k => k.Keywords.Count > 0)
            .OrderBy(k => Rank(k.Topic))
            .Select(k => (Label: Label(k), Keyword: k.Keywords[0]))
            .DistinctBy(t => t.Label, StringComparer.OrdinalIgnoreCase)
            .Take(MaxTopics)
            .Select(t => new Chip(t.Label, $"ask {name} about {t.Keyword}", ChipKind.Topic))
            .ToList();

        string Label(KnowledgeDefinition k) =>
            k.Topic == "self" ? "Themselves"
            : k.Topic.StartsWith("person-", StringComparison.Ordinal) && long.TryParse(k.Topic["person-".Length..], out var id) && game.World.Find(new EntityId(id)) is { } other ? other.Name
            : k.Topic.StartsWith("place-", StringComparison.Ordinal) && game.Content.Places.Values.FirstOrDefault(p => $"place-{p.Id.Name}" == k.Topic) is { } place ? Capital(place.Name)
            : Capital(k.Keywords[0]);

        static int Rank(string topic) =>
            topic.StartsWith("person-", StringComparison.Ordinal) ? 2
            : topic.StartsWith("place-", StringComparison.Ordinal) ? 3
            : topic == "self" ? 1
            : 0;
    }

    private IEnumerable<VerbDefinition> OrderedVerbs() =>
        // Pack order, so a story's own verbs follow the base ones.
        game.Content.Verbs.Values.Where(v => v.Words.Count > 0);

    private bool Useful(VerbDefinition verb) => verb.Id.Name switch
    {
        "continue" => game.Player.Property(Verbs.MovementVerbs.Journey) is not null,
        "fares" => game.Player.Position is { } p && game.Overland.SettlementAt(p) is { } here && game.Transport.From(here).Count > 0,
        "wares" => game.CurrentPlace is { } shop && game.BeingsIn(shop).Any(b => b.Kind == EntityKind.Npc && !b.Flag(Props.Dead) && !b.Flag(PeopleService.Asleep) && game.Market.IsShop(b)),
        _ => true,
    };

    private List<(Referent Referent, IReadOnlyList<string> Tags)> Referents()
    {
        var worthy = game.CurrentPlace is { } place
            ? game.FeaturesOf(place).Where(f => ChipFeatures.Contains(f.Kind.Name)).Select(f => $"f{f.Key}").ToHashSet(StringComparer.Ordinal)
            : [];
        return game.Scope.Build(game.Player)
            .Where(r => !r.Key.StartsWith('p') && (!r.Key.StartsWith('f') || worthy.Contains(r.Key)))
            .OrderByDescending(r => r.Salience)
            .Select(r => (r, (IReadOnlyList<string>)Tags(r)))
            .ToList();
    }

    private List<string> Tags(Referent referent)
    {
        var tags = new List<string> { "any" };
        if (referent.Key.StartsWith('f'))
        {
            tags.Add("feature");
            return tags;
        }

        if (game.World.Find(referent.Entity) is not { } entity)
        {
            return tags;
        }

        switch (entity.Kind)
        {
            case EntityKind.Npc:
                tags.Add("person");
                return tags;
            case EntityKind.Creature:
                tags.Add("creature");
                return tags;
        }

        var items = game.Items;
        var carried = items.IsCarriedBy(entity, game.Player);
        tags.Add(carried ? "carried" : "here");
        if (!carried && items.Definition(entity)?.Portable != false && !game.Doors.IsDoor(entity))
        {
            tags.Add("takeable");
        }

        if (entity.Flag(Props.Worn))
        {
            tags.Add("worn");
        }

        if (items.Definition(entity) is { } definition)
        {
            foreach (var behaviour in definition.Behaviours.Keys)
            {
                // Something already worn isn't offered for wearing again.
                if (behaviour != "wearable" || !entity.Flag(Props.Worn))
                {
                    tags.Add(behaviour);
                }
            }

            if (definition.Behaviours.ContainsKey("light-source"))
            {
                tags.Add(entity.Flag(Props.Lit) ? "lit" : "unlit");
            }

            var openable = game.Doors.IsDoor(entity)
                || game.Doors.HasLock(entity)
                || (items.IsContainer(entity) && items.Parameters(entity, "container").GetValueOrDefault("openable") == "true");
            if (openable)
            {
                tags.Add(entity.Flag(Props.Open) ? "open" : "shut");
            }
        }

        return tags;
    }

    private static bool Matches(IReadOnlyList<string> wanted, IReadOnlyList<string> tags) =>
        wanted.Any(w => tags.Contains(w, StringComparer.Ordinal));

    /// <summary>How the thing is named in a command: "the lamp", or a person's own name.</summary>
    private string Noun(Referent referent) =>
        game.World.Find(referent.Entity) is { } entity && (entity.Kind is EntityKind.Npc || entity.Flag(Props.Proper))
            ? referent.Name
            : $"the {referent.Name}";

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
