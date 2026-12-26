using System.Text.RegularExpressions;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;

namespace Quest.Engine.Runtime;

/// <summary>
/// Strangers and acquaintances. Everyone has a look, told the first time the player sees them and
/// whenever they LOOK, and nobody's name is known until it is learned: they give it unasked if they
/// are the gregarious sort, tell it when asked, or it is heard from somebody else. Until then they
/// are "the burly innkeeper".
/// </summary>
public sealed partial class PeopleService
{
    internal static readonly Id LooksProp = Id.Of("base", "looks");
    internal static readonly Id EpithetProp = Id.Of("base", "epithet");
    internal static readonly Id NameFact = Id.Of("base", "name-known");
    internal static readonly Id SeenFact = Id.Of("base", "seen");

    /// <summary>At or below this regard, they won't tell the player their name.</summary>
    public const double Unfriendly = -20;

    /// <summary>How the player came by a name.</summary>
    public static class Learned
    {
        /// <summary>They gave it without being asked.</summary>
        public const string Introduced = "introduced";

        /// <summary>The player asked them.</summary>
        public const string Asked = "asked";

        /// <summary>Somebody else used it.</summary>
        public const string Heard = "heard";

        /// <summary>The player called them by it, and they answered.</summary>
        public const string Called = "called";
    }

    /// <summary>Whether the player has learned this person's name.</summary>
    public bool KnowsName(Entity npc) => HowKnown(npc) is not null;

    /// <summary>How the player learned their name, one of <see cref="Learned"/>, or null if they haven't.</summary>
    public string? HowKnown(Entity npc) =>
        Game.Player is { } player ? Game.World.Fact(new FactKey(NameFact, npc.Id, player.Id)) : null;

    /// <summary>The player learns a name. Hearing it from the person themselves replaces having it second-hand.</summary>
    public void LearnName(Entity npc, string how, Cause cause)
    {
        if (npc.Kind == EntityKind.Npc && (HowKnown(npc) is not { } known || (how == Learned.Introduced && known != Learned.Asked)))
        {
            Game.Ledger.SetFact(new FactKey(NameFact, npc.Id, Game.Player.Id), how, cause);
        }
    }

    /// <summary>Learns the name of anyone mentioned in something the player hears said.</summary>
    public void Overhear(string text, Cause cause)
    {
        foreach (var npc in Game.World.Entities.Where(e => e.Kind == EntityKind.Npc && text.Contains(e.Name, StringComparison.Ordinal) && !KnowsName(e)).ToList())
        {
            if (Regex.IsMatch(text, $@"\b{Regex.Escape(npc.Name)}\b", RegexOptions.CultureInvariant))
            {
                LearnName(npc, Learned.Heard, cause);
            }
        }
    }

    /// <summary>What a stranger is called, without the article: "burly innkeeper".</summary>
    public string Label(Entity npc)
    {
        var title = npc.Property(TitleProp) ?? "stranger";
        return npc.Property(EpithetProp) is { } epithet ? $"{epithet} {title}" : title;
    }

    /// <summary>What the player calls someone in the middle of a sentence: "Gildvar", or "the burly innkeeper" until they know better.</summary>
    public string Called(Entity being) =>
        being.Kind != EntityKind.Npc ? Game.Items.Definite(being)
        : !being.Flag(Props.Proper) ? $"the {being.Name}"
        : KnowsName(being) ? being.Name
        : $"the {Label(being)}";

    /// <summary><see cref="Called"/> at the start of a sentence.</summary>
    public string Subject(Entity being) => Text.Capitalise(Called(being));

    /// <summary>"a burly innkeeper"; an office there is only one of, as "Lord Warden", takes "the".</summary>
    internal string Stranger(Entity npc) => WithArticle(npc, Label(npc));

    private static string WithArticle(Entity npc, string words) =>
        npc.Property(TitleProp) is { Length: > 0 } title && char.IsUpper(title[0]) ? $"the {words}" : $"{Text.Article(words)} {words}";

    public bool HasSeen(Entity npc) => Game.World.HasFact(new FactKey(SeenFact, npc.Id, Game.Player.Id));

    private void See(Entity npc)
    {
        if (!HasSeen(npc))
        {
            Game.Ledger.SetFact(new FactKey(SeenFact, npc.Id, Game.Player.Id), "true", Cause.Of("you look them over"));
        }
    }

    /// <summary>"He introduced himself as Gildvar.", or null while their name isn't known.</summary>
    public string? NameLine(Entity npc)
    {
        var (they, them, their, themselves, _) = Pronouns(npc);
        return HowKnown(npc) switch
        {
            null => null,
            Learned.Introduced => $"{they} introduced {themselves} as {npc.Name}.",
            Learned.Asked => $"{they} told you {their} name is {npc.Name}.",
            Learned.Heard => $"You have heard {them} called {npc.Name}.",
            _ => $"{Text.Capitalise(their)} name is {npc.Name}.",
        };
    }

