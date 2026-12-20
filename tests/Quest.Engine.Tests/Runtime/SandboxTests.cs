using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

/// <summary>The base game plays out of the box: bundled content, and any story's world without its quest.</summary>
public sealed class SandboxTests : IDisposable
{
    private static readonly Cause Test = Cause.Of("test");
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "quest-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private GameSession WithoutQuest() => new(Sample.Content, 1, _directory, noMainQuest: true);

    [Fact]
    public void A_story_can_be_played_without_its_main_quest()
    {
        var game = WithoutQuest();

        Assert.Contains("without the main quest", game.Begin().Text, StringComparison.Ordinal);
        Assert.False(game.MainQuest);

        game.Ledger.SetFact(new FactKey(Id.Of("brackenford", "heard-of-brooch"), game.Player.Id), "true", Test);
        game.Submit("wait");

        Assert.Equal(0, game.Score);
        Assert.Null(game.World.Fact(new FactKey(Id.Of("brackenford", "brooch"), game.Player.Id)));
        Assert.Contains("Your journal is empty", game.Submit("journal").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Playing_without_the_quest_is_kept_in_the_save()
    {
        var game = WithoutQuest();
        game.Begin();
        game.Submit("save sandbox");

        var restored = Sample.NewGame(saveDirectory: _directory);
        restored.Begin();
        restored.Submit("restore sandbox");

        Assert.False(restored.MainQuest);
    }

    [Fact]
    public void The_usual_game_keeps_its_quest()
    {
        var game = Sample.NewGame();
        game.Begin();

        Assert.True(game.MainQuest);
    }

    [Fact]
    public void The_bundled_packs_cover_everything_a_sandbox_needs()
    {
        var content = PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "isle");

        Assert.NotEmpty(content.Materials);
        Assert.NotEmpty(content.Items);
        Assert.NotEmpty(content.Recipes);
        Assert.NotEmpty(content.Creatures);
        Assert.Contains(content.Creatures.Values, c => c.Habitats.Count > 0);
        Assert.NotEmpty(content.Species);
        Assert.NotEmpty(content.Cultures);
        Assert.NotEmpty(content.Occupations);
        Assert.NotEmpty(content.Residents);
        Assert.NotEmpty(content.Radiant);
        Assert.NotEmpty(content.Factions);
        Assert.NotEmpty(content.Faiths);
        Assert.Empty(content.Quests);
        Assert.Equal("true", content.Setting("sandbox"));
    }
}
