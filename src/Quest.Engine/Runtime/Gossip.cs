using System.Globalization;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Time;

namespace Quest.Engine.Runtime;

/// <summary>A piece of news one NPC holds: what kind, about whom, how many tellings from the source, and when they heard.</summary>
public sealed record Rumour(Entity Holder, string Kind, Entity Subject, int Hops, int Day, EntityId Source, IReadOnlyList<string> Args);

/// <summary>
/// Knowledge, memory and rumours. What NPCs see the player do (and debts owed between people)
/// becomes news held as facts with a source and an age. News spreads hour by hour between people
/// who share a place, more readily between friends and from the chatty, and the further it travels
/// from the source the more it grows in the telling. Hearing news changes how they regard the player.
/// </summary>
public sealed class Gossip(GameSession game)
{
    internal const string Prefix = "rumour-";
    internal static readonly Id MetFact = Id.Of("base", "met");
    internal static readonly Id GossipHourFact = Id.Of("base", "gossip-hour");

    /// <summary>The kinds of news the engine makes, with how hearing it changes regard for the player.</summary>
    public static readonly IReadOnlyDictionary<string, double> Kinds = new Dictionary<string, double>(StringComparer.Ordinal)
    {
        ["attack"] = -10,
        ["kill"] = 4,
        ["death"] = 0,
        ["kindness"] = 5,
        ["debt"] = -4,
        ["deed"] = 6,
        ["insult"] = -4,
        ["mercy"] = 6,
        ["theft"] = -12,
        ["cruelty"] = -15,
    };

    private static readonly Dictionary<string, string[]> Defaults = new(StringComparer.Ordinal)
    {
        ["attack"] = ["I saw you go for {who}.", "You set about {who}, I hear.", "They say you near enough killed {who}."],
        ["kill"] = ["I saw you finish off {what}.", "You killed {what} out by {where}, I hear.", "They say you killed {what} with your bare hands."],
        ["death"] = ["{who} is dead. I saw it.", "{who} is dead, they say.", "They say {who} died screaming."],
        ["kindness"] = ["That was kind, what you gave {who}.", "You gave {who} {what}, I hear.", "They say you've been handing out gifts all over."],
        ["debt"] = ["You owe me {amount}, don't forget.", "You owe {who} {amount}, I hear.", "They say you owe half the village money."],
        ["insult"] = ["I heard what you said to {who}.", "You were rude to {who}, I hear.", "They say you called {who} every name under the sun."],
        ["theft"] = ["I saw you rob {who}.", "You've been thieving from {who}, I hear.", "They say there's a thief about, and that it's you."],
        ["mercy"] = ["You spared {who}. I saw it.", "You let {who} go when they begged, I hear.", "They say you showed {who} mercy."],
        ["cruelty"] = ["{who} had yielded and you struck anyway. I saw it.", "You cut down {who} after they begged for mercy, I hear.", "They say you strike people who've already yielded."],
        ["deed"] = ["I saw what you did, over {what}.", "You did well over {what}, I hear.", "They say you're a proper hero, over {what}."],
    };

    public IEnumerable<Rumour> Known(Entity holder) =>
        game.World.Facts
            .Where(f => f.Key.Subject == holder.Id && f.Key.Fact.Namespace == "base" && f.Key.Fact.Name.StartsWith(Prefix, StringComparison.Ordinal))
            .Select(f => Parse(holder, f.Key, f.Value))
            .OfType<Rumour>()
            .OrderByDescending(r => r.Day)
            .ThenBy(r => r.Hops)
            .ThenBy(r => r.Kind, StringComparer.Ordinal);

    public bool Knows(Entity holder, string kind, Entity subject) =>
        game.World.HasFact(new FactKey(Id.Of("base", Prefix + kind), holder.Id, subject.Id));

    /// <summary>The player did something worth talking about: everyone awake who sees it knows it first-hand.</summary>
    public void Deed(string kind, Entity subject, Cause cause, params string[] args)
    {
        if (game.CurrentPlace is not { } place || !game.Light.CanSee(game.Player))
        {
            return;
        }

        var witnesses = game.BeingsIn(place).Where(b => b.Kind == EntityKind.Npc && !b.Flag(Props.Dead) && !b.Flag(PeopleService.Asleep));
        if (subject.Kind == EntityKind.Npc && !subject.Flag(Props.Dead))
        {
            witnesses = witnesses.Append(subject);
        }

        var seen = witnesses.Distinct().ToList();
        foreach (var witness in seen)
        {
            Learn(witness, kind, subject, 0, witness.Id, args, cause);
        }

        game.Factions.Witnessed(kind, subject, seen, cause);
    }

    /// <summary>Someone comes to know some news, and thinks of the player accordingly.</summary>
    public bool Learn(Entity holder, string kind, Entity subject, int hops, EntityId source, IReadOnlyList<string> args, Cause cause)
    {
        var key = new FactKey(Id.Of("base", Prefix + kind), holder.Id, subject.Id);
        if (game.World.Fact(key) is { } known && known.Split('|')[^1] == string.Join(';', args))
        {
            return false;
        }

        var value = string.Join('|', hops.ToString(CultureInfo.InvariantCulture), game.Clock.Now.Day.ToString(CultureInfo.InvariantCulture), source.Value.ToString(CultureInfo.InvariantCulture), string.Join(';', args));
        game.Ledger.SetFact(key, value, cause);
        var feeling = Kinds.GetValueOrDefault(kind);
        if (kind == "attack" && subject.Kind == EntityKind.Npc)
        {
            // Worse if it was someone they care about; welcome if it was someone they can't stand.
            feeling *= 1 + (2 * PeopleService.Bonds.Closeness(game.People.BondBetween(holder, subject)));
        }

        if (Math.Abs(feeling) > 0.01 && holder != game.Player)
        {
            game.Ledger.Adjust(holder.Id, new StatKey(PeopleService.Regard, game.Player.Id), Math.Round(feeling / (1 + (hops * 0.5)), 1), cause);
        }

        return true;
    }

