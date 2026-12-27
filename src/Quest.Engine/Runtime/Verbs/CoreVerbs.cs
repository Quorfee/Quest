using System.Globalization;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Parsing;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Time;
using Quest.Engine.World;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>Looking, examining, inventory, waiting and the meta commands.</summary>
internal sealed class CoreVerbs : IEngineModule
{
    public void Register(HandlerRegistry registry)
    {
        registry.Register<IVerbHandler>(BuiltIns.Base("look"), new Verb(Look));
        registry.Register<IVerbHandler>(BuiltIns.Base("examine"), new Verb(Examine));
        registry.Register<IVerbHandler>(BuiltIns.Base("inventory"), new Verb(Inventory));
        registry.Register<IVerbHandler>(BuiltIns.Base("wait"), new Verb(Wait));
        registry.Register<IVerbHandler>(BuiltIns.Base("sleep"), new Verb(Sleep));
        registry.Register<IVerbHandler>(BuiltIns.Base("time"), new Verb(Time));
        registry.Register<IVerbHandler>(BuiltIns.Base("status"), new Verb(Status));
        registry.Register<IVerbHandler>(BuiltIns.Base("score"), new Verb(Score));
        registry.Register<IVerbHandler>(BuiltIns.Base("undo"), new Verb(Undo));
        registry.Register<IVerbHandler>(BuiltIns.Base("help"), new Verb(Help));
        registry.Register<IVerbHandler>(BuiltIns.Base("quit"), new Verb(Quit));
    }

    private static void Look(ActionContext c)
    {
        if (c.Frame.DirectObject is not null || c.Frame.Indirect is not null)
        {
            Examine(c);
            return;
        }

        c.Game.Describer.Describe(c.Actor, c.Output, full: true);
        c.Described = true;
    }

    private static void Examine(ActionContext c)
    {
        var phrase = c.Frame.DirectObject ?? c.Frame.Indirect?.Noun;
        if (phrase is null)
        {
            c.Fail("Examine what?");
            return;
        }

        var targets = c.Resolve(phrase);
        if (targets is null)
        {
            return;
        }

        foreach (var target in targets)
        {
            c.Say(Describe(c, target));
        }
    }

    internal static string Describe(ActionContext c, Referent target)
    {
        var game = c.Game;
        if (c.EntityOf(target) is { } entity)
        {
            if (entity.Kind is EntityKind.Npc or EntityKind.Creature)
            {
                return game.People.Describe(entity);
            }

            var definition = game.Items.Definition(entity);
            var lines = new List<string> { definition?.Description ?? $"You see nothing special about {game.Items.Definite(entity)}." };
            if (game.Items.Has(entity, "light-source"))
            {
                lines.Add(entity.Flag(Props.Lit) ? "It is lit." : "It is not lit.");
            }

            if (game.Items.IsContainer(entity))
            {
                if (!game.Items.IsOpenContainer(entity))
                {
                    lines.Add("It is closed.");
                }
                else
                {
                    var contents = game.Items.Contents(entity).ToList();
                    lines.Add(contents.Count == 0 ? "It is empty." : $"In it you see {game.Items.List(contents)}.");
                }
            }

            if (game.Items.ConditionSentence(entity) is { } condition)
            {
                lines.Add(condition);
            }

            if (game.Items.Has(entity, "herb") && definition is not null)
            {
                var believed = game.Knowledge.Believed(c.Actor, definition.Id);
                lines.Add(believed is not null
                    ? $"You believe it {believed.Effect}."
                    : game.Knowledge.KinHint(c.Actor, definition) ?? "What virtue it has, you don't know.");
            }

            if (entity.Property(KnowledgeVerbs.VirtueProp) is not null
                && entity.Property(Id.Of("base", "brewed-from")) is { } from && Id.TryParse(from, out var herb))
            {
                lines.Add($"It was brewed from {game.Knowledge.HerbName(herb)}." + (game.Knowledge.Believed(c.Actor, herb) is { } known ? $" You believe that {known.Effect}." : string.Empty));
            }

            if (entity.Property(Equipment.Enchanted) is { } enchanted)
            {
                lines.Add($"It is enchanted: {enchanted}.");
            }

            if (game.Stats.Catalogue.Contains(Equipment.ArmourStat) && game.Stats.Value(entity.Id, Equipment.ArmourStat) is > 0 and var armour)
            {
                lines.Add(armour >= 25 ? "It would turn a heavy blow." : armour >= 10 ? "It would turn a fair blow." : "It would soften a blow.");
            }

            if (entity.Flag(Props.Worn))
            {
                lines.Add("You are wearing it.");
            }
            else if (entity.Flag(Props.Wielded))
            {
                lines.Add("You have it in hand.");
            }

            return string.Join(' ', lines);
        }

        if (target.Key.StartsWith('p') && game.Places.Find(target.Key[1..]) is { } place)
        {
            return place == game.PlaceOf(c.Actor)
                ? place.Area?.Description ?? $"You are in {place.Name}."
                : place.Area?.Description is { } d ? d : $"You see {place.Name}.";
        }

        if (target.Key.StartsWith('f') && game.PlaceOf(c.Actor) is { } here
            && game.FeaturesOf(here).FirstOrDefault(f => $"f{f.Key}" == target.Key) is { } feature)
        {
            var material = feature.Material.IsEmpty ? null : game.Content.Materials.GetValueOrDefault(feature.Material);
            var words = material?.Adjectives.Count > 0 ? $"{Text.List(material.Adjectives)} {material.Name}" : material?.Name;
            var count = feature.Count > 1 && feature.Kind.Name is "wood" ? $" You count {feature.Count} trees." : string.Empty;
            return Text.Sentence($"{feature.Name}{(words is null ? string.Empty : $", of {words}")}") + count;
        }

        return $"You see nothing special about the {target.Name}.";
    }

