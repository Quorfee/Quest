using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Parsing;
using Quest.Engine.State;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>
/// "Ask X about Y", generated from what the NPC knows: their occupation's and their own knowledge,
/// the people and places around them, and their own history. Their voice comes from phrase variants
/// chosen by leaning; cooldowns per NPC and across the world stop the same wording turning up twice,
/// and they remember what they've already told you.
/// </summary>
public sealed class Conversation(GameSession game)
{
    internal static readonly Id ToldProp = Id.Of("base", "told");
    private readonly Dictionary<string, int> _lastUsed = new(StringComparer.Ordinal);
    /// <summary>The topic for asking if there's anything you can do for them.</summary>
    internal const string ErrandTopic = "job-errand";

    /// <summary>The topic for asking someone who they are.</summary>
    internal const string NameTopic = "self-name";

    private int _uses;

    private static readonly Dictionary<string, string[]> Defaults = new(StringComparer.Ordinal)
    {
        ["opener"] = ["{says}"],
        ["again"] = ["As I said, {says}", "I told you already. {says}", "Like I said: {says}"],
        ["greeting-again"] = ["Back again?", "Oh, it's you.", "Hello again."],
        ["greeting-warm"] = ["Hello, my friend!", "There you are! Good to see you.", "Well, if it isn't my favourite traveller."],
        ["greeting-cold"] = ["Ah, you again...", "What do you want now?", "You've a nerve, showing your face."],
        ["introduction"] = ["I don't think we've met. I'm {name}."],
        ["called-over"] = ["Give us a hand, {name}."],
        ["name"] = ["The name's {name}."],
        ["name-refused"] = ["What's it to you?"],
        ["unknown"] = ["I can't tell you anything about {topic}.", "{topic}? No idea, I'm afraid.", "Never heard of it."],
    };

