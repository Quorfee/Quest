using Quest.Engine.Runtime;

namespace Quest.App.Tests;

/// <summary>Choosing stories, and saved games that move between them and between devices.</summary>
public sealed class GameMenuTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "quest-menu-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        foreach (var folder in new[] { _data, _data + "-other" }.Where(Directory.Exists))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private sealed class Pocket : ISaveFiles
    {
        public string? Name { get; private set; }

        public byte[]? Content { get; set; }

        public Task<bool> Give(string name, byte[] content)
        {
            (Name, Content) = (name, content);
            return Task.FromResult(true);
        }

        public Task<byte[]?> Take() => Task.FromResult(Content);
    }

    private GameViewModel Start(string? story = "brackenford", string device = "")
    {
        var model = new GameViewModel();
        model.Start(story: story, packsFolder: GameViewModelTests.Packs, dataFolder: _data + device);
        return model;
    }

    private static void Type(GameViewModel model, string line)
    {
        model.Input = line;
        model.Submit();
    }

    [Fact]
    public async Task Another_story_can_be_started_and_the_one_left_is_kept()
    {
        var model = Start();
        Assert.Equal(["Brackenford", "The Broken Oath", "The Open Isle"], model.Stories.Select(s => s.Title));
        Type(model, "n");
        var left = model.Place;

        await model.NewGame("isle", 7);
        Assert.Equal("isle", model.CurrentStory!.Id);
        Assert.Equal(7, model.Game!.Seed);
        Assert.Equal("The Open Isle", model.Story[0].Text);

        var saved = Assert.Single(model.SavedGames());
        Assert.Equal(("Last game", "Brackenford"), (saved.Name, saved.Story));
        await model.OpenSaved(saved);
        Assert.Equal("Brackenford", model.Title);
        Assert.Equal(left, model.Place);
    }

    [Fact]
    public async Task The_story_last_played_opens_next_time()
    {
        var model = Start();
        await model.NewGame("isle", 7);
        Type(model, "wait");
        model.Suspend();

        var again = Start(story: null);
        Assert.Equal(("isle", 7, 1), (again.Game!.StoryId, again.Game.Seed, again.Game.Turns));
    }

    [Fact]
    public async Task Starting_the_same_story_again_begins_at_the_beginning()
    {
        var model = Start();
        Type(model, "n");
        model.Suspend();
        await model.NewGame("brackenford", 1);

        Assert.Equal(0, model.Game!.Turns);
        Assert.Null(model.Game.Resume());
    }

    [Fact]
    public async Task A_game_can_be_carried_to_another_device_in_a_file()
    {
        var pocket = new Pocket();
        var here = Start();
        Type(here, "n");
        Type(here, "take pick");
        await here.Export(pocket);
        Assert.Equal("Brackenford day 1.questsave", pocket.Name);

        var there = Start("isle", "-other");
        await there.Import(pocket);

        Assert.Equal(here.Place, there.Place);
        Assert.Equal(here.Game!.Turns, there.Game!.Turns);
        Assert.Contains("You pick up where you left off.", there.Latest, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(_data + "-other", "*.tmp"));
    }

    [Fact]
    public async Task A_file_that_isnt_a_game_is_refused_and_play_carries_on()
    {
        var model = Start();
        Type(model, "n");
        var (game, place) = (model.Game, model.Place);

        await model.Import(new Pocket { Content = [1, 2, 3, 4] });

        Assert.Same(game, model.Game);
        Assert.Equal(place, model.Place);
        Assert.Equal("Error", model.Story[^1].Kind);
        Assert.Contains("isn't a saved game", model.Latest, StringComparison.Ordinal);

        await model.Import(new Pocket { Content = null });
        Assert.Same(game, model.Game);
    }

    [Fact]
    public async Task A_save_cut_short_leaves_the_running_game_alone()
    {
        var pocket = new Pocket();
        var model = Start();
        Type(model, "n");
        await model.Export(pocket);
        // Keep the first page, which names the tables, and lose what's in them.
        Array.Clear(pocket.Content!, 8192, pocket.Content!.Length - 8192);
        var game = model.Game;

        await model.Import(pocket);

        Assert.Same(game, model.Game);
        Type(model, "look");
        Assert.NotEqual("Error", model.Story[^1].Kind);
    }

    [Fact]
    public async Task Playtesting_notes_are_kept_here_with_what_was_happening_until_they_are_given_out()
    {
        var model = Start();
        var pocket = new Pocket();
        await model.ExportNotes(pocket);
        Assert.Null(pocket.Name);

        Type(model, "north");
        Type(model, "feedback The gate is hard to spot. Really hard");
        Assert.False(model.AddNote("  "));
        Assert.True(model.AddNote("The river is lovely"));
        Assert.Equal(2, model.Notes);

        // Another run of the app adds to the same notes.
        Assert.Equal(2, Start("isle").Notes);

        await model.ExportNotes(pocket);
        var text = System.Text.Encoding.UTF8.GetString(pocket.Content!);
        Assert.Equal("quest-feedback.txt", pocket.Name);
        Assert.Contains("The gate is hard to spot. Really hard", text, StringComparison.Ordinal);
        Assert.Contains("> north", text, StringComparison.Ordinal);
        Assert.Contains("Story: `brackenford`", text, StringComparison.Ordinal);
        Assert.DoesNotContain(_data, text, StringComparison.Ordinal);
    }
}
