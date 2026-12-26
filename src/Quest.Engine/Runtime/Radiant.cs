using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;

namespace Quest.Engine.Runtime;

/// <summary>An errand someone has given the player.</summary>
public sealed record Job(RadiantDefinition Template, Entity Giver, Id Target, int Count, double Reward, int Day, int Progress)
{
    public bool Done => Progress >= Count;
}

/// <summary>
/// Radiant quests: errands that grow from local people's ordinary problems. A smith short of
/// charcoal, an innkeeper short of bread, a farmer with a fox at the hens. Templates in packs name
/// who asks and what for; the slots are filled from the live world (the giver's own trade, the
/// creatures about) and rewards are balanced from the goods' value or the creature's toughness.
/// Each person has at most one errand a day for you. Open errands are ledger facts, so they're saved.
/// </summary>
public sealed class Radiant(GameSession game)
{
    internal static readonly Id JobFact = Id.Of("base", "job");
    internal static readonly Id OfferedFact = Id.Of("base", "job-offered");

    /// <summary>How much more a giver thinks of you for an errand done.</summary>
    public const double Gratitude = 8;

    /// <summary>The errands the player has open.</summary>
    public IReadOnlyList<Job> Jobs() =>
        [.. game.World.Facts
            .Where(f => f.Key.Fact == JobFact && f.Key.Subject == game.Player.Id)
            .Select(f => Parse(game.World.Find(f.Key.Other), f.Value))
            .OfType<Job>()
            .OrderBy(j => j.Day).ThenBy(j => j.Giver.Id.Value)];

    public Job? JobFrom(Entity giver) => Jobs().FirstOrDefault(j => j.Giver == giver);

    /// <summary>The errand they'd ask of you today, if any: their open one, or a new one from a template.</summary>
    public Job? OfferFor(Entity npc)
    {
        if (JobFrom(npc) is { } open)
        {
            return open;
        }

        if (game.Content.Radiant.Count == 0 || npc.Kind != EntityKind.Npc || npc.Flag(Props.Dead))
        {
            return null;
        }

        // One errand a day from each person.
        var day = game.Clock.Now.Day;
        if (game.World.Fact(new FactKey(OfferedFact, game.Player.Id, npc.Id)) == day.ToString(CultureInfo.InvariantCulture))
        {
            return null;
        }

        var occupation = game.People.OccupationOf(npc);
        var dice = PeopleService.Seeded(game.Seed, $"job:{npc.Id.Value}:{day}");
        foreach (var template in game.Content.Radiant.Values.OrderBy(t => t.Id))
        {
            if (template.Givers.Count > 0 && (occupation is null || !template.Givers.Any(g => Id.Qualify(g, template.Id.Namespace) == occupation.Id)))
            {
                continue;
            }

            if (dice.NextDouble() >= template.Chance)
            {
                continue;
            }

            var targets = Targets(template, occupation);
            if (targets.Count == 0)
            {
                continue;
            }

            var target = targets[dice.Next(targets.Count)];
            var (fewest, most) = PeopleService.Range(template.Count);
            var count = dice.Next(fewest, most + 1);
            return new Job(template, npc, target, count, RewardFor(template, target, count), day, 0);
        }

        return null;
    }

    /// <summary>What a template could ask for: concrete items (or creatures) with a value.</summary>
    private List<Id> Targets(RadiantDefinition template, OccupationDefinition? occupation)
    {
        if (template.Kind == "hunt")
        {
            return [.. template.Wants.Select(w => Id.Qualify(w, template.Id.Namespace)).Where(game.Content.Creatures.ContainsKey)];
        }

        var wants = template.Wants.SelectMany(w => w == "trade"
            ? occupation?.Buys.Where(b => b != "any").Select(b => Id.Qualify(b, occupation.Id.Namespace)) ?? []
            : [Id.Qualify(w, template.Id.Namespace)]);
        return [.. wants
            .SelectMany(w => game.Content.Items.ContainsKey(w) ? [w] : game.Content.Members<ItemDefinition>(w).Select(m => m.Id))
            .Where(i => game.Content.Items.TryGetValue(i, out var item) && item.Value > 0)
            .Distinct()
            .OrderBy(i => i)];
    }