    /// <summary>Everything an NPC could talk about.</summary>
    public IReadOnlyList<KnowledgeDefinition> KnowledgeOf(Entity npc)
    {
        var people = game.People;
        var definition = people.DefinitionOf(npc);
        var knowledge = new List<KnowledgeDefinition>();
        if (definition is not null)
        {
            knowledge.AddRange(definition.Knowledge);
        }

        if (people.OccupationOf(npc) is { } occupation)
        {
            knowledge.AddRange(occupation.Knowledge);
        }

        // What happened in their lifetime.
        foreach (var lived in people.EventsOf(npc))
        {
            knowledge.Add(new KnowledgeDefinition
            {
                Topic = $"event-{lived.Id.Name}",
                Keywords = [.. lived.Keywords, lived.Name.ToLowerInvariant()],
                Says = lived.Says,
            });
        }

        // Themselves.
        knowledge.Add(new KnowledgeDefinition { Topic = NameTopic, Keywords = ["name", "who are you"], Says = $"I'm {npc.Name}." });
        var title = npc.Property(PeopleService.TitleProp);
        var history = npc.Property(PeopleService.HistoryProp);
        knowledge.Add(new KnowledgeDefinition
        {
            Topic = "self",
            Keywords = ["yourself", "you", "your life", "self", npc.Name.ToLowerInvariant(), "work", "job", title ?? "work"],
            Says = $"I'm {npc.Name}{(title is null ? string.Empty : $", the {title} hereabouts")}.{(history is null ? string.Empty : " " + history)}",
        });

        // Their faction and faith, and what they make of the others.
        var factions = game.Factions;
        var mine = factions.FactionOf(npc);
        foreach (var faction in game.Content.Factions.Values.OrderBy(f => f.Id))
        {
            var says = faction == mine
                ? $"I'm one of {faction.Name}, a {faction.Member}.{(faction.Says is null ? string.Empty : " " + faction.Says)}"
                : mine is not null && factions.AtOdds(mine, faction) ? $"{Text.Capitalise(faction.Name)}? Don't talk to me about them. They're no friends of {mine.Name}."
                : mine is not null && factions.Allied(mine, faction) ? $"{Text.Capitalise(faction.Name)} are good people. They stand with {mine.Name}."
                : null;
            if (says is not null)
            {
                knowledge.Add(new KnowledgeDefinition { Topic = $"faction-{faction.Id.Name}", Keywords = [.. faction.Nouns, faction.Name.ToLowerInvariant(), faction.Member], Says = says });
            }
        }

        if (factions.FaithOf(npc) is { } faith)
        {
            knowledge.Add(new KnowledgeDefinition
            {
                Topic = $"faith-{faith.Id.Name}",
                Keywords = [.. faith.Nouns, faith.Name.ToLowerInvariant(), faith.Follower, "faith", "god", "gods", "religion", "shrine", "pray"],
                Says = $"I keep to {faith.Name}{(faith.God is null ? string.Empty : $", and pray to {faith.God}")}.{(faith.Says is null ? string.Empty : " " + faith.Says)}",
            });
        }

        // Errands: whether there's anything you can do for them.
        if (game.Content.Radiant.Count > 0)
        {
            knowledge.Add(new KnowledgeDefinition
            {
                Topic = ErrandTopic,
                Keywords = ["errand", "errands", "jobs", "a job", "anything i can do", "favour", "chores"],
                Says = "Kind of you to ask.",
            });
        }

        // News: the freshest thing they've seen or heard.
        var news = game.Gossip.Known(npc).FirstOrDefault();
        knowledge.Add(new KnowledgeDefinition
        {
            Topic = "news",
            Keywords = ["news", "rumour", "rumours", "gossip", "going on", "happening", "new"],
            Says = news is null ? "Nothing much happens round here." : game.Gossip.Tell(news),
        });

        // Their neighbours: the folk living round about, not everyone on the island.
        foreach (var other in game.World.Entities.Where(e => e.Kind == EntityKind.Npc && e != npc && Near(npc, e)))
        {
            var otherTitle = other.Property(PeopleService.TitleProp);
            var home = game.PlaceOf(other);
            knowledge.Add(new KnowledgeDefinition
            {
                Topic = $"person-{other.Id.Value}",
                Keywords = people.KnowsName(other)
                    ? [other.Name.ToLowerInvariant(), .. otherTitle is null ? Array.Empty<string>() : [otherTitle]]
                    : [people.Label(other).ToLowerInvariant(), .. otherTitle is null ? Array.Empty<string>() : [otherTitle], other.Name.ToLowerInvariant()],
                Says = $"{other.Name}? {Pronoun(other)} {Relation(npc, other, otherTitle)}{(home is null ? string.Empty : $"; you'll find {Object(other)} at {home.Name}")}.",
            });
        }

        // The places around them.
        foreach (var place in game.Content.Places.Values.Where(p => p.Description is not null))
        {
            var where = game.Places.Find(place.Id.ToString());
            var direction = where is not null && npc.Position is { } p
                ? $" It's off to the {Directions.FromOffset(where.Anchor.X - p.X, where.Anchor.Y - p.Y).Name()} of here."
                : string.Empty;
            knowledge.Add(new KnowledgeDefinition
            {
                Topic = $"place-{place.Id.Name}",
                Keywords = [.. place.Nouns, place.Name.ToLowerInvariant(), place.Name.Split(' ')[^1].ToLowerInvariant()],
                Says = (place.Brief ?? FirstSentence(place.Description!)) + direction,
            });
        }

        return knowledge;
    }

    /// <summary>The best match for a topic, or null.</summary>
    public KnowledgeDefinition? Find(Entity npc, string topic)
    {
        var text = $" {topic.ToLowerInvariant()} ";
        return KnowledgeOf(npc)
            .Select(k => (Knowledge: k, Score: k.Keywords.Where(w => w.Length > 0 && text.Contains($" {w.ToLowerInvariant()} ", StringComparison.Ordinal)).Sum(w => w.Length)))
            .Where(x => x.Score > 0)
            // What the author wrote for them beats what they know of places and people by default.
            .OrderBy(x => x.Knowledge.Topic.StartsWith("place-", StringComparison.Ordinal) || x.Knowledge.Topic.StartsWith("person-", StringComparison.Ordinal) ? 1 : 0)
            .ThenByDescending(x => x.Score)
            .Select(x => x.Knowledge)
            .FirstOrDefault();
    }

    /// <summary>Who the player last spoke to, so "say ..." goes to them.</summary>
    public EntityId LastPartner { get; internal set; }

