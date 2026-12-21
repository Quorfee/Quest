using Quest.Engine.Ledger;
using Quest.Engine.Packs;
using Quest.Engine.Pictures;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Tests.Support;
using Quest.Engine.World;

namespace Quest.Engine.Tests.Runtime;

public class VoxelViewTests
{
    private static readonly Lazy<GameContent> Isle = new(() => PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "isle"));

    private static GameSession Brackenford()
    {
        var game = Sample.NewGame();
        game.Begin();
        return game;
    }

    private static int Blue(int rgb) => rgb & 0xFF;

    [Fact]
    public void Looking_up_outdoors_shows_sky_and_down_shows_ground()
    {
        var game = Brackenford();
        var camera = VoxelView.CameraFor(game, 0);

        var up = VoxelView.Render(game, camera with { Pitch = 1.2 }, 40, 20);
        var down = VoxelView.Render(game, camera with { Pitch = -1.2 }, 40, 20);

        Assert.Equal(40, up.Width);
        Assert.Equal(20, up.Height);
        var skyish = up.Pixels.Count(p => Blue(p) > ((p >> 8) & 0xFF) - 10 && Blue(p) > 100);
        Assert.True(skyish > up.Pixels.Length * 3 / 4, $"{skyish} of {up.Pixels.Length} look like sky");
        Assert.NotEqual(up.Pixels, down.Pixels);
    }

    [Fact]
    public void Turning_changes_the_view_and_the_same_view_draws_the_same()
    {
        var game = Brackenford();

        var north = VoxelView.Render(game, VoxelView.CameraFor(game, 0), 48, 24);
        var again = VoxelView.Render(game, VoxelView.CameraFor(game, 0), 48, 24);
        var east = VoxelView.Render(game, VoxelView.CameraFor(game, Math.PI / 2), 48, 24);

        Assert.Equal(north.Pixels, again.Pixels);
        Assert.NotEqual(north.Pixels, east.Pixels);
    }

    [Fact]
    public void Drawing_never_makes_new_chunks()
    {
        var game = new GameSession(Isle.Value, 1);
        game.Begin();
        var loaded = game.Blocks.LoadedCount;

        for (var yaw = 0.0; yaw < Math.PI * 2; yaw += Math.PI / 2)
        {
            VoxelView.Render(game, VoxelView.CameraFor(game, yaw, 0), 64, 32);
        }

        Assert.Equal(loaded, game.Blocks.LoadedCount);
    }

    [Fact]
    public void People_stand_in_the_view()
    {
        var game = Brackenford();
        var npc = game.World.Entities.First(e => e.Kind == EntityKind.Npc);
        var at = game.Player.Position!.Value;
        var spot = Enumerable.Range(3, 6).Select(n => at.Offset(0, n, 0)).FirstOrDefault(game.Blocks.IsOpen);
        Assert.True(game.Blocks.IsOpen(spot), "no open ground north of the start");
        var camera = VoxelView.CameraFor(game, 0, 0);
        game.Ledger.SetPosition(npc.Id, new BlockPos(at.X + 30, at.Y - 30, at.Z), Cause.Of("test"));
        var without = VoxelView.Render(game, camera, 48, 24);

        game.Ledger.SetPosition(npc.Id, spot, Cause.Of("test"));
        var with = VoxelView.Render(game, camera, 48, 24);

        var changed = Enumerable.Range(0, without.Pixels.Length).Where(i => without.Pixels[i] != with.Pixels[i]).ToList();
        Assert.NotEmpty(changed);
        Assert.All(changed, i => Assert.InRange(i % 48, 16, 32));
    }
}
