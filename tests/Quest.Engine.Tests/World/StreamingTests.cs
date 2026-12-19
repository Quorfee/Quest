using System.Diagnostics;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.Tests.Support;
using Quest.Engine.World;

namespace Quest.Engine.Tests.World;

public sealed class StreamingTests(ITestOutputHelper output) : IDisposable
{
    private static readonly Lazy<GameContent> Isle = new(() => PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "isle"));
    private static readonly Cause Test = Cause.Of("test");

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "quest-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private GameSession NewGame()
    {
        var game = new GameSession(Isle.Value, 1, _directory);
        game.Begin();
        return game;
    }

    /// <summary>Puts the player on dry ground some way off and lets the world catch up.</summary>
    private static void Teleport(GameSession game, int dx, int dy)
    {
        var island = (IslandGenerator)game.Layout;
        var at = game.Player.Position!.Value;
        game.Ledger.SetPosition(game.Player.Id, island.DryNear(at.X + dx, at.Y + dy), Test);
        game.Settle();
    }

    /// <summary>Puts the player in the nth nearest other settlement, which is always on land.</summary>
    private static void Travel(GameSession game, int nth = 0)
    {
        var island = (IslandGenerator)game.Layout;
        var at = game.Player.Position!.Value;
        var there = island.Plan.Settlements
            .Select(island.StartIn)
            .Where(p => Math.Abs(p.X - at.X) > 200 || Math.Abs(p.Y - at.Y) > 200)
            .OrderBy(p => p.DistanceTo(at))
            .ElementAt(nth);
        game.Ledger.SetPosition(game.Player.Id, there, Test);
        game.Settle();
    }

    [Fact]
    public void The_sandbox_story_starts_in_the_biggest_settlement_on_the_island()
    {
        var game = NewGame();
        var island = Assert.IsType<IslandGenerator>(game.Layout);
        var city = island.Plan.Settlements.First(s => s.Kind == SettlementKind.City);

        Assert.True(game.Layout.Streamed);
        Assert.Equal(city.Name, game.CurrentPlace?.Name);
        Assert.Contains($"{city.Name} is a city", game.Submit("look").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_place_graph_covers_only_a_window_round_the_player()
    {
        var game = NewGame();
        var window = game.Places.Window;

        Assert.True(window.Width < 300 && window.Depth < 300, $"Window is {window.Width} by {window.Depth}.");
        Assert.True(window.Contains(game.Player.Position!.Value));
        Assert.All(game.Places.Places, p => Assert.All(p.Cells, c => Assert.True(window.Contains(c))));
    }

    [Fact]
    public void The_window_follows_the_player_across_the_island()
    {
        var game = NewGame();
        var before = game.Places.Window;

        Travel(game);

        var after = game.Places.Window;
        Assert.NotEqual(before, after);
        Assert.True(after.Contains(game.Player.Position!.Value));
        Assert.NotNull(game.CurrentPlace);
        Assert.DoesNotContain("can't", game.Submit("look").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Small_steps_inside_the_window_leave_it_where_it_is()
    {
        var game = NewGame();
        var before = game.Places.Window;

        Teleport(game, 3, 0);

        Assert.Equal(before, game.Places.Window);
    }

    [Fact]
    public async Task Far_chunks_are_dropped_to_stay_within_the_memory_budget_but_changes_are_kept()
    {
        var game = NewGame();
        game.ChunkBudget = 200;
        var start = game.Player.Position!.Value;
        game.Ledger.SetBlock(start.Below, Id.Of("base", "planks"), Test);
        game.Settle();

        Travel(game, 3);
        await game.Streaming.WaitAsync(TestContext.Current.CancellationToken);
        Travel(game, 2);

        Assert.True(game.Blocks.IsLoaded(start.Below.Chunk), "A changed chunk was dropped.");
        Assert.True(game.Blocks.LoadedCount < 3000, $"{game.Blocks.LoadedCount} chunks held.");
        Assert.Equal("planks", game.Blocks.MaterialAt(start.Below).Id.Name);
    }

    [Fact]
    public async Task Chunks_made_in_the_background_match_chunks_made_on_demand()
    {
        var plan = new IslandPlan(IslandPlan.Choose(Isle.Value), 1);
        var palette = new MaterialPalette(Isle.Value.Materials.Values);
        var early = new VoxelWorld(palette, new IslandGenerator(plan, 1));
        var late = new VoxelWorld(palette, new IslandGenerator(plan, 1));
        var island = (IslandGenerator)early.Generator;
        var at = island.Start;
        var chunks = new BlockBounds(at.Offset(-40, -40, -20), at.Offset(40, 40, 20)).Chunks().ToList();

        await early.Prefetch(chunks).WaitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, early.LoadedCount);
        Assert.All(chunks, c => Assert.Equal(late.ChunkAt(c).Encode(palette), early.ChunkAt(c).Encode(palette)));
        Assert.Equal(chunks.Count, early.LoadedCount);
    }

    [Fact]
    public void Towns_are_split_into_quarters_round_their_middle()
    {
        var game = NewGame();
        var city = game.CurrentPlace!;
        var island = (IslandGenerator)game.Layout;
        var area = island.Areas.First(a => a.Name == city.Name);

        Assert.Equal(area.Id.ToString(), city.Key);
        var quarters = game.Places.Places.Where(p => p.Name.EndsWith($"side of {city.Name}", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(quarters);
        Assert.All(quarters, q => Assert.Equal(city, q.Parent));
    }

    [Fact]
    public void No_place_has_two_exits_the_same_way()
    {
        var game = NewGame();
        Travel(game);

        Assert.All(game.Places.Places, p => Assert.Equal(p.Portals.Count, p.Portals.Select(x => x.Direction).Distinct().Count()));
    }

    [Fact]
    public void Restoring_a_save_brings_the_window_back_round_the_player()
    {
        var game = NewGame();
        game.Submit("save");
        var position = game.Player.Position;

        Travel(game);
        Assert.Contains("Restored.", game.Submit("restore").Text, StringComparison.Ordinal);

        Assert.Equal(position, game.Player.Position);
        Assert.True(game.Places.Window.Contains(position!.Value));
        Assert.NotNull(game.CurrentPlace);
    }

    [Fact]
    public async Task Benchmark_starting_and_crossing_the_island_stays_quick()
    {
        // Loose ceilings: CI machines vary. The timings are printed so trends show in the logs.
        var clock = Stopwatch.StartNew();
        var game = NewGame();
        var start = clock.Elapsed;

        clock.Restart();
        game.Submit("look");
        var look = clock.Elapsed;

        clock.Restart();
        Travel(game);
        var move = clock.Elapsed;

        await game.Streaming.WaitAsync(TestContext.Current.CancellationToken);
        clock.Restart();
        Teleport(game, 0, -70);
        var prefetched = clock.Elapsed;

        output.WriteLine($"start {start.TotalMilliseconds:F0} ms, look {look.TotalMilliseconds:F0} ms, " +
                         $"window move {move.TotalMilliseconds:F0} ms, prefetched move {prefetched.TotalMilliseconds:F0} ms, " +
                         $"{game.Blocks.LoadedCount} chunks, {game.Places.Places.Count} places");
        Assert.True(start < TimeSpan.FromSeconds(20), $"Starting took {start}.");
        Assert.True(look < TimeSpan.FromSeconds(3), $"Looking took {look}.");
        Assert.True(move < TimeSpan.FromSeconds(8), $"Moving the window took {move}.");
        Assert.True(prefetched < TimeSpan.FromSeconds(8), $"Moving into prefetched ground took {prefetched}.");
    }
}
