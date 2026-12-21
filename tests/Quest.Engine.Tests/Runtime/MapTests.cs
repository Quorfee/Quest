using Quest.Engine.Ledger;
using Quest.Engine.Mapping;
using Quest.Engine.Packs;
using Quest.Engine.Parsing;
using Quest.Engine.Runtime;
using Quest.Engine.Tests.Support;
using Quest.Engine.World;

namespace Quest.Engine.Tests.Runtime;

public class MapTests
{
    private static readonly Lazy<GameContent> Isle = new(() => PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "isle"));

    private static GameSession Brackenford()
    {
        var game = Sample.NewGame();
        game.Begin();
        return game;
    }

    private static GameSession Island()
    {
        var game = new GameSession(Isle.Value, 1);
        game.Begin();
        return game;
    }

    [Fact]
    public void The_local_map_puts_you_in_the_middle_with_the_ways_out_around_you()
    {
        var game = Brackenford();

        var map = game.Maps.Local()!;

        Assert.Equal((0, 0), (map.Here.X, map.Here.Y));
        Assert.Equal(game.CurrentPlace!.Key, map.Here.Key);
        Assert.All(map.Rooms.Where(r => !r.Here), r => Assert.False(r.Visited));
        Assert.All(map.Links, l => Assert.Equal(map.Here.Key, l.From));
        Assert.NotEmpty(map.Links);
    }

    [Fact]
    public void Places_you_have_been_join_the_map_and_stay_on_it()
    {
        var game = Brackenford();
        var start = game.CurrentPlace!;
        var exit = start.Portals.First(p => Directions.IsCompass(p.Direction));
        game.Submit(exit.Direction.Name());

        var map = game.Maps.Local()!;

        var back = map.Find(start.Key)!;
        Assert.True(back.Visited);
        Assert.False(back.Here);
        var (dx, dy, _) = exit.Direction.Opposite().Step();
        Assert.Equal((dx, dy), (back.X - map.Here.X, back.Y - map.Here.Y));
        Assert.Contains(map.Links, l => (l.From == back.Key && l.To == map.Here.Key) || (l.To == back.Key && l.From == map.Here.Key));
    }

    [Fact]
    public void Unvisited_places_appear_only_next_to_somewhere_you_have_been()
    {
        var game = Brackenford();
        var map = game.Maps.Local()!;
        var visited = map.Rooms.Where(r => r.Visited).ToList();

        Assert.All(map.Rooms.Where(r => !r.Visited), r =>
            Assert.Contains(visited, v => Math.Abs(v.X - r.X) <= 1 && Math.Abs(v.Y - r.Y) <= 1));
        Assert.Equal(map.Rooms.Count, map.Rooms.Select(r => (r.X, r.Y)).Distinct().Count());
    }

    [Fact]
    public void MAP_shows_the_map_and_takes_no_time()
    {
        var game = Brackenford();
        var turns = game.Turns;
        var time = game.Clock.Now;

        var output = game.Submit("map");

        var block = Assert.Single(output.Blocks, b => b.Kind == OutputKind.Map);
        Assert.NotNull(block.Map?.Local);
        Assert.StartsWith("You are in ", block.Text, StringComparison.Ordinal);
        Assert.Contains("Ways out:", block.Text, StringComparison.Ordinal);
        Assert.Equal(turns, game.Turns);
        Assert.Equal(time, game.Clock.Now);
    }

    [Fact]
    public void MAP_ISLAND_without_an_island_says_so_and_shows_the_local_map()
    {
        var output = Brackenford().Submit("map island");

        Assert.Contains("no island map", output.Text, StringComparison.Ordinal);
        Assert.Equal(MapScale.Local, output.Blocks.Single(b => b.Kind == OutputKind.Map).Map!.Scale);
    }

    [Fact]
    public void The_spoken_map_gives_distances_and_directions_to_places_you_know()
    {
        var game = Brackenford();
        var exit = game.CurrentPlace!.Portals.First(p => Directions.IsCompass(p.Direction));
        game.Submit(exit.Direction.Name());

        var text = MapText.Describe(game.Maps.Build());

        Assert.Contains("Other places you know nearby:", text, StringComparison.Ordinal);
        Assert.Contains(exit.Direction.Opposite().Name(), text, StringComparison.Ordinal);
        Assert.Matches("(yards|a few yards)", text);
    }

    [Fact]
    public void Box_art_uses_box_drawing_and_marks_where_you_are()
    {
        var game = Brackenford();
        game.Submit("e");

        var art = MapArt.Draw(game.Maps.Build(), MapCharset.Unicode, 100).ToString();

        Assert.Contains('╔', art);
        Assert.Contains('─', art);
        Assert.Contains(Text.Title(game.CurrentPlace!.Name).Replace("The ", string.Empty, StringComparison.Ordinal)[..3], art, StringComparison.Ordinal);
    }

    [Fact]
    public void Ascii_art_is_plain_ascii()
    {
        var game = Brackenford();
        game.Submit("e");

        var art = MapArt.Draw(game.Maps.Build(), MapCharset.Ascii, 100).ToString();

        Assert.All(art, ch => Assert.True(ch < 128, $"'{ch}' is not ASCII"));
        Assert.Contains('#', art);
    }

    [Fact]
    public void Art_fits_the_width_it_is_given()
    {
        var game = Brackenford();
        foreach (var way in new[] { "e", "e", "w", "w", "w" })
        {
            game.Submit(way);
        }

        var picture = MapArt.Draw(game.Maps.Build(), MapCharset.Unicode, 40);

        Assert.True(picture.Width <= 40, $"{picture.Width} wide");
        Assert.Contains("off the edge", picture.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void On_an_island_you_explore_the_ground_around_you()
    {
        var game = Island();

        var map = game.Maps.Overland()!;

        Assert.NotEqual(MapTerrain.Unknown, map.At(map.PlayerX, map.PlayerY));
        Assert.Equal(MapTerrain.Unknown, map.At(map.PlayerX + 20, map.PlayerY + 20));
        Assert.InRange(map.Explored, 0.0001, 0.05);
        Assert.Contains(map.Settlements, s => s.Visited && s.X == map.PlayerX && s.Y == map.PlayerY);
        Assert.Contains(map.Settlements, s => !s.Visited);
    }

    [Fact]
    public void A_journey_maps_the_way_you_went()
    {
        var game = Island();
        var before = game.Maps.Overland()!.Explored;
        var home = game.Overland.SettlementAt(game.Player.Position!.Value)!;
        var to = game.Overland.Signposted(home)[0];

        game.Submit($"go to {to.Name}");

        var map = game.Maps.Overland()!;
        Assert.True(map.Explored > before);
        Assert.True(map.Settlements.Single(s => s.Name == to.Name).Visited);
        var route = game.Overland.Route(home.Cell, to.Cell)!;
        Assert.All(route, c => Assert.NotEqual(MapTerrain.Unknown, map.At(c.X, c.Y)));
    }

    [Fact]
    public void Undo_forgets_what_the_undone_journey_showed()
    {
        var game = Island();
        var before = game.Maps.Overland()!.Explored;
        var home = game.Overland.SettlementAt(game.Player.Position!.Value)!;
        game.Submit($"go to {game.Overland.Signposted(home)[0].Name}");

        game.Submit("undo");

        Assert.Equal(before, game.Maps.Overland()!.Explored);
    }

    [Fact]
    public void MAP_ISLAND_draws_the_island_and_names_settlements()
    {
        var game = Island();

        var block = game.Submit("map island").Blocks.Single(b => b.Kind == OutputKind.Map);

        Assert.Equal(MapScale.Overland, block.Map!.Scale);
        Assert.Contains("You are in ", block.Text, StringComparison.Ordinal);
        Assert.Contains("Settlements you know:", block.Text, StringComparison.Ordinal);
        var art = MapArt.Draw(block.Map, MapCharset.Ascii, 100).ToString();
        Assert.Contains('@', art);
        var town = game.Overland.SettlementAt(game.Player.Position!.Value)!;
        Assert.Contains(town.Name, art, StringComparison.Ordinal);
    }

    [Fact]
    public void Explored_cells_survive_encoding()
    {
        int[] cells = [0, 1, 2, 3, 40, 41, 97, 1000, 9215];

        var text = Cartographer.Encode(cells);

        Assert.Equal("0-3,14-15,2p,rs,73z", text);
        Assert.Equal(cells.ToHashSet(), Cartographer.Decode(text));
    }

    [Theory]
    [InlineData(5, "a few yards")]
    [InlineData(40, "about 45 yards")]
    [InlineData(500, "about 550 yards")]
    [InlineData(1700, "about a mile")]
    [InlineData(6400, "about 4 miles")]
    public void Distances_are_said_in_yards_and_miles(double metres, string said) =>
        Assert.Equal(said, Cartographer.Distance(metres));
}
