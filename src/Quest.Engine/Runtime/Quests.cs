using System.Globalization;
using System.Text.RegularExpressions;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;

namespace Quest.Engine.Runtime;

/// <summary>
/// Moves quests through their stage graphs. A quest's progress is a fact on the player named by the
/// quest's id, holding the id of the last stage reached, so other conditions and packs can read it.
/// Stages name roles, not people: each role is bound to whoever holds it, and when they're gone
/// the part passes on (kin, friends, those who heard the news...) and the narrator says so. A stage
/// left waiting too long runs its fallbacks: a rumour surfaces, or the world moves on without you.
/// The story bends; it never breaks.
/// </summary>
internal sealed partial class QuestSystem : ITurnSystem
{
    private static readonly Id GaveFact = Id.Of("base", "gave");

    public void AfterAction(GameSession game, GameOutput output, TimeSpan elapsed) => Advance(game, output);

    /// <summary>The id of the last stage reached, or null if the quest hasn't started.</summary>
    internal static string? StageOf(GameSession game, QuestDefinition quest) =>
        game.World.Fact(new FactKey(quest.Id, game.Player.Id));

    internal static void Advance(GameSession game, GameOutput output)
    {
        if (!game.MainQuest)
        {
            return;
        }

        foreach (var quest in game.Content.Quests.Values.OrderBy(q => q.Id))
        {
            Recast(game, output, quest);

            // Several stages can fall at once: finding the thing and handing it over in one turn.
            while (!game.Over && Candidates(game, quest).FirstOrDefault(s => Met(game, quest, s)) is { } stage)
            {
                Reach(game, output, quest, stage);
                Recast(game, output, quest);
            }

            if (!game.Over)
            {
                Nudge(game, output, quest);
            }
        }
    }

    /// <summary>The stages that could come next: the first stage, the current one's <c>next</c>, or the one after it.</summary>
    private static IEnumerable<QuestStageDefinition> Candidates(GameSession game, QuestDefinition quest)
    {
        var current = StageOf(game, quest);
        if (current is null)
        {
            return quest.Stages.Count > 0 ? [quest.Stages[0]] : [];
        }

        var index = IndexOf(quest, current);
        if (index < 0 || quest.Stages[index].Ends)
        {
            return [];
        }

        var stage = quest.Stages[index];
        return stage.Next.Count > 0
            ? stage.Next.Select(n => IndexOf(quest, n)).Where(i => i >= 0).Select(i => quest.Stages[i])
            : index + 1 < quest.Stages.Count ? [quest.Stages[index + 1]] : [];
    }

    private static int IndexOf(QuestDefinition quest, string stage)
    {
        for (var i = 0; i < quest.Stages.Count; i++)
        {
            if (quest.Stages[i].Id == stage)
            {
                return i;
            }
        }

        return -1;
    }

    private static void Reach(GameSession game, GameOutput output, QuestDefinition quest, QuestStageDefinition stage)
    {
        var cause = Cause.Of($"{quest.Name}: {stage.Id}");
        game.Ledger.SetFact(new FactKey(quest.Id, game.Player.Id), stage.Id, cause);
        game.Ledger.SetFact(new FactKey(Key(quest, "at", stage.Id), game.Player.Id), game.Clock.Now.TotalSeconds.ToString(CultureInfo.InvariantCulture), cause);
        if (TextFor(game, quest, stage) is { } text)
        {
            output.Say(text);
        }

        Effects(game, quest, stage, cause);

        if (stage.Points > 0 && stage.Text is not null)
        {
            game.Gossip.Deed("deed", game.Player, cause, string.Empty, quest.Name);
        }

        if (stage.Points > 0)
        {
            game.AddScore(stage.Points, output, cause.Text);
        }

        if (stage.Ends)
        {
            game.Over = true;
            output.Add(OutputKind.Heading, "*** The story is complete ***");
            output.Add(OutputKind.Score, CombatSystem.ScoreLine(game));
            output.Add(OutputKind.Notice, "You can UNDO, RESTORE a saved game or QUIT.");
        }
    }

