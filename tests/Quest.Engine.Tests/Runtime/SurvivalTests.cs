using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Runtime;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class SurvivalTests
{
    private static readonly Cause Test = Cause.Of("test");

    private static GameSession NewGame(string? survival = null)
    {
        var game = new GameSession(Sample.Content, survival: survival);
        game.Begin();
        return game;
    }

    private static void Starve(GameSession game, int hours)
    {
        game.Ledger.SetBase(game.Player.Id, CoreStats.Hunger, 100, Test);
        game.Ledger.SetBase(game.Player.Id, CoreStats.Thirst, 100, Test);
        for (var i = 0; i < hours && !game.Over; i++)
        {
            game.Ledger.SetBase(game.Player.Id, CoreStats.Fatigue, 0, Test);
            game.Submit("wait");
            game.Submit("wait");
            game.Submit("wait");
            game.Submit("wait");
            game.Submit("wait");
            game.Submit("wait");
        }
    }

    [Fact]
    public void The_story_default_is_realistic_and_kept_in_the_world()
    {
        Assert.Equal("Realistic", NewGame().Survival!.Name);
        Assert.Equal("Brutal", NewGame("brutal").Survival!.Name);
        Assert.Throws<ArgumentException>(() => NewGame("cosy"));
    }

    [Fact]
    public void Peaceful_needs_never_harm()
    {
        var game = NewGame("peaceful");
        Starve(game, 30);
        Assert.Equal(100, game.Stats.Value(game.Player.Id, CoreStats.Health));
    }

    [Fact]
    public void Realistic_needs_hurt_but_never_below_the_floor()
    {
        var game = NewGame("realistic");
        Starve(game, 30);
        Assert.False(game.Over);
        Assert.Equal(15, game.Stats.Value(game.Player.Id, CoreStats.Health), 3);
    }

    [Fact]
    public void Brutal_needs_can_kill()
    {
        var game = NewGame("brutal");
        Starve(game, 30);
        Assert.True(game.Over);
    }

    [Fact]
    public void Sleep_restores_fatigue_and_heals_but_not_with_foes_about()
    {
        var game = NewGame();
        game.Play("go to the back room");
        game.Ledger.SetBase(game.Player.Id, CoreStats.Fatigue, 80, Test);
        game.Ledger.Adjust(game.Player.Id, CoreStats.Health, -30, Test);
        var before = game.Clock.Now;

        var text = game.Submit("sleep").Text;

        Assert.Contains("You sleep soundly for", text, StringComparison.Ordinal);
        Assert.Contains("wake rested", text, StringComparison.Ordinal);
        Assert.InRange((game.Clock.Now - before).TotalHours, 5, 6);
        Assert.True(game.Stats.Value(game.Player.Id, CoreStats.Fatigue) < 5);
        Assert.True(game.Stats.Value(game.Player.Id, CoreStats.Health) > 70);
        Assert.False(game.Player.Flag(NeedsSystem.Sleeping));
        Assert.Contains("not tired enough", game.Submit("sleep").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fire_warms_you_faster_than_shelter_alone()
    {
        var game = NewGame();
        game.Play("go to the taproom");
        game.Ledger.SetBase(game.Player.Id, CoreStats.Warmth, 20, Test);

        game.Submit("wait");

        Assert.Equal(25, game.Stats.Value(game.Player.Id, CoreStats.Warmth), 3);
    }

    [Fact]
    public void You_can_build_a_campfire_with_something_to_light_it()
    {
        var game = NewGame();
        for (var i = 0; i < 4; i++)
        {
            game.Items.Spawn(Id.Parse("base:stick"), Test, game.Player.Id);
        }

        game.Items.Spawn(Id.Parse("base:log"), Test, game.Player.Id);
        Assert.Contains("you'd need a fire", game.Submit("make campfire").Text, StringComparison.Ordinal);

        game.Items.Spawn(Id.Parse("base:tinderbox"), Test, game.Player.Id);
        Assert.Contains("You make a campfire.", game.Submit("make campfire").Text, StringComparison.Ordinal);
        Assert.True(NeedsSystem.NearFire(game, game.Player));
    }

    [Theory]
    [InlineData("examine me")]
    [InlineData("x me")]
    [InlineData("look at myself")]
    public void LookingAtYourselfTellsHowYouAre(string words)
    {
        var game = Sample.NewGame();
        game.Begin();

        Assert.Equal(game.Submit("status").Text, game.Submit(words).Text);
    }
}
