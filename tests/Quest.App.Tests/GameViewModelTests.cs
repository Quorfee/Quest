using Quest.Engine.Runtime;

namespace Quest.App.Tests;

/// <summary>The shared front-end model the desktop and phone apps bind to, played without a window.</summary>
public sealed class GameViewModelTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "quest-app-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    private GameViewModel Start()
    {
        var model = new GameViewModel();
        model.Start(story: "brackenford", packsFolder: Packs, dataFolder: _data);
        return model;
    }

    internal static string Packs
    {
        get
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "Quest.slnx")))
                {
                    return Path.Combine(dir.FullName, "packs");
                }
            }

            throw new DirectoryNotFoundException("No repository root.");
        }
    }

    private static void Type(GameViewModel model, string line)
    {
        model.Input = line;
        model.Submit();
    }

    [Fact]
    public void Starting_shows_the_story_and_the_top_level_chips()
    {
        var model = Start();

        Assert.Equal("Brackenford", model.Story[0].Text);
        Assert.Contains(model.Chips, c => c.Command == "look");
        Assert.Contains(model.Chips, c => c.Kind == ChipKind.Direction);
        Assert.False(model.CanGoBack);
    }

    [Fact]
    public void Tapping_a_thing_offers_its_verbs_and_tapping_a_verb_plays_it()
    {
        var model = Start();
        Type(model, "n");

        model.Tap(model.Chips.Single(c => c.Label == "Pick"));
        Assert.True(model.CanGoBack);
        Assert.Equal("Pick", model.ChipHeading);

        model.Tap(model.Chips.Single(c => c.Label == "Take"));

        Assert.Contains(model.Story, b => b.Text == "> take the pick");
        Assert.Contains(model.Story, b => b.Text.Contains("Taken.", StringComparison.Ordinal));
        Assert.False(model.CanGoBack);
    }

    [Fact]
    public void A_verb_that_wants_a_second_thing_asks_for_it_before_playing()
    {
        var model = Start();
        Type(model, "n");
        Type(model, "take pick");
        Type(model, "s");
        Type(model, "e");
        Type(model, "n");
        var before = model.Story.Count;

        model.Tap(model.Chips.Single(c => c.Label == "Pick"));
        model.Tap(model.Chips.Single(c => c.Label == "Give"));

        Assert.Equal(before, model.Story.Count);
        Assert.Equal("Give pick", model.ChipHeading);
        var to = Assert.Single(model.Chips);
        Assert.StartsWith("give the pick to ", to.Command, StringComparison.Ordinal);
    }

    [Fact]
    public void A_person_gets_topic_tiles()
    {
        var model = Start();
        Type(model, "e");
        Type(model, "n");

        model.Tap(model.Chips.Single(c => c.Tags.Contains("person")));

        Assert.True(model.HasTopics);
        Assert.Contains(model.Topics, t => t.Command.EndsWith("about brooch", StringComparison.Ordinal));
        model.Back();
        Assert.False(model.HasTopics);
    }

    [Fact]
    public void A_paused_game_comes_back_on_the_next_start_but_not_after_resuming()
    {
        var model = Start();
        Type(model, "n");
        Type(model, "take pick");

        model.Suspend();
        var restarted = Start();
        Assert.Contains(restarted.Story, b => b.Text.Contains("where you left off", StringComparison.Ordinal));
        Type(restarted, "inventory");
        Assert.Contains(restarted.Story, b => b.Text.Contains("pick", StringComparison.Ordinal));

        // Paused and resumed with the game still in memory: the copy on disk is dropped.
        model.Suspend();
        model.Unsuspend();
        Assert.DoesNotContain(Start().Story, b => b.Text.Contains("where you left off", StringComparison.Ordinal));
    }

    [Fact]
    public void Quitting_leaves_nothing_to_resume()
    {
        var model = Start();
        Type(model, "n");
        model.Input = "quit";

        Assert.False(model.Submit());
        model.Suspend();

        Assert.DoesNotContain(Start().Story, b => b.Text.Contains("where you left off", StringComparison.Ordinal));
    }

    [Fact]
    public void Text_size_is_kept_between_runs_and_stays_in_bounds()
    {
        var model = Start();
        var size = model.TextSize;

        model.Bigger();
        Assert.Equal(size + 2, Start().TextSize);

        for (var i = 0; i < 30; i++)
        {
            model.Smaller();
        }

        Assert.Equal(GameViewModel.SmallestText, model.TextSize);
    }

    [Fact]
    public void MAP_opens_the_map_and_it_follows_the_player()
    {
        var model = Start();
        Assert.False(model.ShowMap);
        Assert.Null(model.Map);

        model.Input = "map";
        model.Submit();

        Assert.True(model.ShowMap);
        var first = model.Map!.Local!.Here.Key;
        Assert.False(model.HasIsland);
        model.Input = "e";
        model.Submit();
        Assert.NotEqual(first, model.Map!.Local!.Here.Key);

        model.ToggleMap();
        Assert.Null(model.Map);
    }

    [Fact]
    public void Pictures_follow_the_player_and_can_be_turned_off_and_remembered()
    {
        var model = Start();
        Assert.NotNull(model.Picture);
        var first = model.Picture.Key;

        model.Input = "n";
        model.Submit();
        Assert.NotEqual(first, model.Picture!.Key);

        model.Input = "pictures off";
        model.Submit();
        Assert.False(model.ShowPictures);
        Assert.Null(model.Picture);

        Assert.False(Start().ShowPictures);
    }

    [Fact]
    public void The_3D_view_takes_the_pictures_place_and_faces_the_way_you_went()
    {
        var model = Start();
        Assert.True(model.ShowScene);

        model.Show3D = true;
        Assert.False(model.ShowScene);
        var turn = model.Turn;
        model.Input = "e";
        model.Submit();

        Assert.InRange(model.Facing, Math.PI / 4, Math.PI * 3 / 4);
        Assert.True(model.Turn > turn);
        var facing = model.Facing;
        model.TurnView(-2);
        Assert.Equal(facing - (Math.PI / 2), model.Facing, 6);
    }

    [Fact]
    public void Sound_follows_the_story_and_its_settings_are_remembered()
    {
        var model = Start();
        Assert.Contains("wind", model.Mixer.Targets.Keys);

        model.Input = "n";
        model.Submit();
        Assert.Contains("fire", model.Mixer.Targets.Keys);
        Assert.Equal(1, model.Mixer.Playing);

        model.Volume = 0.3;
        model.EffectsVolume = 0.2;
        model.SoundOn = false;
        var again = Start();
        Assert.False(again.SoundOn);
        Assert.Equal(0.3, again.Volume, 3);
        Assert.Equal(0.2, again.EffectsVolume, 3);
    }

    [Fact]
    public void The_mixer_fades_between_scenes_and_plays_effects_once()
    {
        // Steady sounds, so loudness is exact.
        var mixer = new Quest.App.Audio.Mixer(_ => Enumerable.Repeat((short)10000, 4410).ToArray()) { Master = 1, Ambience = 1, Effects = 1 };
        var buffer = new short[Quest.Engine.Sounds.SoundSynth.SampleRate / 10];

        mixer.SetAmbience([new("wind", 0.5)]);
        mixer.Fill(buffer);
        Assert.InRange((int)buffer[0], 0, 10);
        for (var i = 0; i < 10; i++)
        {
            mixer.Fill(buffer);
        }

        Assert.Equal(5000, buffer[^1]);

        mixer.SetAmbience([]);
        for (var i = 0; i < 20; i++)
        {
            mixer.Fill(buffer);
        }

        Assert.All(buffer, s => Assert.Equal(0, s));

        mixer.Play("coins");
        Assert.Equal(1, mixer.Playing);
        mixer.Fill(buffer);
        Assert.Equal(10000, buffer[0]);
        mixer.Fill(buffer);
        Assert.Equal(0, mixer.Playing);

        mixer.Enabled = false;
        mixer.Play("coins");
        Assert.Equal(0, mixer.Playing);
    }

    [Fact]
    public void Reading_options_are_kept_between_runs()
    {
        var model = Start();
        model.Colours = ColourChoice.WhiteOnBlack;
        model.Font = FontChoice.Clear;
        model.RoomyLines = true;
        model.ReduceMotion = true;

        var again = Start();

        Assert.Equal(ColourChoice.WhiteOnBlack, again.Colours);
        Assert.Equal(FontChoice.Clear, again.Font);
        Assert.True(again.RoomyLines);
        Assert.True(again.ReduceMotion);
        Assert.Equal(Math.Round(again.TextSize * 1.9), again.LineHeight);
    }

    [Fact]
    public void Text_size_and_motion_follow_the_device_until_the_player_chooses()
    {
        var model = new GameViewModel { DeviceReducesMotion = true };
        model.LoadSettings(_data);
        model.FollowDeviceTextScale(1.5);
        Assert.Equal(26, model.TextSize);
        Assert.True(model.ReduceMotion);

        // Choosing something else must not freeze the size the device asked for.
        model.Colours = ColourChoice.Cream;
        var later = new GameViewModel();
        later.LoadSettings(_data);
        later.FollowDeviceTextScale(1);
        Assert.Equal(17, later.TextSize);

        model.Smaller();
        model.ReduceMotion = false;
        later = new GameViewModel { DeviceReducesMotion = true };
        later.LoadSettings(_data);
        later.FollowDeviceTextScale(2);
        Assert.Equal(24, later.TextSize);
        Assert.False(later.ReduceMotion);
    }

    [Fact]
    public void Each_reply_is_announced_even_when_it_is_the_same_as_the_last()
    {
        var model = Start();
        var announced = new List<string>();
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(GameViewModel.Latest))
            {
                announced.Add(model.Latest);
            }
        };

        Type(model, "xyzzy");
        Type(model, "xyzzy");

        Assert.Equal(2, announced.Count);
        Assert.Equal(announced[0].Trim(), announced[1].Trim());
        Assert.DoesNotContain("> xyzzy", announced[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Starting_in_the_background_starts_once()
    {
        var model = new GameViewModel();
        var first = model.StartAsync(story: "brackenford", packsFolder: Packs, dataFolder: _data);
        var second = model.StartAsync(story: "brackenford", packsFolder: Packs, dataFolder: _data);
        await Task.WhenAll(first, second);

        Assert.NotNull(model.Game);
        Assert.Single(model.Story, b => b.Kind == "Title");
    }

    [Fact]
    public void The_picture_can_be_said_in_words()
    {
        var model = Start();
        Assert.Contains(model.Picture!.Name, Quest.Engine.Pictures.SceneText.Describe(model.Picture), StringComparison.Ordinal);
        Assert.Equal(
            "Picture of the ford: a night sky, rain, a river with a bridge and trees.",
            Quest.Engine.Pictures.SceneText.Describe(new() { Key = "k", Name = "the ford", Daylight = 0, Weather = "rain", River = true, Bridge = true, Trees = 3 }));
    }
}