    /// <summary>What reaching a stage does to the world: a price on your head or a pardon, standing, gifts, facts.</summary>
    private static void Effects(GameSession game, QuestDefinition quest, QuestStageDefinition stage, Cause cause)
    {
        var player = game.Player;
        if (stage.Pardon)
        {
            game.Ledger.SetProperty(player.Id, Stealth.Bounty, null, cause);
        }

        if (stage.Bounty != 0)
        {
            var bounty = Math.Max(0, game.Stealth.BountyOf(player) + stage.Bounty);
            game.Ledger.SetProperty(player.Id, Stealth.Bounty, bounty > 0 ? bounty.ToString(CultureInfo.InvariantCulture) : null, cause);
        }

        foreach (var (name, delta) in stage.Standing.OrderBy(s => s.Key, StringComparer.Ordinal))
        {
            var id = Id.Qualify(name, quest.Id.Namespace);
            if (quest.Roles.ContainsKey(name))
            {
                if (Holder(game, quest, name) is { } member && game.Factions.FactionOf(member) is { } theirs)
                {
                    game.Factions.Shift(theirs, delta, cause);
                }
            }
            else if (game.Content.Factions.GetValueOrDefault(id) is { } faction)
            {
                game.Factions.Shift(faction, delta, cause);
            }
            else if (game.Content.Faiths.GetValueOrDefault(id) is { } faith)
            {
                game.Factions.Shift(faith, delta, cause);
            }
        }

        foreach (var item in stage.Gives)
        {
            game.Items.Spawn(item, cause, player.Id);
        }

        foreach (var (item, role) in stage.Plants.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (Holder(game, quest, role) is { } keeper)
            {
                game.Items.Spawn(Id.Qualify(item, quest.Id.Namespace), cause, keeper.Id);
            }
        }

        foreach (var fact in stage.Sets)
        {
            game.Ledger.SetFact(new FactKey(fact, player.Id), "true", cause);
        }

        // Being told where someone lives is enough to find the way there: GO TO it works from now on.
        foreach (var role in quest.Roles.Keys.Where(r => $"{stage.Text}{stage.Journal}".Contains($"{{{r}:where}}", StringComparison.Ordinal)))
        {
            if (Holder(game, quest, role) is { } holder && (game.People.HomeOf(holder) ?? holder.Position) is { } home
                && game.Overland.SettlementAt(home) is { } settlement)
            {
                game.Overland.Learn(player, [settlement], cause);
            }
        }
    }

    private static string? TextFor(GameSession game, QuestDefinition quest, QuestStageDefinition stage)
    {
        var recast = stage.TextRecast is not null && quest.Roles.Keys.Any(r => (stage.Text ?? string.Empty).Contains($"{{{r}}}", StringComparison.Ordinal) && WasRecast(game, quest, r));
        return Fill(game, quest, recast ? stage.TextRecast : stage.Text);
    }

    /// <summary>Puts the names of whoever plays each role into a line.</summary>
    private static string? Fill(GameSession game, QuestDefinition quest, string? text)
    {
        if (text is null)
        {
            return null;
        }

        foreach (var role in quest.Roles.Keys)
        {
            var holder = Holder(game, quest, role);
            if (text.Contains($"{{{role}:where}}", StringComparison.Ordinal))
            {
                text = text.Replace($"{{{role}:where}}", Where(game, holder), StringComparison.Ordinal);
            }

            text = text.Replace($"{{{role}}}", holder?.Name ?? "someone", StringComparison.Ordinal);
        }

        return text;
    }

    /// <summary>Where someone lives, as the narrator would say it: their settlement, or the place they're in.</summary>
    private static string Where(GameSession game, Entity? who)
    {
        if (who is null)
        {
            return "somewhere";
        }

        var home = game.People.HomeOf(who) ?? who.Position;
        if (home is { } at && game.Overland.SettlementAt(at) is { } settlement)
        {
            return settlement.Name;
        }

        return game.PlaceOf(who)?.Name ?? "somewhere";
    }

    // Roles.

