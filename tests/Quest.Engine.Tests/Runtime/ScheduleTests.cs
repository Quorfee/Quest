using System.Globalization;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Tests.Support;
using Quest.Engine.Time;

namespace Quest.Engine.Tests.Runtime;

public class ScheduleTests
{
    private static readonly Cause Test = Cause.Of("test");

    private static (GameSession Game, Entity Npc) Start(string name)
    {
        var game = Sample.NewGame();
        game.Begin();
        return (game, game.World.Entities.Single(e => e.Name == name));
    }

    private static void HoursAgo(GameSession game, Entity npc, Id prop, double hours) =>
        game.Ledger.SetProperty(npc.Id, prop, (game.Clock.Now.TotalSeconds - (long)(hours * GameTime.SecondsPerHour)).ToString(CultureInfo.InvariantCulture), Test);

    private static void Until(GameSession game, int hour)
    {
        var target = GameTime.At(game.Clock.Now.Day + (game.Clock.Now.Hour >= hour ? 1 : 0), hour);
        game.Ledger.Advance(target - game.Clock.Now, Test);
    }

    [Theory]
    [InlineData("8-18", 8, true)]
    [InlineData("8-18", 18, false)]
    [InlineData("21-6", 23, true)]
    [InlineData("21-6", 3, true)]
    [InlineData("21-6", 12, false)]
    public void Schedule_hours_can_run_past_midnight(string hours, int hour, bool inside) =>
        Assert.Equal(inside, PeopleService.InHours(hours, hour));

    [Fact]
    public void At_night_the_innkeeper_goes_home_to_bed_and_cannot_be_talked_to()
    {
        var (game, brannagh) = Start("Brannagh");
        game.Play("e", "n");
        Until(game, 22);
        game.Ledger.Advance(TimeSpan.FromMinutes(59.5), Test);

        game.Submit("wait");

        Assert.True(brannagh.Flag(PeopleService.Asleep));
        Assert.Equal("the back room", game.PlaceOf(brannagh)!.Name);
        var lamp = game.World.Entities.Single(e => e.Name == "brass lamp");
        game.Ledger.Move(lamp.Id, game.Player.Id, Test);
        game.Ledger.SetFlag(lamp.Id, Props.Lit, true, Test);
        game.Submit("n");
        Assert.Contains("fast asleep", game.Submit("talk to brannagh").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void In_the_morning_they_are_back_at_work()
    {
        var (game, brannagh) = Start("Brannagh");
        Until(game, 23);
        game.Submit("wait");
        Until(game, 7);

        game.Submit("wait");

        Assert.False(brannagh.Flag(PeopleService.Asleep));
        Assert.Equal("brackenford:taproom", game.PlaceOf(brannagh)!.Key);
    }

    [Fact]
    public void Hunger_takes_them_home_to_eat_and_then_back_to_work()
    {
        var (game, tamsin) = Start("Tamsin");
        game.Submit("wait");
        HoursAgo(game, tamsin, PeopleService.LastMealProp, 7);

        game.Submit("wait");
        Assert.StartsWith("eating", tamsin.Property(Props.Doing), StringComparison.Ordinal);
        Assert.True(game.People.NeedsOf(tamsin)["hunger"] >= PeopleService.Pressing);

        game.Ledger.Advance(TimeSpan.FromMinutes(40), Test);
        game.Submit("wait");

        Assert.True(game.People.NeedsOf(tamsin)["hunger"] < PeopleService.Pressing);
        Assert.StartsWith("7-18@work", tamsin.Property(PeopleService.ActivityProp), StringComparison.Ordinal);
    }

    [Fact]
    public void You_see_people_come_and_go()
    {
        var (game, tamsin) = Start("Tamsin");
        game.Play("e", "n");
        HoursAgo(game, tamsin, PeopleService.LastMealProp, 7);
        HoursAgo(game, tamsin, PeopleService.LastDrinkProp, 7);
        var chatty = game.People.Leans(tamsin, "chatty");

        var text = game.Submit("wait").Text;

        // A chatty smith eats at the inn; anyone else eats at home.
        Assert.Equal(chatty, text.Contains("A smith comes along: a stocky smith", StringComparison.Ordinal));
        Assert.Equal(chatty, game.PlaceOf(tamsin) == game.CurrentPlace);
    }

    [Fact]
    public void Wanting_company_draws_them_to_the_inn_of_an_evening()
    {
        var (game, tamsin) = Start("Tamsin");
        Until(game, 18);
        game.Submit("wait");
        HoursAgo(game, tamsin, PeopleService.LastCompanyProp, 30);

        game.Submit("wait");

        Assert.Equal("brackenford:taproom", game.PlaceOf(tamsin)!.Key);
        Assert.EndsWith("@inn", tamsin.Property(PeopleService.ActivityProp), StringComparison.Ordinal);
    }

    [Fact]
    public void Danger_sends_all_but_the_brave_home_to_hide()
    {
        var (game, oswy) = Start("Oswy");
        game.Submit("wait");
        var wolf = game.World.Entities.Single(e => e.Name == "grey wolf");
        game.Ledger.SetPosition(wolf.Id, oswy.Position, Test);

        Assert.Equal("hide@home", game.People.Decide(oswy).Key);
        var tamsin = game.World.Entities.Single(e => e.Name == "Tamsin");
        game.Ledger.SetPosition(wolf.Id, tamsin.Position, Test);
        Assert.NotEqual("hide@home", game.People.Decide(tamsin).Key);
    }

    [Fact]
    public void Everyone_meets_the_core_needs()
    {
        var (game, oswy) = Start("Oswy");
        game.Submit("wait");

        Assert.Equal(PeopleService.CoreNeeds.Order(), game.People.NeedsOf(oswy).Keys.Order());
    }
}
