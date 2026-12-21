using Quest.Engine.Packs;
using Quest.Engine.Pictures;
using Quest.Engine.Runtime;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class PictureTests
{
    private static GameSession Brackenford()
    {
        var game = Sample.NewGame();
        game.Begin();
        return game;
    }

    private static Scene SceneAfter(params string[] moves)
    {
        var game = Brackenford();
        foreach (var move in moves)
        {
            game.Submit(move);
        }

        return game.Pictures.Current()!;
    }

    [Fact]
    public void Every_place_heading_carries_its_picture()
    {
        var game = Brackenford();

        var heading = game.Submit("look").Blocks.First(b => b.Kind == OutputKind.Heading);

        Assert.NotNull(heading.Scene);
        Assert.Equal(game.CurrentPlace!.Key, heading.Scene.Key);
    }

    [Fact]
    public void A_room_is_painted_indoors_with_what_is_in_it()
    {
        var smithy = SceneAfter("n");

        Assert.Equal(SceneSetting.Indoor, smithy.Setting);
        Assert.Contains("anvil", smithy.Furnishings);
        Assert.Contains("hearth", smithy.Furnishings);
    }

    [Fact]
    public void The_bridge_shows_the_river_and_the_bridge()
    {
        var bridge = SceneAfter("e", "e");

        Assert.Equal(SceneSetting.Outdoor, bridge.Setting);
        Assert.True(bridge.River);
        Assert.True(bridge.Bridge);
    }

    [Fact]
    public void Painting_is_the_same_every_time_for_the_same_scene()
    {
        var scene = SceneAfter("e");

        var first = ScenePainter.Paint(scene);
        var second = ScenePainter.Paint(scene);

        Assert.Equal(ScenePainter.Width, first.Width);
        Assert.Equal(ScenePainter.Height, first.Height);
        Assert.Equal(first.Pixels, second.Pixels);
    }

    [Fact]
    public void Night_is_darker_than_day_and_weather_shows()
    {
        var scene = SceneAfter("e");

        var day = Brightness(ScenePainter.Paint(scene with { Daylight = 1, Weather = "clear" }));
        var night = Brightness(ScenePainter.Paint(scene with { Daylight = 0, Weather = "clear" }));
        var fog = ScenePainter.Paint(scene with { Weather = "fog" });

        Assert.True(night < day / 2, $"night {night}, day {day}");
        Assert.NotEqual(ScenePainter.Paint(scene with { Weather = "fair" }).Pixels, fog.Pixels);
    }

    [Theory]
    [InlineData(SceneSetting.Indoor)]
    [InlineData(SceneSetting.Cave)]
    [InlineData(SceneSetting.Outdoor)]
    public void Every_setting_paints_the_whole_picture(SceneSetting setting)
    {
        var scene = SceneAfter() with { Setting = setting, Sea = true, Boat = true, Tower = true, Well = true, Mountains = true, Pond = true, Trees = 12, Wood = true, Weather = "blizzard" };

        var raster = ScenePainter.Paint(scene);

        Assert.True(raster.Pixels.Distinct().Count() > 20);
    }

    [Fact]
    public void PICTURES_OFF_and_ON_switch_them_without_taking_time()
    {
        var game = Brackenford();
        var turns = game.Turns;

        Assert.Contains("words only", game.Submit("pictures off").Text, StringComparison.Ordinal);
        Assert.False(game.Pictures.Enabled);
        game.Submit("pictures on");
        Assert.True(game.Pictures.Enabled);
        game.Submit("pictures");
        Assert.False(game.Pictures.Enabled);
        Assert.Equal(turns, game.Turns);
    }

    [Fact]
    public void A_pack_can_give_a_place_its_own_picture()
    {
        var root = Path.Combine(Path.GetTempPath(), "quest-pictures-" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyFolder(Repo.Packs, root);
            var smithy = Path.Combine(root, "brackenford", "places", "smithy.md");
            File.WriteAllText(smithy, File.ReadAllText(smithy).Replace("content: place", "content: place\npicture: pictures/smithy.png", StringComparison.Ordinal));
            Directory.CreateDirectory(Path.Combine(root, "brackenford", "pictures"));
            File.WriteAllBytes(Path.Combine(root, "brackenford", "pictures", "smithy.png"), [0x89, 0x50, 0x4E, 0x47]);
            var game = new GameSession(PackLoader.Load(DirectoryPackSource.FindAll(root), "brackenford"), 1);
            game.Begin();

            game.Submit("n");

            Assert.Equal(Path.Combine(root, "brackenford", "pictures", "smithy.png"), game.Pictures.Current()!.Picture);
            game.Submit("s");
            Assert.Null(game.Pictures.Current()!.Picture);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_picture_path_cannot_leave_the_pack()
    {
        var root = Path.Combine(Path.GetTempPath(), "quest-pictures-" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyFolder(Repo.Packs, root);
            var smithy = Path.Combine(root, "brackenford", "places", "smithy.md");
            File.WriteAllText(smithy, File.ReadAllText(smithy).Replace("content: place", "content: place\npicture: ../outside.png", StringComparison.Ordinal));
            File.WriteAllBytes(Path.Combine(root, "outside.png"), [0x89, 0x50, 0x4E, 0x47]);
            var game = new GameSession(PackLoader.Load(DirectoryPackSource.FindAll(root), "brackenford"), 1);
            game.Begin();

            game.Submit("n");

            Assert.Null(game.Pictures.Current()!.Picture);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static double Brightness(PictureRaster raster) =>
        raster.Pixels.Average(p => ((p >> 16) & 0xFF) + ((p >> 8) & 0xFF) + (p & 0xFF));

    private static void CopyFolder(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
