using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>Reading, tasting, brewing, being taught, and the notes you keep.</summary>
internal sealed class KnowledgeVerbs : IEngineModule
{
    internal static readonly Id Herbalism = BuiltIns.Base("herbalism");
    internal static readonly Id Lore = BuiltIns.Base("lore");
    internal static readonly Id Spellcraft = BuiltIns.Base("spellcraft");

    /// <summary>On a remedy: the virtue it carries, and how strong it is.</summary>
    internal static readonly Id VirtueProp = Id.Of("base", "virtue");
    internal static readonly Id PotencyProp = Id.Of("base", "potency");

    /// <summary>On a book: read already, so it teaches nothing new.</summary>
    internal static readonly Id ReadProp = Id.Of("base", "read");

    /// <summary>What a lesson costs, in the smallest coin.</summary>
    public const int LessonFee = 20;

    public void Register(HandlerRegistry registry)
    {
        registry.Register<IVerbHandler>(BuiltIns.Base("read"), new Verb(Read));
        registry.Register<IVerbHandler>(BuiltIns.Base("brew"), new Verb(Brew));
        registry.Register<IVerbHandler>(BuiltIns.Base("study"), new Verb(Study));
        registry.Register<IVerbHandler>(BuiltIns.Base("knowledge"), new Verb(Notes));
        registry.Register<IItemBehaviour>(BuiltIns.Base("herb"), new HerbBehaviour());
        registry.Register<IItemBehaviour>(BuiltIns.Base("book"), new PassiveBehaviour());
        registry.Register<IItemBehaviour>(BuiltIns.Base("remedy"), new RemedyBehaviour());
    }

    /// <summary>Applies a virtue to someone at a strength: meters change for good, attributes for a while.</summary>
    internal static void Apply(GameSession game, Entity who, VirtueDefinition virtue, double strength, Cause cause)
    {
        foreach (var (key, amount) in virtue.Stats)
        {
            var stat = Id.Qualify(key, "base");
            if (!game.Stats.Catalogue.Contains(stat))
            {
                continue;
            }

            var meter = game.Stats.Catalogue[stat].Kind == StatKind.Meter;
            game.Ledger.Adjust(who.Id, stat, amount * strength, cause, meter ? Duration.Permanent : Duration.For(game.Clock.Now, TimeSpan.FromHours(virtue.Hours)));
        }
    }

    private static void Read(ActionContext c)
    {
        var game = c.Game;
        if (c.Frame.DirectObject is not { } phrase)
        {
            c.Fail("Read what?");
            return;
        }

        if (c.One(phrase) is not { } found)
        {
            return;
        }

        if (c.EntityOf(found) is not { } book || !game.Items.Has(book, "book"))
        {
            c.Say(CoreVerbs.Describe(c, found));
            return;
        }

        var name = game.Items.Definite(book);
        var parameters = game.Items.Parameters(book, "book");
        if (parameters.GetValueOrDefault("text") is { } text)
        {
            c.Say(text);
        }

        c.Elapsed = TimeSpan.FromMinutes(30);
        if (book.Flag(ReadProp))
        {
            c.Say($"You leaf through {name} again, but it has nothing more to teach you.");
            return;
        }

        var kind = parameters.GetValueOrDefault("teaches") ?? "herbs";
        var count = (int.TryParse(parameters.GetValueOrDefault("count"), out var n) ? n : 2) + game.Knowledge.Insight(c.Actor, Lore);
        var accuracy = double.TryParse(parameters.GetValueOrDefault("accuracy"), NumberStyles.Float, CultureInfo.InvariantCulture, out var a) ? a : 0.8;
        var cause = c.Cause($"you read {name}");
        var learned = new List<string>();
        for (var i = 0; i < count; i++)
        {
            if (game.Knowledge.TeachOne(c.Actor, kind, accuracy, cause) is { } line)
            {
                learned.Add(line);
            }
        }

        c.Ledger.SetFlag(book.Id, ReadProp, true, cause);
        if (game.Content.Skills.ContainsKey(Lore))
        {
            game.Skills.Practise(c.Actor.Id, Lore, 2, cause);
        }

        c.Say(learned.Count == 0
            ? $"You read {name} closely, but it tells you nothing you don't already know."
            : $"You read {name} closely and make notes. {string.Join(' ', learned)} (Your JOURNAL keeps what you've learned.)");
    }

