using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;

namespace Quest.Engine.Runtime;

/// <summary>How an option in a conversation comes across, which writes to the relationship ledger.</summary>
public enum Sentiment
{
    Friendly,
    Polite,
    Neutral,
    Rude,
    Aggressive,
    Flattering,
}

/// <summary>
/// One thing you might say: the line, why it's offered, how it comes across, and the command that
/// says it. Typed and tapped conversation go through the same commands.
/// </summary>
public sealed record TalkOption(string Line, string Intent, Sentiment Sentiment, string? Command, string? Why = null);

/// <summary>
/// "Talk to X" as a short generated menu of intents (decision 18): a drink or food if they serve
/// it or you need it, the news, what they're known for, a compliment, an insult, goodbye, and
/// something else. Each option carries a sentiment that writes regard in the ledger, and the same
/// options are the touch-screen tiles.
/// </summary>
public sealed class TalkMenu(GameSession game)
{
    /// <summary>Intent words in a typed question, so "ask her about a drink" means the drink intent.</summary>
    internal static readonly IReadOnlyDictionary<string, string[]> IntentWords = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["drink"] = ["drink", "ale", "beer", "a drink", "mead", "cider"],
        ["food"] = ["food", "meal", "something to eat", "supper", "dinner", "stew"],
    };

    private static readonly Dictionary<string, string[]> Lines = new(StringComparer.Ordinal)
    {
        ["talk-drink"] = ["Can I have a drink?", "I'd take a drink, if you're pouring."],
        ["talk-food"] = ["Can I buy some food?", "Anything hot to eat?"],
        ["talk-name"] = ["What do they call you?", "I don't think I caught your name."],
        ["talk-news"] = ["Tell me what's been going on.", "Any news?"],
        ["talk-topic"] = ["What can you tell me about {topic}?", "Tell me about {topic}."],
        ["talk-flatter"] = ["You keep the finest {place} I've seen.", "Folk speak well of you, you know."],
        ["talk-insult"] = ["You look like a goblin that's eaten a wasps' nest.", "Do you always look this sour, or is it just for me?"],
        ["talk-farewell"] = ["Goodbye.", "I'll be on my way."],
        ["talk-errand"] = ["Is there anything I can do for you?", "You look like you could use a hand."],
        ["talk-errand-again"] = ["About that errand...", "About what you asked of me..."],
        ["reply-flatter"] = ["Ha! Go on with you.", "Well, that's kind of you to say."],
        ["reply-flatter-sceptical"] = ["Save your breath. What do you want?", "Flattery buys nothing here."],
        ["reply-insult"] = ["Charming. Get out of my sight.", "Say that again and see what happens."],
        ["reply-insult-timid"] = ["There's no call for that...", "I... I've done nothing to you."],
        ["reply-insult-brave"] = ["Say that again and you'll be picking your teeth up off the floor.", "Big words. Want to back them up?"],
        ["reply-served"] = ["That'll be {price}. There you go.", "{price}, and cheap at that."],
        ["reply-broke"] = ["Come back when you've got {price}.", "That's {price}, and you're short."],
        ["reply-none"] = ["I've nothing like that to offer you.", "You'll not find that here."],
    };

    /// <summary>What the player might say to them now.</summary>
    public IReadOnlyList<TalkOption> Options(Entity npc)
    {
        var player = game.Player;
        var name = game.People.Called(npc).ToLowerInvariant();
        var options = new List<TalkOption>();
        var serves = Serves(npc);
        var thirst = game.Stats.Value(player.Id, CoreStats.Thirst);
        var hunger = game.Stats.Value(player.Id, CoreStats.Hunger);
        if (!game.People.KnowsName(npc))
        {
            options.Add(new(Line(npc, "talk-name"), "name", Sentiment.Polite, $"ask {name} about their name"));
        }

        if (serves.ContainsKey("drink") || thirst >= 40)
        {
            options.Add(new(Line(npc, "talk-drink"), "drink", Sentiment.Polite, $"ask {name} about a drink", thirst >= 40 ? "thirsty" : null));
        }

        if (serves.ContainsKey("food") || hunger >= 40)
        {
            options.Add(new(Line(npc, "talk-food"), "food", Sentiment.Polite, $"ask {name} about food", hunger >= 40 ? "hungry" : null));
        }

        options.Add(new(Line(npc, "talk-news"), "knowledge", Sentiment.Neutral, $"ask {name} about the news"));

        // What they're known for, that you haven't heard yet.
        var told = (npc.Property(Conversation.ToldProp)?.Split(',') ?? []).ToHashSet(StringComparer.Ordinal);
        foreach (var topic in game.Conversation.KnowledgeOf(npc)
                     .Where(k => k.Keywords.Count > 0 && !told.Contains(k.Topic) && !k.Topic.Contains('-', StringComparison.Ordinal) && k.Topic is not ("self" or "news"))
                     .Take(2))
        {
            options.Add(new(Line(npc, "talk-topic").Replace("{topic}", Article(topic.Keywords[0]), StringComparison.Ordinal), "knowledge", Sentiment.Neutral, $"ask {name} about {topic.Keywords[0]}"));
        }

        // An errand they'd give you, or one you're doing for them.
        if (game.Radiant.OfferFor(npc) is not null)
        {
            options.Add(new(Line(npc, game.Radiant.JobFrom(npc) is null ? "talk-errand" : "talk-errand-again"), "errand", Sentiment.Polite, $"ask {name} about errands"));
        }

        var place = game.People.OccupationOf(npc)?.Name switch
        {
            "innkeeper" => "inn",
            "smith" => "forge",
            "miller" => "mill",
            _ => "house",
        };
        options.Add(new(Line(npc, "talk-flatter").Replace("{place}", place, StringComparison.Ordinal), "flatter", Sentiment.Flattering, $"compliment {name}"));
        options.Add(new(Line(npc, "talk-insult"), "insult", Sentiment.Aggressive, $"insult {name}"));
        options.Add(new(Line(npc, "talk-farewell"), "farewell", Sentiment.Polite, $"say goodbye to {name}"));
        options.Add(new("Something else...", "else", Sentiment.Neutral, null));
        return options;
    }

    /// <summary>The menu as text: numbered, with why each need is offered.</summary>
    public string Render(IReadOnlyList<TalkOption> options) =>
        string.Join('\n', options.Select((o, i) => $"{(i + 1).ToString(CultureInfo.InvariantCulture)}. {(o.Command is null ? o.Line : $"“{o.Line}”")}{(o.Why is null ? string.Empty : $" ({o.Why})")}"))
        + "\n(Choose a number, or ask them about something.)";

    /// <summary>What they sell across the counter, by intent, to the price in the smallest coin.</summary>
    public IReadOnlyDictionary<string, int> Serves(Entity npc) =>
        game.People.OccupationOf(npc)?.Serves ?? new Dictionary<string, int>();

    /// <summary>The intent a typed topic names, if any.</summary>
    public static string? IntentOf(string topic)
    {
        var text = $" {topic.ToLowerInvariant()} ";
        return IntentWords.FirstOrDefault(i => i.Value.Any(w => text.Contains($" {w} ", StringComparison.Ordinal))).Key;
    }

    /// <summary>Asking for a drink or food: paid for and served if they sell it.</summary>
    public void Serve(ActionContext c, Entity npc, string intent)
    {
        var cause = c.Cause($"{npc.Name} serves you");
        if (!Serves(npc).TryGetValue(intent, out var price))
        {
            Reply(c, npc, Line(npc, "reply-none"));
            return;
        }

        var said = game.Purse.Describe(price);
        if (!game.Purse.Pay(c.Actor, price, cause))
        {
            Reply(c, npc, Line(npc, "reply-broke").Replace("{price}", said, StringComparison.Ordinal));
            return;
        }

        var (stat, amount, what) = intent == "drink" ? (CoreStats.Thirst, -40.0, "a mug of ale") : (CoreStats.Hunger, -45.0, "a bowl of stew");
        c.Ledger.Adjust(c.Actor.Id, stat, amount, cause);
        Feel(c, npc, Sentiment.Polite, cause);
        Reply(c, npc, Line(npc, "reply-served").Replace("{price}", said, StringComparison.Ordinal));
        c.Say($"You {(intent == "drink" ? "drink" : "eat")} {what}.");
    }

    /// <summary>Paying them a compliment: warms most, not the sceptical.</summary>
    public void Flatter(ActionContext c, Entity npc)
    {
        var sceptical = game.People.Leans(npc, "sceptical");
        Reply(c, npc, Line(npc, sceptical ? "reply-flatter-sceptical" : "reply-flatter"));
        Feel(c, npc, sceptical ? Sentiment.Neutral : Sentiment.Flattering, c.Cause($"you flatter {npc.Name}"));
    }

    /// <summary>An insult: they take it by their nature, and remember it.</summary>
    public void Insult(ActionContext c, Entity npc)
    {
        var key = game.People.Leans(npc, "brave") ? "reply-insult-brave" : game.People.Leans(npc, "timid") ? "reply-insult-timid" : "reply-insult";
        Reply(c, npc, Line(npc, key));
        var cause = c.Cause($"you insult {npc.Name}");
        Feel(c, npc, Sentiment.Aggressive, cause);
        game.Gossip.Deed("insult", npc, cause, npc.Name);
    }

    public void Farewell(ActionContext c, Entity npc)
    {
        var culture = game.People.CultureOf(npc);
        Reply(c, npc, culture is { Farewells.Count: > 0 } ? culture.Farewells[(int)(game.Turns % culture.Farewells.Count)] : "Farewell.");
        Feel(c, npc, Sentiment.Polite, c.Cause($"you take your leave of {npc.Name}"));
    }

    /// <summary>Writes how an option came across into the ledger, as regard (and respect for the bold).</summary>
    public void Feel(ActionContext c, Entity npc, Sentiment sentiment, Cause cause)
    {
        var change = sentiment switch
        {
            Sentiment.Friendly => 2,
            Sentiment.Polite => 1,
            Sentiment.Flattering => 3,
            Sentiment.Rude => -5,
            Sentiment.Aggressive => -12,
            _ => 0,
        };
        if (change != 0)
        {
            c.Ledger.Adjust(npc.Id, new StatKey(PeopleService.Regard, c.Actor.Id), change, cause);
        }
    }

    private void Reply(ActionContext c, Entity npc, string line) => c.Say($"{game.People.Subject(npc)} says, “{line}”");

    private string Line(Entity npc, string use)
    {
        var variants = game.Content.Phrases.Values
            .Where(p => p.Use == use && (p.Leaning is null || game.People.Leans(npc, p.Leaning)))
            .SelectMany(p => p.Variants)
            .ToList();
        IReadOnlyList<string> options = variants.Count > 0 ? variants : Lines[use];
        return options[(int)((npc.Id.Value + game.Turns) % options.Count)];
    }

    private static string Article(string word) =>
        word.Split(' ').Length > 1 || word.EndsWith('s') ? word : $"the {word}";
}