    private static void Inventory(ActionContext c)
    {
        var items = c.Game.Items;
        var carried = items.Contents(c.Actor).ToList();
        var coins = c.Game.Stats.Catalogue.All
            .Where(s => s.Kind == StatKind.Coin)
            .Select(s => (Stat: s, Count: (int)c.Game.Stats.Value(c.Actor.Id, s.Id)))
            .Where(x => x.Count > 0)
            .Select(x => $"{x.Count} {x.Stat.Name.ToLowerInvariant()} piece{(x.Count == 1 ? string.Empty : "s")}")
            .ToList();
        if (carried.Count == 0 && coins.Count == 0)
        {
            c.Say("You are empty-handed.");
            return;
        }

        string Line(Entity item)
        {
            var name = items.Indefinite(item);
            var notes = new List<string>();
            if (item.Flag(Props.Worn))
            {
                notes.Add("worn");
            }

            if (item.Flag(Props.Lit))
            {
                notes.Add("lit");
            }

            if (item.Flag(Props.Wielded))
            {
                notes.Add("in hand");
            }

            var inside = items.IsOpenContainer(item) ? items.Contents(item).ToList() : [];
            var contents = inside.Count > 0 ? $", containing {items.List(inside)}" : string.Empty;
            return notes.Count > 0 ? $"{name} ({string.Join(", ", notes)}){contents}" : name + contents;
        }

        c.Say($"You are carrying {Text.List(items.Describe(carried, Line).Concat(coins))}.");
    }

    private static void Wait(ActionContext c)
    {
        c.Elapsed = c.Game.Clock.Tier == TravelTier.Overland ? TimeSpan.FromHours(1) : TimeSpan.FromMinutes(10);
        c.Say("Time passes.");
    }

    /// <summary>Sleeps off fatigue: best in a bed or an inn, worst out in the open, never with foes about.</summary>
    private static void Sleep(ActionContext c)
    {
        var game = c.Game;
        if (game.PlaceOf(c.Actor) is not { } place)
        {
            c.Fail("You can't sleep here.");
            return;
        }

        if (game.BeingsIn(place).FirstOrDefault(CombatSystem.IsActiveFoe) is { } foe)
        {
            c.Fail($"Not with {game.Items.Definite(foe)} about!");
            return;
        }

        var fatigue = game.Stats.Value(c.Actor.Id, CoreStats.Fatigue);
        if (fatigue < 20)
        {
            c.Fail("You're not tired enough to sleep.");
            return;
        }

        var tags = place.Area?.Tags ?? [];
        var (rate, where) = tags.Contains("bed") || tags.Contains("inn") ? (16.0, "soundly")
            : place.IsCovered ? (12.0, "well enough")
            : (8.0, "fitfully on the hard ground");
        var hours = Math.Clamp(Math.Ceiling(fatigue / rate), 1, 8);
        var cause = c.Cause("you sleep");
        game.Ledger.Adjust(c.Actor.Id, CoreStats.Fatigue, -Math.Min(fatigue, rate * hours), cause);
        game.Ledger.SetFlag(c.Actor.Id, NeedsSystem.Sleeping, true, cause);
        c.Elapsed = TimeSpan.FromHours(hours);
        var span = hours == 1 ? "an hour" : $"{Text.Number((int)hours)} hours";
        c.Say($"You sleep {where} for {span}, and wake {(fatigue - (rate * hours) <= 5 ? "rested" : "still weary")}.");
    }

