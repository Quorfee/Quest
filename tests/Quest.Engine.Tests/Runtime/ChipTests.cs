using Quest.Engine.Runtime;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

/// <summary>Touch-screen chips: built from pack data, and every one a command the parser understands.</summary>
public sealed class ChipTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "quest-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void Actions_hold_the_quick_verbs_and_the_exits()
    {
        var game = Sample.NewGame();
        game.Begin();

        var actions = game.Chips.Actions();

        Assert.Contains(actions, c => c is { Label: "Look", Command: "look", Kind: ChipKind.Action });
        Assert.Contains(actions, c => c is { Command: "inventory" });
        Assert.DoesNotContain(actions, c => c.Command == "continue");
        var exits = actions.Where(c => c.Kind == ChipKind.Direction).ToList();
        Assert.NotEmpty(exits);
        Assert.All(exits, c => Assert.StartsWith("go ", c.Command, StringComparison.Ordinal));
    }

    [Fact]
    public void A_thing_on_the_ground_offers_take_and_once_carried_offers_drop()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Submit("n");

        var pick = Assert.Single(game.Chips.Things(), c => c.Label == "Pick");
        var verbs = game.Chips.VerbsFor(pick.Key!).Select(c => c.Command).ToList();
        Assert.Contains("take the pick", verbs);
        Assert.Contains("examine the pick", verbs);
        Assert.DoesNotContain("drop the pick", verbs);

        Assert.Contains("Taken.", game.Submit("take the pick").Text, StringComparison.Ordinal);

        pick = Assert.Single(game.Chips.Things(), c => c.Label == "Pick");
        verbs = [.. game.Chips.VerbsFor(pick.Key!).Select(c => c.Command)];
        Assert.Contains("drop the pick", verbs);
        Assert.DoesNotContain("take the pick", verbs);
    }

    [Fact]
    public void A_person_offers_talk_and_topic_tiles_that_ask_about_what_they_know()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Play("e", "n");

        var brannagh = Assert.Single(game.Chips.Things(), c => c.Tags.Contains("person"));
        Assert.Contains(game.Chips.VerbsFor(brannagh.Key!), c => c.Command == $"talk to {brannagh.Command}");

        var topics = game.Chips.Topics(brannagh.Key!);
        Assert.InRange(topics.Count, 2, Chips.MaxTopics);
        Assert.All(topics, t => Assert.StartsWith($"ask {brannagh.Command} about ", t.Command, StringComparison.Ordinal));
        var brooch = Assert.Single(topics, t => t.Command.EndsWith("brooch", StringComparison.Ordinal));
        Assert.InRange(topics.ToList().IndexOf(brooch), 0, 2);

        var text = game.Submit(brooch.Command).Text;
        Assert.Contains($"{brannagh.Command} says", text, StringComparison.Ordinal);
        Assert.Equal(5, game.Score);
    }

    [Fact]
    public void Every_chip_is_a_command_the_parser_understands()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Play("n", "take pick", "s", "e", "n");

        var commands = game.Chips.Actions().Select(c => c.Command)
            .Concat(game.Chips.Things().SelectMany(t => game.Chips.VerbsFor(t.Key!)).SelectMany(v => v.Then.Select(c => c.Command).Append(v.Command)))
            .Concat(game.Chips.Things().SelectMany(t => game.Chips.Topics(t.Key!).Concat(game.Chips.Talk(t.Key!))).Select(c => c.Command))
            .Distinct()
            .ToList();

        Assert.True(commands.Count > 10, string.Join(", ", commands));
        foreach (var command in commands.Where(c => c is not ("sleep" or "wait")))
        {
            var text = game.Submit(command).Text;
            Assert.DoesNotContain("I don't know the word", text, StringComparison.Ordinal);
            Assert.DoesNotContain("I beg your pardon", text, StringComparison.Ordinal);
            Assert.DoesNotContain("You can't see", text, StringComparison.Ordinal);
            Assert.DoesNotContain(" what?", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Which ", text, StringComparison.Ordinal);
            game.Submit("undo");
        }
    }

    [Fact]
    public void A_verb_that_needs_a_second_thing_offers_the_ones_that_fit()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Play("n", "take pick", "s", "e", "n");

        var pick = Assert.Single(game.Chips.Things(), c => c.Label == "Pick");
        var brannagh = Assert.Single(game.Chips.Things(), c => c.Tags.Contains("person"));
        var give = Assert.Single(game.Chips.VerbsFor(pick.Key!), c => c.Label == "Give");

        var then = Assert.Single(give.Then);
        Assert.Equal($"give the pick to {brannagh.Command}", then.Command);
    }

    [Fact]
    public void A_suspended_game_resumes_once_and_then_is_gone()
    {
        var game = Sample.NewGame(saveDirectory: _directory);
        game.Begin();
        game.Play("n", "take pick");

        Assert.True(game.Suspend());
        Assert.True(File.Exists(game.SuspendPath));

        var later = Sample.NewGame(saveDirectory: _directory);
        var resumed = later.Resume();

        Assert.NotNull(resumed);
        Assert.Contains("where you left off", resumed.Text, StringComparison.Ordinal);
        Assert.Equal(game.CurrentPlace?.Key, later.CurrentPlace?.Key);
        Assert.Contains("pick", later.Submit("inventory").Text, StringComparison.Ordinal);
        Assert.False(File.Exists(later.SuspendPath));
        Assert.Null(Sample.NewGame(saveDirectory: _directory).Resume());
    }
}
