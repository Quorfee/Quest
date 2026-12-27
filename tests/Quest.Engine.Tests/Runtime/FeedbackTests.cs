using Quest.Engine.Runtime;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public sealed class FeedbackTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "quest-feedback-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void A_note_is_taken_whole_and_costs_no_time()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Feedback.Path = Path.Combine(_folder, Feedback.FileName);
        game.Submit("look");
        var (turns, time) = (game.Turns, game.Clock.Now);

        var reply = game.Submit("Feedback: too dark. take all").Text;

        Assert.Contains("Noted", reply, StringComparison.Ordinal);
        Assert.Equal((turns, time), (game.Turns, game.Clock.Now));
        var text = File.ReadAllText(game.Feedback.Path);
        Assert.Contains("\ntoo dark. take all", text.ReplaceLineEndings("\n"), StringComparison.Ordinal);
        Assert.Contains("> look", text, StringComparison.Ordinal);
        Assert.Equal(1, Feedback.Count(game.Feedback.Path));
    }

    [Fact]
    public void Without_words_or_somewhere_to_keep_it_nothing_is_written()
    {
        var game = Sample.NewGame();

        Assert.Contains("after the word", game.Submit("feedback").Text, StringComparison.Ordinal);
        Assert.Contains("nowhere to keep notes", game.Submit("feedback fine").Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Noted", game.Submit("feedbacks").Text, StringComparison.Ordinal);
    }
}