    /// <summary>Whoever plays a role now: bound already, or the first NPC carrying its tag.</summary>
    internal static Entity? Holder(GameSession game, QuestDefinition quest, string role)
    {
        if (game.World.Fact(new FactKey(Key(quest, "role", role), game.Player.Id)) is { } bound
            && long.TryParse(bound, CultureInfo.InvariantCulture, out var id) && game.World.Find(new EntityId(id)) is { } holder)
        {
            return holder;
        }

        if (!quest.Roles.TryGetValue(role, out var definition))
        {
            return null;
        }

        // A shortlist: one of the authored candidates is drawn for this seed.
        if (definition.Pick.Count > 0)
        {
            Entity? Carrying(string t) => game.World.Entities.Where(e => e.Kind == EntityKind.Npc && game.People.RolesOf(e).Contains(t)).MinBy(e => e.Id.Value);
            var draw = PeopleService.Seeded(game.Seed, $"pick:{quest.Id}").Next(int.MaxValue);
            return Carrying(definition.Pick[draw % definition.Pick.Count]) ?? definition.Pick.Select(Carrying).OfType<Entity>().FirstOrDefault();
        }

        // The living holder, or one who died before the quest noticed them, so the part can pass on.
        var tag = definition.Role ?? role;
        return game.People.RoleHolder(tag)
            ?? game.World.Entities.Where(e => e.Kind == EntityKind.Npc && game.People.RolesOf(e).Contains(tag)).MinBy(e => e.Id.Value);
    }

    private static Entity? First(GameSession game, QuestDefinition quest, string role) =>
        game.World.Fact(new FactKey(Key(quest, "first", role), game.Player.Id)) is { } first
        && long.TryParse(first, CultureInfo.InvariantCulture, out var id) ? game.World.Find(new EntityId(id)) : null;

    private static bool WasRecast(GameSession game, QuestDefinition quest, string role) =>
        First(game, quest, role) is { } first && Holder(game, quest, role) is { } now && first != now;

    /// <summary>Binds each role to its holder, and passes on the part of anyone who has died.</summary>
    private static void Recast(GameSession game, GameOutput output, QuestDefinition quest)
    {
        foreach (var (role, definition) in quest.Roles.OrderBy(r => r.Key, StringComparer.Ordinal))
        {
            var holder = Holder(game, quest, role);
            if (holder is null)
            {
                continue;
            }

            var cause = Cause.Of($"{quest.Name}: {role}");
            if (First(game, quest, role) is null)
            {
                game.Ledger.SetFact(new FactKey(Key(quest, "first", role), game.Player.Id), holder.Id.Value.ToString(CultureInfo.InvariantCulture), cause);
                game.Ledger.SetFact(new FactKey(Key(quest, "role", role), game.Player.Id), holder.Id.Value.ToString(CultureInfo.InvariantCulture), cause);
            }

            if (!holder.Flag(Props.Dead))
            {
                continue;
            }

            if (Successor(game, holder, definition.Recast) is not { } next)
            {
                continue;
            }

            game.Ledger.SetFact(new FactKey(Key(quest, "role", role), game.Player.Id), next.Id.Value.ToString(CultureInfo.InvariantCulture), cause);
            var tag = definition.Role ?? role;
            var roles = game.People.RolesOf(next);
            if (!roles.Contains(tag))
            {
                game.Ledger.SetProperty(next.Id, PeopleService.RolesProp, string.Join(',', roles.Append(tag)), cause);
            }

            // Only worth saying once the player is involved.
            if (StageOf(game, quest) is not null && !game.Over)
            {
                var line = definition.Text ?? "({was} is gone. If this is to be put right now, it will be with {now}.)";
                output.Add(OutputKind.Notice, line.Replace("{was}", holder.Name, StringComparison.Ordinal).Replace("{now}", next.Name, StringComparison.Ordinal));
            }
        }
    }

