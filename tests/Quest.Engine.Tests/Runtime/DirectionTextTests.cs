using System.Text.RegularExpressions;
using Quest.Engine.Ledger;
using Quest.Engine.Packs;
using Quest.Engine.Parsing;
using Quest.Engine.Runtime;
using Quest.Engine.Tests.Support;
using Quest.Engine.World;

namespace Quest.Engine.Tests.Runtime;

/// <summary>Descriptions say each direction once, not "to the south is the south side of town".</summary>
public sealed partial class DirectionTextTests
{
    private static readonly Lazy<GameContent> Isle = new(() => PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "isle"));

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void A_town_never_lists_its_own_sides(int seed)
    {
        var game = NewGame(seed);
        var town = game.CurrentPlace!.TownPart!.Town;
        var parts = game.Places.Places.Where(p => p.TownPart?.Town == town).ToList();
        Assert.Contains(parts, p => p.TownPart!.Side is not null);

        foreach (var part in parts)
        {
            var body = LookFrom(game, part);
            Assert.DoesNotContain($"side of {town.Name}", body, StringComparison.Ordinal);
            Assert.DoesNotContain("Open country, rough grass", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_way_back_to_the_middle_of_town_is_still_pointed_out()
    {
        var game = NewGame(1);
        var middle = game.CurrentPlace!;
        var side = middle.Portals.First(p => p.To.TownPart?.Side is not null && p.To.Portals.Any(b => b.To == middle)).To;

        Assert.Contains("along the streets", LookFrom(game, middle), StringComparison.Ordinal);
        Assert.Matches("to the middle of the (city|town)", LookFrom(game, side));
    }

    [Fact]
    public void Every_exit_is_still_accounted_for()
    {
        var game = NewGame(1);
        foreach (var place in game.Places.Places.Where(p => p.Kind == PlaceKind.Outdoor && p.Portals.Count > 0).Take(40).ToList())
        {
            var exits = ExitLine().Match(LookFrom(game, place)).Value;
            if (exits.Contains("every ", StringComparison.Ordinal))
            {
                Assert.Equal(8, place.Portals.Select(p => p.Direction).Where(Directions.IsCompass).Distinct().Count());
                continue;
            }

            Assert.All(place.Portals, p => Assert.Matches($@"(?<![\w-]){p.Direction.Name()}(?![\w-])", exits));
        }
    }

    [Fact]
    public void Sides_of_one_town_look_different_from_each_other()
    {
        var game = NewGame(1);
        var town = game.CurrentPlace!.TownPart!.Town;
        var sides = game.Places.Places.Where(p => p.TownPart is { Side: not null } part && part.Town == town).DistinctBy(p => p.TownPart!.Side).ToList();

        var scenes = sides.Select(s => LookFrom(game, s).Split('.')[0]).ToList();

        Assert.True(scenes.Count > 1);
        Assert.Equal(scenes.Count, scenes.Distinct().Count());
    }

    [Fact]
    public void A_name_that_says_its_direction_is_not_given_it_twice()
    {
        var game = Sample.NewGame();
        game.Begin();

        var text = game.Submit("look").Text;

        Assert.Contains("the south fields", text, StringComparison.Ordinal);
        Assert.DoesNotContain("the south fields to the south", text, StringComparison.Ordinal);
    }

    private static GameSession NewGame(int seed)
    {
        var game = new GameSession(Isle.Value, seed);
        game.Begin();
        return game;
    }

    /// <summary>The look text from a place, without its heading.</summary>
    private static string LookFrom(GameSession game, Place place)
    {
        game.Ledger.SetPosition(game.Player.Id, place.Anchor, Cause.Of("test"));
        var output = new GameOutput();
        game.Describer.Describe(game.Player, output, full: true);
        return string.Join('\n', output.Blocks.Where(b => b.Kind != OutputKind.Heading).Select(b => b.Text));
    }

    [GeneratedRegex("Exits:.*")]
    private static partial Regex ExitLine();
}
