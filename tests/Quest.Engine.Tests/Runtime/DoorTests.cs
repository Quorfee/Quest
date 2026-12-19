using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class DoorTests
{
    private static readonly Cause Test = Cause.Of("test");

    private static (GameSession Game, Entity Door) AtTheMill()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Play("go to the mill");
        return (game, game.Doors.All.Single());
    }

    [Fact]
    public void The_mill_door_hangs_in_its_doorway_and_opens_by_day()
    {
        var (game, door) = AtTheMill();

        Assert.True(door.Flag(Props.Open));
        Assert.Equal("the mill house", game.CurrentPlace!.Name);
        Assert.Contains(game.Doors.PortalsOf(door), p => p.To.Name == "the mill house");
        Assert.Contains("door of heavy planks", game.Submit("examine door").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Walking_through_a_closed_door_opens_it_first()
    {
        var (game, door) = AtTheMill();
        game.Submit("close door");
        Assert.False(door.Flag(Props.Open));

        var text = game.Submit("s").Text;

        Assert.Contains("You open the wooden door.", text, StringComparison.Ordinal);
        Assert.True(door.Flag(Props.Open));
        Assert.NotEqual("the mill house", game.CurrentPlace!.Name);
    }

    [Fact]
    public void A_locked_door_keeps_you_out_until_you_use_its_key()
    {
        var (game, door) = AtTheMill();
        game.Play("s");
        game.Items.Spawn(Id.Parse("brackenford:mill-key"), Test, game.Player.Id);

        Assert.Contains("You'd have to close", game.Submit("lock door").Text, StringComparison.Ordinal);
        game.Submit("close door");
        Assert.Contains("You lock the wooden door with the iron key.", game.Submit("lock door").Text, StringComparison.Ordinal);
        Assert.Contains("is locked", game.Submit("n").Text, StringComparison.Ordinal);
        Assert.Contains("is locked", game.Submit("open door").Text, StringComparison.Ordinal);

        Assert.Contains("You unlock the wooden door", game.Submit("unlock door with key").Text, StringComparison.Ordinal);
        game.Submit("n");
        Assert.Equal("the mill house", game.CurrentPlace!.Name);
    }

    [Fact]
    public void From_inside_you_can_bolt_the_door_without_a_key_but_not_from_outside()
    {
        var (game, door) = AtTheMill();
        game.Submit("close door");

        Assert.Contains("You shoot the bolt", game.Submit("lock door").Text, StringComparison.Ordinal);
        Assert.True(game.Doors.IsLocked(door));
        Assert.Contains("You draw back the bolt", game.Submit("unlock door").Text, StringComparison.Ordinal);

        game.Play("s", "close door");
        Assert.Contains("You don't have the key", game.Submit("lock door").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_closed_door_blocks_the_view_through_it()
    {
        var (game, _) = AtTheMill();
        Assert.Contains(game.VisiblePlaces(game.Player), p => p.Name == "Brackenford");

        game.Submit("close door");

        Assert.DoesNotContain(game.VisiblePlaces(game.Player), p => p.Name == "Brackenford");
    }

    [Fact]
    public void The_millers_strongbox_is_locked_and_the_miller_carries_the_key()
    {
        var (game, _) = AtTheMill();
        var oswy = game.World.Entities.Single(e => e.Name == "Oswy");

        Assert.Contains("is locked", game.Submit("open strongbox").Text, StringComparison.Ordinal);
        Assert.Contains(game.Items.Contents(oswy), i => i.Template == Id.Parse("brackenford:mill-key"));
    }

    [Fact]
    public void The_owner_locks_up_at_night_once_you_have_gone_and_opens_up_in_the_morning()
    {
        var (game, door) = AtTheMill();
        game.Play("go to the bridge");
        var nightfall = game.Clock.Now;
        while (game.Clock.Daylight.DaylightAt(nightfall) >= 0.2)
        {
            nightfall += TimeSpan.FromHours(1);
        }

        game.Ledger.Advance(nightfall - game.Clock.Now, Test);
        game.Submit("wait");
        Assert.True(game.Doors.IsLocked(door));
        Assert.False(door.Flag(Props.Open));

        var morning = game.Clock.Now;
        while (game.Clock.Daylight.DaylightAt(morning) < 0.2)
        {
            morning += TimeSpan.FromHours(1);
        }

        game.Ledger.Advance(morning - game.Clock.Now, Test);
        game.Submit("wait");
        Assert.False(game.Doors.IsLocked(door));
        Assert.True(door.Flag(Props.Open));
    }
}