    internal static (string They, string Them, string Their, string Themselves, string Are) Pronouns(Entity npc) => npc.Property(PronounProp) switch
    {
        "he" => ("He", "him", "his", "himself", "is"),
        "she" => ("She", "her", "her", "herself", "is"),
        _ => ("They", "them", "their", "themselves", "are"),
    };

    /// <summary>
    /// Rolls what they look like: a build from their species, a face from their species or culture
    /// and what they wear for their work. The last word of the build marks them out from others of
    /// their trade, so within <paramref name="taken"/> no two share one while there are enough.
    /// </summary>
    internal void GiveLooks(Entity npc, ISet<string> taken, Cause cause)
    {
        var definition = DefinitionOf(npc);
        if (npc.Property(LooksProp) is not null || npc.Property(EpithetProp) is not null || definition?.Description is not null)
        {
            if (definition?.Epithet is { } epithet && npc.Property(EpithetProp) is null)
            {
                Mark(npc, epithet, epithet, cause);
            }

            return;
        }

        if (SpeciesOf(npc) is not { Builds.Count: > 0 } species)
        {
            return;
        }

        // Dice of their own, so looks change nothing else about anybody.
        var random = Seeded(Game.Seed, $"looks:{npc.Name}:{npc.Property(HouseholdProp)}");
        var title = npc.Property(TitleProp) ?? string.Empty;
        var from = random.Next(species.Builds.Count);
        var builds = Enumerable.Range(0, species.Builds.Count).Select(i => species.Builds[(from + i) % species.Builds.Count]).ToList();
        var build = builds.FirstOrDefault(b => !taken.Contains($"{LastWord(b)} {title}")) ?? builds[0];
        taken.Add($"{LastWord(build)} {title}");

        var age = npc.Property(AdjectivesProp) is "young" or "old" ? npc.Property(AdjectivesProp) : null;
        var faces = species.Faces.Concat(CultureOf(npc)?.Faces ?? []).ToList();
        var wears = OccupationOf(npc)?.Wears ?? [];
        var features = new List<string>();
        if (faces.Count > 0)
        {
            features.Add(faces[random.Next(faces.Count)]);
        }

        if (wears.Count > 0)
        {
            features.Add(wears[random.Next(wears.Count)]);
        }

        var shape = age is null ? build : $"{age}, {LastWord(build)}";
        Game.Ledger.SetProperty(npc.Id, LooksProp, $"{shape}|{Text.List(features)}", cause);
        Mark(npc, LastWord(build), shape.Replace(",", string.Empty, StringComparison.Ordinal), cause);
    }

    private static string LastWord(string text) => text.Split(' ')[^1];

    /// <summary>Gives them the word that tells them apart, and lets the player use any of the words for their build.</summary>
    private void Mark(Entity npc, string epithet, string words, Cause cause)
    {
        Game.Ledger.SetProperty(npc.Id, EpithetProp, epithet, cause);
        var adjectives = (npc.Property(AdjectivesProp)?.Split(',') ?? []).Concat(words.Split(' ')).Append(epithet).Distinct().ToArray();
        Game.Ledger.SetProperty(npc.Id, AdjectivesProp, string.Join(',', adjectives), cause);
        Learn(adjectives);
    }

    /// <summary>"tall, burly innkeeper with a florid face and a beer-soaked apron", if they have been given looks.</summary>
    private static string? Portrait(Entity npc)
    {
        if (npc.Property(LooksProp)?.Split('|') is not [var build, var features])
        {
            return null;
        }

        return $"{build} {npc.Property(TitleProp) ?? "stranger"}{(features.Length > 0 ? $" with {features}" : string.Empty)}";
    }

    /// <summary>
    /// Who someone is and, where the author described them, a clause that goes after what they are
    /// doing: ("A tall, burly innkeeper with a florid face", "") or ("An innkeeper", ": a broad, red-faced woman").
    /// </summary>
    private (string Who, string After) FirstSight(Entity npc)
    {
        if (npc.Property(DescriptionProp) is { } description)
        {
            var who = KnowsName(npc) ? Introduced(npc) : WithArticle(npc, npc.Property(TitleProp) ?? "stranger");
            var text = description.Trim();
            var clause = text.TrimEnd('.');
            var article = clause.StartsWith("A ", StringComparison.Ordinal) || clause.StartsWith("An ", StringComparison.Ordinal) || clause.StartsWith("The ", StringComparison.Ordinal);
            return article && !clause.Contains(". ", StringComparison.Ordinal)
                ? (who, $": {char.ToLowerInvariant(clause[0])}{clause[1..]}.")
                : (who, $". {text}");
        }

        return Portrait(npc) is { } portrait
            ? (WithArticle(npc, portrait), NameLine(npc) is { } name ? $". {name}" : ".")
            : (KnowsName(npc) ? Introduced(npc) : Stranger(npc), ".");
    }

