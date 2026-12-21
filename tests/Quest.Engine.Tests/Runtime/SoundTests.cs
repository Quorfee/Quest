using Quest.Engine.Packs;
using Quest.Engine.Pictures;
using Quest.Engine.Runtime;
using Quest.Engine.Sounds;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class SoundTests
{
    private static GameSession Brackenford()
    {
        var game = Sample.NewGame();
        game.Begin();
        return game;
    }

    private static Scene Outdoors => new() { Key = "k", Name = "somewhere", Setting = SceneSetting.Outdoor, Daylight = 1, Weather = "fair", Season = "summer" };

    private static Dictionary<string, double> Layers(Scene scene, int people = 0) =>
        Soundscape.For(scene, people).ToDictionary(l => l.Sound, l => l.Volume);

    [Fact]
    public void A_fine_summer_day_has_wind_and_birds_and_no_rain()
    {
        var layers = Layers(Outdoors with { Trees = 3 });

        Assert.Contains("wind", layers.Keys);
        Assert.Contains("birds", layers.Keys);
        Assert.DoesNotContain("rain", layers.Keys);
        Assert.DoesNotContain("night", layers.Keys);
    }

    [Fact]
    public void Rain_silences_the_birds_and_a_storm_drowns_everything()
    {
        Assert.DoesNotContain("birds", Layers(Outdoors with { Weather = "rain", Trees = 3 }).Keys);
        var storm = Layers(Outdoors with { Weather = "storm" });
        Assert.True(storm["storm"] > 0.8);
        Assert.True(storm["wind"] > Layers(Outdoors)["wind"]);
    }

    [Fact]
    public void Night_has_insects_and_water_can_be_heard()
    {
        var layers = Layers(Outdoors with { Daylight = 0, River = true, Sea = true });

        Assert.Contains("night", layers.Keys);
        Assert.Contains("river", layers.Keys);
        Assert.Contains("sea", layers.Keys);
        Assert.DoesNotContain("birds", layers.Keys);
    }

    [Fact]
    public void Indoors_the_rain_is_muffled_and_the_fire_crackles()
    {
        var room = Outdoors with { Setting = SceneSetting.Indoor, Weather = "rain", Furnishings = new HashSet<string> { "hearth", "barrels" } };

        var layers = Layers(room, people: 3);

        Assert.True(layers["rain"] < Layers(Outdoors with { Weather = "rain" })["rain"]);
        Assert.Contains("fire", layers.Keys);
        Assert.Contains("crowd", layers.Keys);
        Assert.DoesNotContain("birds", layers.Keys);
    }

    [Fact]
    public void Caves_drip()
    {
        Assert.Contains("drips", Layers(Outdoors with { Setting = SceneSetting.Cave }).Keys);
    }

    [Fact]
    public void The_game_works_out_the_soundscape_where_you_are()
    {
        var game = Brackenford();

        var outside = Soundscape.For(game).Select(l => l.Sound).ToList();
        game.Submit("n");
        var smithy = Soundscape.For(game).Select(l => l.Sound).ToList();

        Assert.Contains("wind", outside);
        Assert.Contains("fire", smithy);
        Assert.DoesNotContain("birds", smithy);
    }

    [Fact]
    public void Every_sound_is_made_and_loops_are_four_seconds()
    {
        foreach (var name in Soundscape.Ambient.Concat(Soundscape.Effects))
        {
            var samples = SoundSynth.Make(name);
            Assert.NotNull(samples);
            Assert.True(samples.Any(s => Math.Abs((int)s) > 1000), $"{name} is silent");
            if (SoundSynth.IsAmbient(name))
            {
                Assert.Equal((int)(SoundSynth.LoopSeconds * SoundSynth.SampleRate), samples.Length);
            }
        }

        Assert.Null(SoundSynth.Make("no-such-sound"));
        Assert.Equal(SoundSynth.Make("rain"), SoundSynth.Make("rain"));
    }

    [Fact]
    public void Doing_something_with_a_sound_asks_for_it_but_failing_does_not()
    {
        var game = Brackenford();

        Assert.Contains("steps", game.Submit("n").Sounds);
        Assert.Empty(game.Submit("n").Sounds);
    }

    [Fact]
    public void A_pack_recording_replaces_the_made_sound()
    {
        var root = Path.Combine(Path.GetTempPath(), "quest-sounds-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "sounds"));
            File.WriteAllBytes(Path.Combine(root, "sounds", "door.wav"), Wave(44100, 2, [1000, -1000, 2000, -2000, 3000, -3000, 4000, -4000]));
            var library = new SoundLibrary([new PackManifest { Id = "test", Name = "Test", Version = new PackVersion(1, 0, 0), Folder = root }]);

            var door = library.Get("door")!;

            Assert.Equal(2, door.Length);
            Assert.All(door, s => Assert.Equal(0, s));
            Assert.Equal(SoundSynth.Make("rain"), library.Get("rain"));
            Assert.Null(library.FileFor("../door"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Wave_files_are_read_mixed_to_mono_and_resampled()
    {
        var samples = WaveFile.Read(Wave(11025, 1, [100, 200, 300, 400]), 22050);

        Assert.Equal(8, samples.Length);
        Assert.Equal(100, samples[0]);
        Assert.Equal(150, samples[1]);
        Assert.Throws<InvalidDataException>(() => WaveFile.Read([1, 2, 3], 22050));
    }

    private static byte[] Wave(int rate, short channels, short[] samples)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        w.Write("RIFF"u8);
        w.Write(36 + (samples.Length * 2));
        w.Write("WAVEfmt "u8);
        w.Write(16);
        w.Write((short)1);
        w.Write(channels);
        w.Write(rate);
        w.Write(rate * channels * 2);
        w.Write((short)(channels * 2));
        w.Write((short)16);
        w.Write("data"u8);
        w.Write(samples.Length * 2);
        foreach (var s in samples)
        {
            w.Write(s);
        }

        w.Flush();
        return stream.ToArray();
    }
}