    public void Ask(ActionContext c, Entity npc, string topic)
    {
        LastPartner = npc.Id;
        var knowledge = Find(npc, topic);
        if (knowledge?.Topic == ErrandTopic)
        {
            game.Radiant.Ask(c, npc);
            return;
        }

        var who = game.People.Subject(npc);
        if (knowledge?.Topic == NameTopic)
        {
            var refuses = game.People.RegardFor(npc, c.Actor) <= PeopleService.Unfriendly;
            c.Say($"{who} says, “{Phrase(npc, refuses ? "name-refused" : "name")}”");
            if (!refuses)
            {
                game.People.LearnName(npc, PeopleService.Learned.Asked, c.Cause($"{npc.Name} tells you their name"));
            }

            return;
        }

        string line;
        if (knowledge is null)
        {
            line = Phrase(npc, "unknown").Replace("{topic}", topic, StringComparison.Ordinal);
        }
        else
        {
            var told = (npc.Property(ToldProp)?.Split(',') ?? []).ToHashSet();
            var says = game.People.Leans(npc, "terse") ? FirstSentence(knowledge.Says) : knowledge.Says;
            line = Phrase(npc, told.Contains(knowledge.Topic) ? "again" : "opener").Replace("{says}", says, StringComparison.Ordinal);
            if (!told.Contains(knowledge.Topic))
            {
                told.Add(knowledge.Topic);
                c.Ledger.SetProperty(npc.Id, ToldProp, string.Join(',', told.Order(StringComparer.Ordinal)), c.Cause($"{npc.Name} tells you about {topic}"));
            }

            if (!knowledge.Sets.IsEmpty)
            {
                c.Ledger.SetFact(new FactKey(knowledge.Sets, c.Actor.Id), "true", c.Cause($"{npc.Name} told you about {topic}"));
            }
        }

        c.Say($"{who} says, “{Text.Sentence(line)}”");
        if (knowledge?.Topic == "self")
        {
            game.People.LearnName(npc, PeopleService.Learned.Asked, c.Cause($"{npc.Name} tells you about themselves"));
        }

        game.People.Overhear(line, c.Cause($"{npc.Name} mentions them"));
    }

    public void Greet(ActionContext c, Entity npc)
    {
        LastPartner = npc.Id;
        var who = game.People.Subject(npc);
        var culture = game.People.CultureOf(npc);
        var regard = game.People.RegardFor(npc, c.Actor);
        var met = game.Gossip.Meetings(npc);
        game.Gossip.Met(npc, c.Cause($"you talk to {npc.Name}"));
        var greeting = regard <= -20 ? Phrase(npc, "greeting-cold")
            : met == 0 ? (culture is null ? "Good day." : Pick(npc, "greeting", culture.Greetings))
            : regard >= 30 ? Phrase(npc, "greeting-warm")
            : Phrase(npc, "greeting-again");

        // They bring up what they've seen or heard of you, once.
        var told = (npc.Property(ToldProp)?.Split(',') ?? []).ToHashSet();
        if (game.Gossip.Known(npc).FirstOrDefault(r => r.Subject == c.Actor || r.Args.Count > 0) is { } heard && told.Add($"heard-{heard.Kind}-{heard.Subject.Id.Value}-{heard.Day}"))
        {
            greeting += " " + game.Gossip.Tell(heard);
            c.Ledger.SetProperty(npc.Id, ToldProp, string.Join(',', told.Order(StringComparer.Ordinal)), c.Cause($"{npc.Name} brings it up"));
        }
        var topics = KnowledgeOf(npc)
            .Where(k => !k.Topic.StartsWith("person-", StringComparison.Ordinal) && !k.Topic.StartsWith("place-", StringComparison.Ordinal) && !k.Topic.StartsWith("event-", StringComparison.Ordinal) && !k.Topic.StartsWith("faction-", StringComparison.Ordinal) && !k.Topic.StartsWith("faith-", StringComparison.Ordinal) && k.Topic is not (ErrandTopic or NameTopic) && k.Topic is not ("self" or "news"))
            .Select(k => k.Keywords.Count > 0 ? k.Keywords[0] : k.Topic)
            .Take(3)
            .ToList();
        var hint = topics.Count == 0 || game.People.Leans(npc, "terse") ? string.Empty : $" Folk ask me about {Text.List(topics)}, mostly.";

        // The gregarious give their name before they're asked for it, as does anyone who has taken to you.
        var introduces = game.People.HowKnown(npc) is not (PeopleService.Learned.Introduced or PeopleService.Learned.Asked)
            && (met == 0 || !game.People.KnowsName(npc))
            && ((game.People.Leans(npc, "chatty") && regard > PeopleService.Unfriendly) || regard >= 20);
        var name = introduces ? $" I'm {npc.Name}." : string.Empty;
        var nod = Nod(npc, c) is { } line ? " " + line : string.Empty;

        c.Say($"{who} says, “{greeting}{name}{(met == 0 ? hint : string.Empty)}{nod}”");
        if (introduces)
        {
            game.People.LearnName(npc, PeopleService.Learned.Introduced, c.Cause($"{npc.Name} introduces themselves"));
        }

        game.People.Overhear(greeting, c.Cause($"{npc.Name} mentions them"));
    }

