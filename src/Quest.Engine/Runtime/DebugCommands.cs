using System.Globalization;
using System.Text;
using Quest.Engine.Content;
using Quest.Engine.Ledger;
using Quest.Engine.Parsing;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>
/// Commands for testing and bug reports, typed with a leading slash and only answered in debug mode.
/// They change the world through the ledger like everything else, so the normal UNDO still works.
/// </summary>
public sealed class DebugCommands(GameSession game)
{
    private string? _snapshot;

    public const string Help = """
        Debug commands:
          /dump            the game's state as Markdown, ready to paste into an issue
          /goto <place>    jump to the nearest place of that name
          /craft <item>    make an item without the materials or the skill
          /snapshot        keep a temporary copy of the game
          /undo            go back to the snapshot
          /help            this list
        """;

    public void Run(string line, GameOutput output)
    {
        var space = line.IndexOf(' ', StringComparison.Ordinal);
        var command = (space < 0 ? line[1..] : line[1..space]).ToLowerInvariant();
        var argument = space < 0 ? string.Empty : line[(space + 1)..].Trim();
        switch (command)
        {
            case "dump":
                output.Add(OutputKind.Message, Dump());
                break;
            case "goto":
                GoTo(argument, output);
                break;
            case "craft":
                Craft(argument, output);
                break;
            case "snapshot":
                Snapshot(output);
                break;
            case "undo":
                Restore(output);
                break;
            case "help" or "":
                output.Add(OutputKind.Message, Help);
                break;
            default:
                output.Error($"There's no debug command /{command}. Try /help.");
                break;
        }
    }

    /// <summary>Everything needed to reproduce a problem, as Markdown.</summary>
    public string Dump()
    {
        var player = game.Player;
        var place = game.CurrentPlace;
        var text = new StringBuilder();
        text.AppendLine("### Quest state");
        text.AppendLine();
        text.AppendLine(CultureInfo.InvariantCulture, $"- Story: `{game.StoryId}` ({string.Join(", ", game.Content.Packs.Select(p => $"{p.Id} {p.Version}"))}), seed {game.Seed}");
        text.AppendLine(CultureInfo.InvariantCulture, $"- Time: {game.Clock.Now} ({game.Clock.Phase}), tier {game.Clock.Tier}, turn {game.Turns}, score {game.Score}/{game.MaxScore}");
        text.AppendLine(CultureInfo.InvariantCulture, $"- Weather: {game.Weather.Current.Id}, light {game.Light.LevelFor(player)}, sight {game.Light.SightRange(player):0} blocks");
        text.AppendLine(CultureInfo.InvariantCulture, $"- Place: `{place?.Key}` \"{place?.Name}\" ({place?.Kind}), parent `{place?.Parent?.Key}`, at {player.Position}");
        text.AppendLine(CultureInfo.InvariantCulture, $"- Exits: {string.Join(", ", place?.Portals.Select(p => $"{p.Direction.Name()} → `{p.To.Key}`") ?? [])}");
        text.AppendLine(CultureInfo.InvariantCulture, $"- Carrying: {string.Join(", ", game.Items.AllCarried(player).Select(i => $"`{i.Template}`"))}");
        var stats = new[] { CoreStats.Health, CoreStats.Hunger, CoreStats.Thirst, CoreStats.Fatigue, CoreStats.Warmth }
            .Select(s => $"{s.Name} {game.Stats.Value(player.Id, s):0}");
        text.AppendLine(CultureInfo.InvariantCulture, $"- Stats: {string.Join(", ", stats)}");
        if (place is not null)
        {
            var here = game.BeingsIn(place).Where(b => b != player).Select(b => $"{b.Name}{(b.Flag(Props.Hostile) ? " (hostile)" : string.Empty)}{(b.Flag(Props.Dead) ? " (dead)" : string.Empty)}");
            text.AppendLine(CultureInfo.InvariantCulture, $"- Here: {string.Join(", ", here.Concat(game.Items.ItemsIn(place).Select(i => $"`{i.Template}`")))}");
        }

        var quests = game.Content.Quests.Values.Select(q => $"`{q.Id}` at {game.World.Fact(new FactKey(q.Id, player.Id)) ?? "not started"}");
        text.AppendLine(CultureInfo.InvariantCulture, $"- Quests: {string.Join(", ", quests)}");
        var facts = game.World.Facts.Where(f => f.Key.Subject == player.Id && f.Key.Fact != GameSession.VisitedFact).Select(f => $"{f.Key.Fact}={f.Value}");
        text.AppendLine(CultureInfo.InvariantCulture, $"- Facts: {string.Join(", ", facts)}");
        text.AppendLine(CultureInfo.InvariantCulture, $"- Changed chunks: {game.Blocks.ModifiedChunks.Count()}");
        text.AppendLine();
        text.AppendLine("Recent commands:");
        text.AppendLine();
        text.AppendLine("```");
        foreach (var line in game.RecentInput)
        {
            text.AppendLine(line);
        }

        text.Append("```");
        return text.ToString();
    }