    /// <summary>A fair reward: what the goods are worth, or how tough the creature is, times the template's factor.</summary>
    public double RewardFor(RadiantDefinition template, Id target, int count)
    {
        if (template.Kind == "hunt")
        {
            var creature = game.Content.Creatures.GetValueOrDefault(target);
            var toughness = creature is null ? 4 : (creature.Stats.GetValueOrDefault("health") + creature.Stats.GetValueOrDefault("strength")) / 2;
            return Math.Max(3, Math.Round(toughness * count * template.Reward));
        }

        var value = game.Content.Items.GetValueOrDefault(target)?.Value ?? 1;
        return Math.Max(2, Math.Round(value * count * template.Reward));
    }

    /// <summary>Asking someone if there's anything you can do: they set you an errand, or remind you of one.</summary>
    public void Ask(ActionContext c, Entity npc)
    {
        if (OfferFor(npc) is not { } job)
        {
            c.Say($"{game.People.Subject(npc)} says, “Kind of you to ask, but I'm managing.”");
            return;
        }

        if (JobFrom(npc) is not null)
        {
            var left = job.Count - job.Progress;
            c.Say($"{game.People.Subject(npc)} says, “{(job.Done ? "You've done it? Good." : $"Still waiting on {Thing(job, left)}.")}”");
            return;
        }

        var cause = c.Cause($"{npc.Name} asks a favour");
        c.Ledger.SetFact(new FactKey(OfferedFact, c.Actor.Id, npc.Id), job.Day.ToString(CultureInfo.InvariantCulture), cause);
        Save(job, cause);
        c.Say($"{game.People.Subject(npc)} says, “{Fill(job, job.Template.Ask)}”");
        c.Output.Add(OutputKind.Notice, "(Your JOURNAL keeps track of it.)");
    }

    /// <summary>The player handed something over: it may be what an errand wanted.</summary>
    internal bool Gave(ActionContext c, Entity npc, Entity item)
    {
        if (JobFrom(npc) is not { Template.Kind: "fetch" } job || !game.Content.IsA<ItemDefinition>(item.Template, job.Target))
        {
            return false;
        }

        var cause = c.Cause($"you bring {npc.Name} {game.Items.Indefinite(item)}");
        job = job with { Progress = job.Progress + 1 };
        if (job.Done)
        {
            Complete(job, c.Output, cause);
        }
        else
        {
            Save(job, cause);
            c.Say($"{game.People.Subject(npc)} says, “That's one. {Text.Capitalise(Thing(job, job.Count - job.Progress))} to go.”");
        }

        return true;
    }

    /// <summary>The player killed a creature: it may be one an errand wanted dealt with.</summary>
    internal void Killed(Entity creature, GameOutput output, Cause cause)
    {
        if (creature.Property(PeopleService.CreatureProp) is not { } kind || !Id.TryParse(kind, out var id))
        {
            return;
        }

        foreach (var job in Jobs().Where(j => j.Template.Kind == "hunt" && !j.Done && j.Target == id))
        {
            var next = job with { Progress = job.Progress + 1 };
            Save(next, cause);
            if (next.Done)
            {
                output.Add(OutputKind.Notice, $"(That's the job done for {game.People.Called(job.Giver)}, who'll want to hear of it.)");
            }
        }
    }

    /// <summary>Finished hunts are paid when the player is back with the giver.</summary>
    internal void Settle(GameOutput output)
    {
        foreach (var job in Jobs().Where(j => j.Done && j.Template.Kind == "hunt"))
        {
            if (!job.Giver.Flag(Props.Dead) && !job.Giver.Flag(PeopleService.Asleep) && game.CurrentPlace is { } here && game.PlaceOf(job.Giver) == here)
            {
                Complete(job, output, Cause.Of($"{job.Giver.Name} hears the job is done"));
            }
        }
    }

    private void Complete(Job job, GameOutput output, Cause cause)
    {
        var player = game.Player;
        game.Ledger.SetFact(new FactKey(JobFact, player.Id, job.Giver.Id), null, cause);
        game.Purse.Give(player, job.Reward, cause);
        game.Ledger.Adjust(job.Giver.Id, new StatKey(PeopleService.Regard, player.Id), Gratitude, cause);
        if (game.Factions.FactionOf(job.Giver) is { } faction)
        {
            game.Factions.Shift(faction, 3, cause);
        }

        output.Say($"{game.People.Subject(job.Giver)} says, “{Fill(job, job.Template.Thanks)}”");
        game.Gossip.Deed("deed", player, cause, string.Empty, $"{job.Giver.Name}'s errand");
    }

    /// <summary>The journal lines for open errands.</summary>
    public IEnumerable<string> JournalLines() =>
        Jobs().Select(j => $"An errand for {game.People.Called(j.Giver)}: {Fill(j, j.Done ? "Go back to {giver} and tell them it's done." : j.Template.Journal ?? "{giver} wants {count}.")}");

    private string Fill(Job job, string text) =>
        text.Replace(". {giver}", $". {game.People.Subject(job.Giver)}", StringComparison.Ordinal)
            .Replace("{giver}", game.People.Called(job.Giver), StringComparison.Ordinal)
            .Replace("{count}", Thing(job, job.Count), StringComparison.Ordinal)
            .Replace("{item}", Name(job, plural: job.Count > 1), StringComparison.Ordinal)
            .Replace("{creature}", Name(job, plural: job.Count > 1), StringComparison.Ordinal)
            .Replace("{reward}", game.Purse.Describe(job.Reward), StringComparison.Ordinal);

    /// <summary>"three lumps of iron ore", "a fox", "two foxes".</summary>
    private string Thing(Job job, int count)
    {
        if (game.Content.Items.TryGetValue(job.Target, out var item))
        {
            return ItemService.Counted(item, count);
        }

        var name = game.Content.Creatures.GetValueOrDefault(job.Target)?.Name ?? job.Target.Name;
        return count == 1 ? $"{Text.Article(name)} {name}" : $"{Text.Number(count)} {Text.Plural(name)}";
    }

    private string Name(Job job, bool plural)
    {
        if (game.Content.Items.TryGetValue(job.Target, out var item))
        {
            return plural ? ItemService.Plural(item) : item.Name;
        }

        var name = game.Content.Creatures.GetValueOrDefault(job.Target)?.Name ?? job.Target.Name;
        return plural ? Text.Plural(name) : name;
    }

    private void Save(Job job, Cause cause) =>
        game.Ledger.SetFact(
            new FactKey(JobFact, game.Player.Id, job.Giver.Id),
            string.Join('|', job.Template.Id, job.Target, job.Count.ToString(CultureInfo.InvariantCulture), job.Reward.ToString(CultureInfo.InvariantCulture), job.Day.ToString(CultureInfo.InvariantCulture), job.Progress.ToString(CultureInfo.InvariantCulture)),
            cause);

    private Job? Parse(Entity? giver, string value)
    {
        var parts = value.Split('|');
        if (giver is null || parts.Length < 6 || !Id.TryParse(parts[0], out var template) || !game.Content.Radiant.TryGetValue(template, out var definition) || !Id.TryParse(parts[1], out var target))
        {
            return null;
        }

        return new Job(
            definition,
            giver,
            target,
            int.Parse(parts[2], CultureInfo.InvariantCulture),
            double.Parse(parts[3], CultureInfo.InvariantCulture),
            int.Parse(parts[4], CultureInfo.InvariantCulture),
            int.Parse(parts[5], CultureInfo.InvariantCulture));
    }
}

/// <summary>Pays for hunts once the player is back with whoever asked.</summary>
internal sealed class RadiantSystem : ITurnSystem
{
    public void AfterAction(GameSession game, GameOutput output, TimeSpan elapsed) => game.Radiant.Settle(output);
}