    internal static readonly Id NodFact = Id.Of("base", "nod");

    /// <summary>The legendary nod: an old guard, rarely and once a game, says what ended their wandering.</summary>
    private string? Nod(Entity npc, ActionContext c)
    {
        var nodKey = new FactKey(NodFact, EntityId.None);
        if (game.World.HasFact(nodKey) || game.People.OccupationOf(npc)?.Id.Name != "guard" || game.People.AgeOf(npc) < 45)
        {
            return null;
        }

        var lines = game.Content.Phrases.Values.Where(p => p.Use == "nod").SelectMany(p => p.Variants).ToList();
        if (lines.Count == 0 || PeopleService.Seeded(game.Seed, $"nod:{npc.Id.Value}:{game.Turns}").NextDouble() >= 0.15)
        {
            return null;
        }

        c.Ledger.SetFact(nodKey, npc.Id.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), c.Cause($"{npc.Name} remembers"));
        return lines[0];
    }

    /// <summary>A short remark in passing about the weather, if they have one, kept separate from real conversation.</summary>
    public string? Remark(Entity npc)
    {
        var weather = game.Weather.Current.Id;
        var options = game.Content.Phrases.Values
            .Where(p => p.Use == "remark" && (p.Weather.IsEmpty || p.Weather == weather) && (p.Leaning is null || game.People.Leans(npc, p.Leaning)))
            .SelectMany(p => p.Variants)
            .ToList();
        return options.Count == 0 ? null : $"{game.People.Subject(npc)} says, “{Pick(npc, "remark", options)}”";
    }

    /// <summary>A line of theirs for some use, in their own voice if there is one for their leanings, with {name} filled in.</summary>
    internal string Phrase(Entity npc, string use)
    {
        var variants = game.Content.Phrases.Values
            .Where(p => p.Use == use && (p.Leaning is null || game.People.Leans(npc, p.Leaning)))
            .OrderByDescending(p => p.Leaning is null ? 0 : 1)
            .SelectMany(p => p.Variants)
            .ToList();
        return Pick(npc, use, variants.Count > 0 ? variants : Defaults[use]).Replace("{name}", npc.Name, StringComparison.Ordinal);
    }

    /// <summary>Picks the variant used least recently by anyone, then by this NPC: the phrase cooldown.</summary>
    private string Pick(Entity npc, string use, IReadOnlyList<string> variants)
    {
        _uses++;
        var chosen = variants
            .Select((v, i) => (Text: v, Index: i))
            .OrderBy(v => _lastUsed.GetValueOrDefault($"{npc.Id.Value}|{v.Text}", -1000) > _uses - 20 ? 1 : 0)
            .ThenBy(v => _lastUsed.GetValueOrDefault(v.Text, -1000))
            .ThenBy(v => v.Index)
            .First().Text;
        _lastUsed[chosen] = _uses;
        _lastUsed[$"{npc.Id.Value}|{chosen}"] = _uses;
        return chosen;
    }

    /// <summary>"my brother, the smith" or "the smith"; rivals and enemies say it through their teeth.</summary>
    private string Relation(Entity npc, Entity other, string? title)
    {
        var job = $"the {title ?? "neighbour"}";
        return game.People.CallsThem(npc, other) is { } calls
            ? (game.People.BondBetween(npc, other) is PeopleService.Bonds.Rival or PeopleService.Bonds.Enemy
                ? $"{job}, and no friend of mine"
                : $"{calls}, {job}")
            : job;
    }

    /// <summary>Close enough to be neighbours: within a long walk of each other.</summary>
    private static bool Near(Entity a, Entity b) =>
        a.Position is not { } p || b.Position is not { } q || (Math.Abs(p.X - q.X) <= NeighbourReach && Math.Abs(p.Y - q.Y) <= NeighbourReach);

    private const int NeighbourReach = 160;

    private static string Pronoun(Entity npc) => npc.Property(PeopleService.PronounProp) switch
    {
        "he" => "He's",
        "she" => "She's",
        _ => "They're",
    };

    private static string Object(Entity npc) => npc.Property(PeopleService.PronounProp) switch
    {
        "he" => "him",
        "she" => "her",
        _ => "them",
    };

    private static string FirstSentence(string text)
    {
        var end = text.IndexOfAny(['.', '!', '?']);
        return end < 0 ? text : text[..(end + 1)];
    }
}
