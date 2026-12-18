using Quest.Engine.Runtime;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public sealed class SaveGameTests : IDisposable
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
    public void Restoring_brings_back_the_world_as_it_was_saved()
    {
        var game = Sample.NewGame(saveDirectory: _directory);
        game.Begin();
        game.Play("n", "take pick", "s", "dig down", "save my game");
        var position = game.Player.Position;
        var carried = game.Submit("inventory").Text;
        var time = game.Clock.Now;

        game.Play("build wall north", "go to the fields", "gather straw");
        var text = game.Submit("restore my game").Text;

        Assert.Contains("Restored.", text, StringComparison.Ordinal);
        Assert.Equal(position, game.Player.Position);
        Assert.Equal(carried, game.Submit("inventory").Text);
        Assert.True(game.Blocks.IsOpen(position!.Value), "The hole you dug is still there.");
        Assert.Equal(time, game.Clock.Now);
    }

    [Fact]
    public void A_save_only_stores_the_chunks_you_changed()
    {
        var game = Sample.NewGame(saveDirectory: _directory);
        game.Begin();
        game.Play("dig down", "save");

        Assert.Single(game.Blocks.ModifiedChunks);
        Assert.True(File.Exists(Path.Combine(_directory, "quest" + SaveGame.Extension)));
    }

    [Fact]
    public void A_save_from_another_world_is_refused()
    {
        var game = Sample.NewGame(seed: 1, saveDirectory: _directory);
        game.Begin();
        game.Submit("save");

        var other = Sample.NewGame(seed: 2, saveDirectory: _directory);
        other.Begin();

        Assert.Contains("different story or world", other.Submit("restore").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_saves_and_disabled_saving_say_so()
    {
        var game = Sample.NewGame(saveDirectory: _directory);
        game.Begin();
        Assert.Contains("no saved game", game.Submit("restore nothing").Text, StringComparison.Ordinal);

        var unsaved = Sample.NewGame();
        unsaved.Begin();
        Assert.Contains("Saving is turned off", unsaved.Submit("save").Text, StringComparison.Ordinal);
    }
}