    /// <summary>"Gildvar the innkeeper".</summary>
    private static string Introduced(Entity npc) => npc.Property(TitleProp) is { } title ? $"{npc.Name} the {title}" : npc.Name;

    /// <summary>
    /// What you see when you examine them: their look, their name if you know it, and what they are at.
    /// </summary>
    private string DescribePerson(Entity npc)
    {
        var lines = new List<string>
        {
            npc.Property(DescriptionProp)
                ?? (Portrait(npc) is { } portrait ? $"{Text.Capitalise(WithArticle(npc, portrait))}." : $"You see nothing unusual about {Called(npc)}."),
        };
        if (NameLine(npc) is { } name)
        {
            lines.Add(name);
        }

        if (npc.Flag(Props.Dead))
        {
            lines.Add($"{Pronouns(npc).They} {Pronouns(npc).Are} dead.");
        }
        else if (npc.Property(Props.Doing) is { } doing)
        {
            lines.Add($"{Pronouns(npc).They} {Pronouns(npc).Are} {doing}.");
        }

        See(npc);
        return string.Join(' ', lines);
    }

    /// <summary>Someone coming into view: "Gildvar comes along.", or their look if they are new to the player.</summary>
    private string Entrance(Entity npc)
    {
        if (HasSeen(npc))
        {
            return $"{Subject(npc)} comes along.";
        }

        var (who, after) = FirstSight(npc);
        See(npc);
        return $"{Text.Capitalise(who)} comes along{after}";
    }
}

/// <summary>
/// Names learned without asking: once in a while the gregarious introduce themselves to a stranger,
/// or one person calls another by name in the player's hearing. One such thing a turn at most, and
/// none while there is trouble about.
/// </summary>
internal sealed class AcquaintanceSystem : ITurnSystem
{
    private static readonly string[] Openings = ["catches your eye", "gives you a friendly nod", "turns to you", "looks you up and down and smiles"];

    public void AfterAction(GameSession game, GameOutput output, TimeSpan elapsed)
    {
        if (elapsed <= TimeSpan.Zero || game.Over || game.CurrentPlace is not { } place || !game.Light.CanSee(game.Player) || game.Stealth.IsSneaking(game.Player))
        {
            return;
        }

        var here = game.BeingsIn(place).Where(b => !b.Flag(Props.Dead)).ToList();
        if (here.Any(b => b.Flag(Props.Hostile) || b.Flag(Morale.Yielded)))
        {
            return;
        }

        var people = game.People;
        // Only those the player has had a look at: a voice needs a face to go with it.
        var awake = here.Where(b => b.Kind == EntityKind.Npc && !b.Flag(PeopleService.Asleep) && people.HasSeen(b)).OrderBy(b => b.Id.Value).ToList();
        var strangers = awake.Where(b => !people.KnowsName(b)).ToList();
        if (strangers.Count == 0)
        {
            return;
        }

        var random = PeopleService.Seeded(game.Seed, $"acquaintance:{game.Turns}");
        foreach (var npc in strangers.Where(n => people.Leans(n, "chatty") && people.RegardFor(n, game.Player) > PeopleService.Unfriendly))
        {
            // Whoever keeps an inn or a stall makes a point of it.
            var trades = people.OccupationOf(npc) is { } o && (o.Serves.Count > 0 || o.Sells.Count > 0);
            if (random.NextDouble() < (trades ? 0.35 : 0.12))
            {
                var line = game.Conversation.Phrase(npc, "introduction");
                output.Say($"{people.Subject(npc)} {Openings[random.Next(Openings.Length)]}. “{line}”");
                people.LearnName(npc, PeopleService.Learned.Introduced, Cause.Of($"{npc.Name} introduces themselves"));
                game.Conversation.LastPartner = npc.Id;
                return;
            }
        }

        if (awake.Count > 1 && random.NextDouble() < 0.12)
        {
            var called = strangers[random.Next(strangers.Count)];
            var others = awake.Where(a => a != called).ToList();
            var caller = others[random.Next(others.Count)];
            output.Say($"{people.Subject(caller)} calls over to {people.Called(called)}. “{game.Conversation.Phrase(called, "called-over")}”");
            people.LearnName(called, PeopleService.Learned.Heard, Cause.Of($"{caller.Name} calls to {called.Name}"));
        }
    }
}