    /// <summary>How a rumour sounds from them: plainer first-hand, taller with each telling.</summary>
    public string Tell(Rumour rumour)
    {
        var phrases = game.Content.Phrases.Values
            .Where(p => p.Use == Prefix + rumour.Kind)
            .OrderBy(p => p.Id)
            .SelectMany(p => p.Variants)
            .ToList();
        var variants = phrases.Count > 0 ? phrases : [.. Defaults.GetValueOrDefault(rumour.Kind, ["Something happened, they say."])];
        var text = variants[Math.Min(rumour.Hops, variants.Count - 1)];
        string[] names = ["who", "what", "where", "amount"];
        for (var i = 0; i < names.Length; i++)
        {
            text = text.Replace("{" + names[i] + "}", i < rumour.Args.Count ? rumour.Args[i] : "someone", StringComparison.Ordinal);
        }

        return text;
    }

    /// <summary>
    /// Once an hour, news passes between people who share a place: more readily from the chatty and
    /// between people who like each other. Debts the player owes become news too.
    /// </summary>
    internal void Spread(Cause cause)
    {
        var hour = game.Clock.Now.TotalSeconds / GameTime.SecondsPerHour;
        var key = new FactKey(GossipHourFact, EntityId.None);
        if (game.World.Fact(key) == hour.ToString(CultureInfo.InvariantCulture))
        {
            return;
        }

        game.Ledger.SetFact(key, hour.ToString(CultureInfo.InvariantCulture), cause);
        NoteDebts(cause);
        var random = PeopleService.Seeded(game.Seed, "gossip:" + hour.ToString(CultureInfo.InvariantCulture));
        var groups = game.World.Entities
            .Where(e => e.Kind == EntityKind.Npc && !e.Flag(Props.Dead) && !e.Flag(PeopleService.Asleep) && e.Position is not null)
            .GroupBy(e => game.PlaceOf(e))
            .Where(g => g.Key is not null && g.Count() > 1)
            .OrderBy(g => g.Key!.Key, StringComparer.Ordinal);
        foreach (var group in groups)
        {
            var here = group.OrderBy(e => e.Id.Value).Take(10).ToList();
            foreach (var teller in here)
            {
                var talk = game.People.Leans(teller, "chatty") ? 0.8 : game.People.Leans(teller, "terse") ? 0.25 : 0.5;
                foreach (var rumour in Known(teller).Take(5).ToList())
                {
                    foreach (var listener in here.Where(l => l != teller && l != rumour.Subject))
                    {
                        var warmth = game.People.RegardFor(teller, listener) > 0 ? 1 : 0.4;
                        if (!Knows(listener, rumour.Kind, rumour.Subject) && random.NextDouble() < talk * warmth)
                        {
                            Learn(listener, rumour.Kind, rumour.Subject, rumour.Hops + 1, teller.Id, rumour.Args, cause);
                        }
                    }
                }
            }
        }
    }

    /// <summary>A creditor the player owes money or favours tells it as news.</summary>
    private void NoteDebts(Cause cause)
    {
        var player = game.Player;
        foreach (var creditor in game.World.Entities.Where(e => e.Kind == EntityKind.Npc && !e.Flag(Props.Dead)))
        {
            var owed = game.Ledger.Stats.Contains(CoreStats.Owed) ? game.Stats.Value(creditor.Id, new StatKey(CoreStats.Owed, player.Id)) : 0;
            if (owed > 0 && !Knows(creditor, "debt", creditor))
            {
                Learn(creditor, "debt", creditor, 0, creditor.Id, [creditor.Name, string.Empty, string.Empty, game.Purse.Describe(owed)], cause);
            }
        }
    }

    /// <summary>The player's meetings with someone, counted, so greetings can remember them.</summary>
    public int Meetings(Entity npc) =>
        int.TryParse(game.World.Fact(new FactKey(MetFact, npc.Id, game.Player.Id)), CultureInfo.InvariantCulture, out var n) ? n : 0;

    internal void Met(Entity npc, Cause cause) =>
        game.Ledger.SetFact(new FactKey(MetFact, npc.Id, game.Player.Id), (Meetings(npc) + 1).ToString(CultureInfo.InvariantCulture), cause);

    private Rumour? Parse(Entity holder, FactKey key, string value)
    {
        var parts = value.Split('|');
        if (parts.Length < 4 || game.World.Find(key.Other) is not { } subject)
        {
            return null;
        }

        return new Rumour(
            holder,
            key.Fact.Name[Prefix.Length..],
            subject,
            int.Parse(parts[0], CultureInfo.InvariantCulture),
            int.Parse(parts[1], CultureInfo.InvariantCulture),
            new EntityId(long.Parse(parts[2], CultureInfo.InvariantCulture)),
            parts[3].Length == 0 ? [] : parts[3].Split(';'));
    }
}
