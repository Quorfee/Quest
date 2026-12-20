using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;

namespace Quest.Engine.Runtime;

/// <summary>
/// Moves quests through their stages. A quest's progress is a fact on the player named by the quest's
/// id, holding the id of the last stage reached, so other conditions and packs can read it.
/// </summary>
internal sealed class QuestSystem : ITurnSystem
{
    private static readonly Id GaveFact = Id.Of("base", "gave");

    public void AfterAction(GameSession game, GameOutput output, TimeSpan elapsed) => Advance(game, output);

    /// <summary>The id of the last stage reached, or null if the quest hasn't started.</summary>
    internal static string? StageOf(GameSession game, QuestDefinition quest) =>
        game.World.Fact(new FactKey(quest.Id, game.Player.Id));

    internal static void Advance(GameSession game, GameOutput output)
    {
        foreach (var quest in game.Content.Quests.Values.OrderBy(q => q.Id))
        {
            // Several stages can fall at once: finding the thing and handing it over in one turn.
            while (!game.Over && Next(game, quest) is { } stage && Met(game, quest, stage))
            {
                Reach(game, output, quest, stage);
            }
        }
    }

    private static QuestStageDefinition? Next(GameSession game, QuestDefinition quest)
    {
        var current = StageOf(game, quest);
        if (current is null)
        {
            return quest.Stages.Count > 0 ? quest.Stages[0] : null;
        }

        var index = IndexOf(quest, current);
        return index >= 0 && index + 1 < quest.Stages.Count ? quest.Stages[index + 1] : null;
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
        if (stage.Text is { } text)
        {
            output.Say(text);
        }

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

    private static bool Met(GameSession game, QuestDefinition quest, QuestStageDefinition stage) =>
        stage.When.All(conditions => conditions.All(c => Holds(game, quest, c.Key, c.Value)));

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
                var given = Id.Qualify(value, pack).ToString();
                return game.World.Facts.Any(f => f.Key.Fact == GaveFact && f.Key.Subject == player.Id && f.Value == given);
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
            case "stage":
                var current = StageOf(game, quest);
                return current is not null && IndexOf(quest, current) >= IndexOf(quest, value) && IndexOf(quest, value) >= 0;
            default:
                throw new InvalidOperationException($"Quest {quest.Id} uses an unknown condition '{kind}'.");
        }
    }
}