    /// <summary>Steeps a plant over a fire into a draught carrying its virtue, stronger than the raw leaf.</summary>
    private static void Brew(ActionContext c)
    {
        var game = c.Game;
        if (c.Frame.DirectObject is not { } phrase)
        {
            c.Fail("Brew what? (BREW THE YARROW, by a fire)");
            return;
        }

        if (c.One(phrase) is not { } found)
        {
            return;
        }

        if (c.EntityOf(found) is not { } herb || !game.Items.Has(herb, "herb") || !game.Items.IsCarriedBy(herb, c.Actor))
        {
            c.Fail(c.EntityOf(found) is { } thing && game.Items.Has(thing, "herb") ? "You'd need to be holding it." : "That won't brew into anything.");
            return;
        }

        if (!NeedsSystem.NearFire(game, c.Actor))
        {
            c.Fail("You'd need a fire to brew over.");
            return;
        }

        var name = game.Items.Definite(herb);
        var cause = c.Cause($"you brew {name}");
        var virtue = game.Knowledge.VirtueOf(herb.Template);
        var level = game.Content.Skills.ContainsKey(Herbalism) ? game.Skills.Level(c.Actor.Id, Herbalism) : 0;
        c.Ledger.Despawn(herb.Id, cause);
        var draught = game.Items.Spawn(BuiltIns.Base("remedy"), cause, c.Actor.Id);
        if (virtue is not null)
        {
            c.Ledger.SetProperty(draught.Id, VirtueProp, virtue.Id.ToString(), cause);
        }

        c.Ledger.SetProperty(draught.Id, PotencyProp, (1 + (level / 50.0)).ToString("0.##", CultureInfo.InvariantCulture), cause);
        c.Ledger.SetProperty(draught.Id, Id.Of("base", "brewed-from"), herb.Template.ToString(), cause);
        if (game.Content.Skills.ContainsKey(Herbalism))
        {
            game.Skills.Practise(c.Actor.Id, Herbalism, 2, cause);
        }

        c.Elapsed = TimeSpan.FromMinutes(20);
        var believed = game.Knowledge.Believed(c.Actor, herb.Template);
        c.Say($"You steep {name} over the fire and strain it into a draught." + (believed is null ? " What it will do, you can't yet say." : $" If you're right about it, it {believed.Effect}."));
    }

    /// <summary>Pays someone who knows plants or the words of power to teach you one thing.</summary>
    private static void Study(ActionContext c)
    {
        var game = c.Game;
        var phrase = c.Frame.DirectObject ?? c.Frame.Find("with", "under", "from");
        Entity? teacher = null;
        if (phrase is not null)
        {
            if (c.One(phrase) is not { } found)
            {
                return;
            }

            teacher = c.EntityOf(found);
        }

        if (teacher is not { Kind: EntityKind.Npc } || teacher.Flag(Props.Dead) || teacher.Flag(PeopleService.Asleep))
        {
            c.Fail("Study with whom? (STUDY WITH THE HERBALIST)");
            return;
        }

        var level = (Id skill) => game.Content.Skills.ContainsKey(skill) ? game.Skills.Level(teacher.Id, skill) : 0;
        var kinds = new List<string>();
        if (level(Herbalism) >= 1)
        {
            kinds.Add("herbs");
        }

        if (level(Spellcraft) >= 1 || level(Lore) >= 3)
        {
            kinds.Add("words");
        }

        if (c.Frame.Topic is { } topic && topic.Contains("word", StringComparison.OrdinalIgnoreCase))
        {
            kinds.RemoveAll(k => k != "words");
        }

        if (kinds.Count == 0)
        {
            c.Fail($"{c.Game.People.Subject(teacher)} shakes their head. “I've nothing to teach you, friend.”");
            return;
        }

        var cause = c.Cause($"you study with {teacher.Name}");
        var obliged = game.Stats.Value(teacher.Id, new StatKey(CoreStats.Obligation, c.Actor.Id)) >= 10;
        var fee = obliged ? 0 : LessonFee;
        if (fee > 0 && !game.Purse.CanAfford(c.Actor, fee))
        {
            c.Fail($"“My teaching's worth {game.Purse.Describe(fee)},” says {c.Game.People.Called(teacher)}. You haven't got it.");
            return;
        }

        string? lesson = null;
        foreach (var kind in kinds)
        {
            lesson = game.Knowledge.TeachOne(c.Actor, kind, 0.95, cause);
            if (lesson is not null)
            {
                break;
            }
        }

        if (lesson is null)
        {
            c.Fail($"“You know all I could tell you,” says {c.Game.People.Called(teacher)}.");
            return;
        }

        if (obliged)
        {
            c.Ledger.Adjust(teacher.Id, new StatKey(CoreStats.Obligation, c.Actor.Id), -10, cause);
        }
        else
        {
            game.Purse.Pay(c.Actor, fee, cause);
            game.Purse.Give(teacher, fee, cause);
        }

        var skill = kinds[0] == "herbs" ? Herbalism : Lore;
        if (game.Content.Skills.ContainsKey(skill))
        {
            game.Skills.Practise(c.Actor.Id, skill, 2, cause);
        }

        c.Elapsed = TimeSpan.FromHours(1);
        c.Say($"{c.Game.People.Subject(teacher)} {(obliged ? "teaches you for nothing, for the debt between you" : $"takes {game.Purse.Describe(fee)} and talks with you for an hour")}. You learn this: {lesson}");
    }