    private void GoTo(string name, GameOutput output)
    {
        if (name.Length == 0)
        {
            output.Error("Go where? /goto village");
            return;
        }

        var words = name.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w is not ("the" or "a" or "an")).ToList();
        var eye = game.Player.Position ?? game.Region.Start;
        var target = game.Places.Places
            .Where(p => p.Cells.Count > 0)
            .Where(p => p.Key.Equals(name, StringComparison.OrdinalIgnoreCase)
                || words.All(w => p.Name.ToLowerInvariant().Split(' ').Contains(w) || (p.Area?.Nouns.Contains(w) ?? false)))
            .OrderBy(p => p.Anchor.DistanceTo(eye))
            .FirstOrDefault();
        if (target is null)
        {
            output.Error($"No place called {name}.");
            return;
        }

        var cause = Cause.Of($"/goto {name}");
        game.Ledger.BeginTurn();
        game.Ledger.SetPosition(game.Player.Id, target.Anchor, cause);
        game.Ledger.SetTier(target.Tier, cause);
        game.Describer.Describe(game.Player, output, full: true);
        game.MarkVisited();
    }

    private void Craft(string name, GameOutput output)
    {
        var words = name.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w is not ("a" or "an" or "some" or "the")).ToList();
        if (words.Count == 0)
        {
            output.Error("Make what? /craft torch");
            return;
        }

        var item = game.Content.Items.Values.FirstOrDefault(i => i.Id.ToString() == name || i.Id.Name == name)
            ?? game.Content.Items.Values.FirstOrDefault(i => words.All(w => i.Name.Split(' ').Contains(w) || i.Nouns.Contains(w) || i.Adjectives.Contains(w)));
        if (item is null)
        {
            output.Error($"No item called {name}.");
            return;
        }

        game.Ledger.BeginTurn();
        game.Items.Spawn(item.Id, Cause.Of($"/craft {name}"), game.Player.Id);
        output.Say($"[{Text.Capitalise(ItemService.Counted(item, 1))} appears in your hands.]");
    }

    private void Snapshot(GameOutput output)
    {
        _snapshot ??= Path.Combine(Path.GetTempPath(), $"quest-snapshot-{Environment.ProcessId}-{Guid.NewGuid():N}{SaveGame.Extension}");
        SaveGame.Write(game, _snapshot);
        output.Say("[Snapshot taken. /undo comes back to this moment.]");
    }

    private void Restore(GameOutput output)
    {
        if (_snapshot is null || !File.Exists(_snapshot))
        {
            output.Error("There's no snapshot yet. Take one with /snapshot.");
            return;
        }

        SaveGame.Read(game, _snapshot);
        output.Say("[Back to the snapshot.]");
        game.Describer.Describe(game.Player, output, full: true);
    }
}