    /// <summary>Who takes a dead holder's part, by the role's recast chain.</summary>
    private static Entity? Successor(GameSession game, Entity dead, IReadOnlyList<string> chain)
    {
        var people = game.People;
        var living = game.World.Entities.Where(e => e.Kind == EntityKind.Npc && e != dead && !e.Flag(Props.Dead)).OrderBy(e => e.Id.Value).ToList();
        foreach (var step in chain)
        {
            var found = step switch
            {
                "kin" => people.BondsOf(dead).Where(b => PeopleService.Bonds.Kin.Contains(b.Bond) && !b.Other.Flag(Props.Dead)).Select(b => b.Other).FirstOrDefault(),
                "friend" => people.BondsOf(dead).Where(b => b.Bond == PeopleService.Bonds.Friend && !b.Other.Flag(Props.Dead)).Select(b => b.Other).FirstOrDefault(),
                "heard" => living.FirstOrDefault(e => game.Gossip.Known(e).Any(r => r.Subject == dead)),
                "faction" => game.Factions.FactionOf(dead) is { } faction ? living.FirstOrDefault(e => game.Factions.FactionOf(e) == faction) : null,
                "occupation" => people.OccupationOf(dead) is { } trade ? living.FirstOrDefault(e => people.OccupationOf(e) == trade) : null,
                "fond" => living.Where(e => people.RegardFor(e, dead) > 0).OrderByDescending(e => people.RegardFor(e, dead)).FirstOrDefault(),
                "anyone" => living.FirstOrDefault(),
                _ => null,
            };
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    // Fallbacks.

    /// <summary>Runs the current stage's fallbacks whose time has come, each once, in order.</summary>
    private static void Nudge(GameSession game, GameOutput output, QuestDefinition quest)
    {
        if (StageOf(game, quest) is not { } current || IndexOf(quest, current) is var index && (index < 0 || quest.Stages[index].Ends))
        {
            return;
        }

        var stage = quest.Stages[index];
        if (stage.Fallbacks.Count == 0 || !double.TryParse(game.World.Fact(new FactKey(Key(quest, "at", stage.Id), game.Player.Id)), CultureInfo.InvariantCulture, out var since))
        {
            return;
        }

        var waited = TimeSpan.FromSeconds(game.Clock.Now.TotalSeconds - since);
        for (var i = 0; i < stage.Fallbacks.Count; i++)
        {
            var fallback = stage.Fallbacks[i];
            var fired = new FactKey(Key(quest, "nudge", $"{stage.Id}-{i}"), game.Player.Id);
            if (game.World.HasFact(fired) || waited < Span(fallback.After))
            {
                continue;
            }

            var cause = Cause.Of($"{quest.Name}: the world moves on");
            game.Ledger.SetFact(fired, "true", cause);
            if (Fill(game, quest, fallback.Text) is { } text)
            {
                output.Add(OutputKind.Notice, text);
            }

            if (!fallback.Sets.IsEmpty)
            {
                game.Ledger.SetFact(new FactKey(fallback.Sets, game.Player.Id), "true", cause);
            }

            if (fallback.Reach && Candidates(game, quest).FirstOrDefault() is { } next)
            {
                Reach(game, output, quest, next);
                return;
            }
        }
    }

    /// <summary>"2 days", "6 hours", "30 minutes".</summary>
    internal static TimeSpan Span(string text)
    {
        var match = SpanPattern().Match(text.Trim());
        if (!match.Success)
        {
            throw new FormatException($"'{text}' is not a length of time (try \"2 days\" or \"6 hours\").");
        }

        var amount = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        return match.Groups[2].Value[0] switch
        {
            'd' => TimeSpan.FromDays(amount),
            'h' => TimeSpan.FromHours(amount),
            _ => TimeSpan.FromMinutes(amount),
        };
    }

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)\s*(days?|hours?|minutes?|d|h|m)$", RegexOptions.IgnoreCase)]
    private static partial Regex SpanPattern();

    /// <summary>A fact id private to a quest: <c>pack:quest-kind-name</c>.</summary>
    private static Id Key(QuestDefinition quest, string kind, string name)
    {
        var part = Regex.Replace($"{quest.Id.Name}-{kind}-{name}".ToLowerInvariant(), "[^a-z0-9-]", "-");
        return Id.Of(quest.Id.Namespace, part);
    }

    // The journal.

    /// <summary>What the journal says: each quest begun, with the latest entry, finished ones last.</summary>
    internal static string Journal(GameSession game)
    {
        var open = new List<string>();
        var done = new List<string>();
        foreach (var quest in game.Content.Quests.Values.Where(_ => game.MainQuest).OrderBy(q => q.Id))
        {
            if (StageOf(game, quest) is not { } current || IndexOf(quest, current) is var index && index < 0)
            {
                continue;
            }

            var entry = quest.Stages.Take(index + 1).Reverse().Select(s => s.Journal).FirstOrDefault(j => j is not null);
            if (entry is null)
            {
                continue;
            }

            if (quest.Stages[index].Ends)
            {
                done.Add($"{quest.Name} (done): {Fill(game, quest, entry)}");
            }
            else
            {
                open.Add($"{quest.Name}: {Fill(game, quest, entry)}");
            }
        }

        open.AddRange(game.Radiant.JournalLines());
        var notes = game.Knowledge.Notes(game.Player).ToList();
        return open.Count + done.Count + notes.Count == 0 ? "Your journal is empty. Nobody has asked anything of you yet." : string.Join('\n', open.Concat(done).Concat(notes));
    }

    // Conditions.

    private static bool Met(GameSession game, QuestDefinition quest, QuestStageDefinition stage) =>
        stage.When.All(conditions => conditions.All(c => c.Key switch
        {
            // Together, "gave" and "gave-to" mean that item, to that person.
            "gave" when conditions.TryGetValue("gave-to", out var role) => GaveTo(game, quest, c.Value, role),
            "gave-to" when conditions.ContainsKey("gave") => true,
            _ => Holds(game, quest, c.Key, c.Value),
        }));

    private static bool GaveTo(GameSession game, QuestDefinition quest, string item, string role)
    {
        var wanted = Id.Qualify(item, quest.Id.Namespace);
        return Holder(game, quest, role) is { } to && game.World.Facts.Any(f => f.Key.Fact == GaveFact && f.Key.Subject == game.Player.Id && f.Key.Other == to.Id
            && Id.TryParse(f.Value, out var given) && game.Content.IsA<ItemDefinition>(given, wanted));
    }

    private static bool Holds(GameSession game, QuestDefinition quest, string kind, string value)
    {
        var player = game.Player;
        var pack = quest.Id.Namespace;
        switch (kind)
        {
            case "fact":
                return game.World.Fact(new FactKey(Id.Qualify(value, pack), player.Id)) is { } v && v != "false";
            case "not-fact":
                return game.World.Fact(new FactKey(Id.Qualify(value, pack), player.Id)) is null or "false";
            case "has":
                var item = Id.Qualify(value, pack);
                return game.Items.AllCarried(player).Any(i => game.Content.IsA<ItemDefinition>(i.Template, item));
            case "gave":
                var given = Id.Qualify(value, pack);
                return game.World.Facts.Any(f => f.Key.Fact == GaveFact && f.Key.Subject == player.Id && Id.TryParse(f.Value, out var g) && game.Content.IsA<ItemDefinition>(g, given));
            case "gave-to":
                var to = Holder(game, quest, value);
                return to is not null && game.World.Facts.Any(f => f.Key.Fact == GaveFact && f.Key.Subject == player.Id && f.Key.Other == to.Id);
            case "in":
                var place = Id.Qualify(value, pack).ToString();
                for (var p = game.CurrentPlace; p is not null; p = p.Parent)
                {
                    if (p.Key == place)
                    {
                        return true;
                    }
                }

                return false;
            case "at":
                // Any place that serves: tagged so, or (for shrine) any faith's shrine or holy site.
                for (var p = game.CurrentPlace; p is not null; p = p.Parent)
                {
                    if (p.Area?.Tags.Contains(value) == true)
                    {
                        return true;
                    }
                }

                return value == "shrine" ? game.Factions.ShrineHere() is not null
                    : value.StartsWith("shrine:", StringComparison.Ordinal) && game.Factions.ShrineHere() is { } faith && (faith.Id.Name == value[7..] || faith.Id.ToString() == value[7..]);
            case "near":
                return Holder(game, quest, value) is { } near && !near.Flag(Props.Dead) && game.CurrentPlace is { } here && game.PlaceOf(near) == here;
            case "alive":
                return Holder(game, quest, value) is { } alive && !alive.Flag(Props.Dead);
            case "dead":
                return (First(game, quest, value) ?? Holder(game, quest, value)) is { } dead && dead.Flag(Props.Dead);
            case "recast":
                return WasRecast(game, quest, value);
            case "stage":
                var current = StageOf(game, quest);
                return current is not null && IndexOf(quest, value) >= 0 && (Reached(game, quest, value) || (quest.Stages.All(st => st.Next.Count == 0) && IndexOf(quest, current) >= IndexOf(quest, value)));
            case "not-stage":
                return !Reached(game, quest, value);
            case "after":
                // Time since the quest began: a deadline that runs whatever stage you're at.
                var first = quest.Stages.Count > 0 ? quest.Stages[0].Id : null;
                return first is not null
                    && double.TryParse(game.World.Fact(new FactKey(Key(quest, "at", first), player.Id)), CultureInfo.InvariantCulture, out var began)
                    && game.Clock.Now.TotalSeconds - began >= Span(value).TotalSeconds;
            default:
                throw new InvalidOperationException($"Quest {quest.Id} uses an unknown condition '{kind}'.");
        }
    }

    private static bool Reached(GameSession game, QuestDefinition quest, string stage) =>
        StageOf(game, quest) == stage || game.World.HasFact(new FactKey(Key(quest, "at", stage), game.Player.Id));
}