    private static void Time(ActionContext c)
    {
        var now = c.Game.Clock.Now;
        var phase = c.Game.Clock.Phase switch
        {
            DayPhase.Night => "night",
            DayPhase.Dawn => "dawn",
            DayPhase.Morning => "morning",
            DayPhase.Afternoon => "afternoon",
            DayPhase.Dusk => "dusk",
            _ => "evening",
        };
        var minute = now.Minute / 15 * 15;
        var game = c.Game;
        if (game.Content.Calendars.Count == 0)
        {
            c.Say($"It is {phase} on day {now.Day}, a little after {now.Hour:00}:{minute:00}.");
            return;
        }

        var date = game.Calendar.DateOf(now);
        var era = game.Calendar.Definition.Era is { } e ? $" {e}" : string.Empty;
        var lines = new List<string> { $"It is {phase} on {date.Spoken}, in {date.SeasonPhrase}, year {date.Year}{era}: a little after {now.Hour:00}:{minute:00}." };
        lines.AddRange(game.Calendar.FestivalsOn(now).Select(f => f.Text ?? $"Today is {f.Name}."));

        // What's coming: the weather at the western edge reaches here in a few hours.
        if (c.Actor.Position is { } here && game.Weather.HoursBehindFront(here) > 0 && game.Weather.Front.Id != game.Weather.Current.Id)
        {
            lines.Add(game.Weather.Front.Wet ? "Dark cloud is massing in the west." : "The sky looks brighter to the west.");
        }

        c.Say(string.Join(' ', lines));
    }

    private static void Status(ActionContext c)
    {
        var stats = c.Game.Stats;
        var id = c.Actor.Id;
        var lines = new List<string>();

        string Explain(Id stat)
        {
            var causes = stats.Explain(id, stat).Where(m => m.Amount < 0).Select(m => m.Cause.Text).Distinct().Take(2).ToList();
            return causes.Count > 0 ? $": {Text.List(causes)}" : string.Empty;
        }

        var health = stats.Value(id, CoreStats.Health);
        lines.Add(health switch
        {
            >= 90 => "You are in good health.",
            >= 60 => "You are bruised and sore.",
            >= 30 => "You are badly hurt.",
            _ => "You are close to death.",
        });
        var warmth = stats.Value(id, CoreStats.Warmth);
        if (warmth < 80)
        {
            lines.Add(Text.Sentence((warmth < 40 ? "You are shivering with cold" : "You are chilly") + Explain(CoreStats.Warmth)));
        }

        foreach (var (stat, words) in new[] { (CoreStats.Hunger, "hungry"), (CoreStats.Thirst, "thirsty"), (CoreStats.Fatigue, "tired") })
        {
            var value = stats.Value(id, stat);
            if (value >= 30)
            {
                lines.Add(value >= 75 ? $"You are very {words}." : $"You are a little {words}.");
            }
        }

        var skills = c.Actor.Skills.Keys
            .Select(s => (Name: c.Game.Content.Skills.GetValueOrDefault(s)?.Name ?? s.Name, Level: c.Game.Skills.Level(id, s)))
            .Where(s => s.Level > 0)
            .OrderByDescending(s => s.Level)
            .Select(s => $"{s.Name} {s.Level}")
            .ToList();
        if (skills.Count > 0)
        {
            lines.Add($"Skills: {string.Join(", ", skills)}.");
        }

        c.Say(string.Join(' ', lines));
    }

    private static void Score(ActionContext c)
    {
        var game = c.Game;
        var max = game.MaxScore > 0 ? $" out of a possible {game.MaxScore}" : string.Empty;
        c.Output.Add(OutputKind.Score, $"You have scored {game.Score}{max}, in {game.Turns} turn{(game.Turns == 1 ? string.Empty : "s")}.");
    }

    private static void Undo(ActionContext c)
    {
        if (!c.Ledger.UndoTurn())
        {
            c.Fail("There is nothing to undo.");
            return;
        }

        c.Game.Settle();
        c.Game.Over = false;
        c.Output.Add(OutputKind.Notice, "[Previous turn undone.]");
        c.Game.Describer.Describe(c.Actor, c.Output, full: false);
    }

    private static void Help(ActionContext c)
    {
        c.Say("Type what you want to do in plain words: LOOK, EXAMINE THE LAMP, TAKE ALL, GO NORTH (or just N), " +
              "PUT THE KEY IN THE CHEST, ASK THE MILLER ABOUT THE CAVE, DIG EAST, BUILD A STONE WALL WEST, MAKE A TORCH. " +
              "Directions can be shortened to N, S, E, W, NE, NW, SE, SW, U and D. " +
              "I is your inventory, L looks, X examines, Z waits and G does the last thing again. " +
              "You can chain commands: N, N, TAKE LAMP THEN LIGHT IT. " +
              "UNDO takes back your last move; SAVE and RESTORE keep your place; SCORE, TIME and STATUS tell you how you are doing. " +
              "FEEDBACK and a few words notes down what you think of the game, and CREDITS says whose work it is built on.");
    }

    private static void Quit(ActionContext c)
    {
        c.Output.Add(OutputKind.Score, $"You scored {c.Game.Score}{(c.Game.MaxScore > 0 ? $" out of {c.Game.MaxScore}" : string.Empty)} in {c.Game.Turns} turns.");
        c.Say("Farewell, traveller.");
        c.Output.Quit = true;
    }
}

/// <summary>A verb handler from a delegate, for the engine's own verbs.</summary>
internal sealed class Verb(Action<ActionContext> execute) : IVerbHandler
{
    public void Execute(ActionContext context) => execute(context);
}