    private static void Notes(ActionContext c)
    {
        var notes = c.Game.Knowledge.Notes(c.Actor).ToList();
        c.Say(notes.Count == 0
            ? "You know nothing yet of plants' virtues or the words of power. Books, teachers and careful tasting will tell you."
            : string.Join('\n', notes));
    }
}

/// <summary>A plant: tasting it raw tries its virtue at half strength, and tells you what it is.</summary>
internal sealed class HerbBehaviour : IItemBehaviour
{
    public bool Handle(Id verb, ItemContext c)
    {
        if (verb.Name != "eat")
        {
            return false;
        }

        if (!ItemBehaviourHelpers.Holding(c))
        {
            return true;
        }

        var a = c.Action;
        var game = a.Game;
        var name = game.Items.Definite(c.Item);
        var cause = a.Cause($"you taste {name}");
        var virtue = game.Knowledge.VirtueOf(c.Item.Template);
        var hints = game.Content.Items.GetValueOrDefault(c.Item.Template) is { } definition ? Knowledge.HintsOf(definition) : [];
        var taste = hints.FirstOrDefault(h => h is "bitter" or "sweet" or "sour" or "peppery" or "aromatic" or "resinous") ?? "green";
        a.Ledger.Despawn(c.Item.Id, cause);
        if (game.Content.Skills.ContainsKey(KnowledgeVerbs.Herbalism))
        {
            game.Skills.Practise(a.Actor.Id, KnowledgeVerbs.Herbalism, 2, cause);
        }

        if (virtue is null)
        {
            a.Say($"You chew {name}. It tastes {taste}, and does nothing at all.");
            return true;
        }

        KnowledgeVerbs.Apply(game, a.Actor, virtue, 0.5, cause);
        var news = game.Knowledge.Learn(a.Actor, c.Item.Template, virtue, cause);
        a.Say($"You chew {name}. It tastes {taste}. {virtue.Feel}"
            + (news ? $" So {game.Knowledge.HerbName(c.Item.Template)} {virtue.Effect}. You make a note of it." : string.Empty));
        if (virtue.Harmful)
        {
            CombatSystem.CheckDeath(game, a.Output, "The poison takes you. The world spins, and goes dark.");
        }

        return true;
    }
}

/// <summary>A brewed draught: drinking it gives its plant's virtue at full strength or better.</summary>
internal sealed class RemedyBehaviour : IItemBehaviour
{
    public bool Handle(Id verb, ItemContext c)
    {
        if (verb.Name != "drink")
        {
            return false;
        }

        if (!ItemBehaviourHelpers.Holding(c))
        {
            return true;
        }

        var a = c.Action;
        var game = a.Game;
        var cause = a.Cause("you drink the draught");
        var virtue = c.Item.Property(KnowledgeVerbs.VirtueProp) is { } id && Id.TryParse(id, out var key) ? game.Content.Virtues.GetValueOrDefault(key) : null;
        var potency = double.TryParse(c.Item.Property(KnowledgeVerbs.PotencyProp), NumberStyles.Float, CultureInfo.InvariantCulture, out var p) ? p : 1;
        var herb = c.Item.Property(Id.Of("base", "brewed-from")) is { } from && Id.TryParse(from, out var h) ? h : default;
        a.Ledger.Despawn(c.Item.Id, cause);
        if (virtue is null)
        {
            a.Say("You drink the draught down. It tastes of hot water and weeds, and does nothing.");
            return true;
        }

        KnowledgeVerbs.Apply(game, a.Actor, virtue, potency, cause);
        var news = !herb.IsEmpty && game.Knowledge.Learn(a.Actor, herb, virtue, cause);
        a.Say($"You drink the draught down. {virtue.Feel}" + (news ? $" So {game.Knowledge.HerbName(herb)} {virtue.Effect}." : string.Empty));
        if (virtue.Harmful)
        {
            CombatSystem.CheckDeath(game, a.Output, "The poison takes you. The world spins, and goes dark.");
        }

        return true;
    }
}
