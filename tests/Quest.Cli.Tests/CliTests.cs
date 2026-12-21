using Quest.Engine.Runtime;

namespace Quest.Cli.Tests;

public class TextWrapperTests
{
    [Fact]
    public void Wraps_at_word_boundaries_within_the_width()
    {
        var lines = TextWrapper.Wrap("The west road runs muddy between hawthorn hedges, rutted by cartwheels.", 24).ToList();

        Assert.All(lines, l => Assert.True(l.Length <= 24, l));
        Assert.Equal("The west road runs muddy between hawthorn hedges, rutted by cartwheels.", string.Join(' ', lines));
    }

    [Fact]
    public void Keeps_paragraph_breaks() =>
        Assert.Equal(["One.", string.Empty, "Two."], TextWrapper.Wrap("One.\n\nTwo.", 40));

    [Fact]
    public void Breaks_a_word_too_long_for_any_line()
    {
        var lines = TextWrapper.Wrap(new string('a', 50), 20).ToList();

        Assert.Equal([20, 20, 10], lines.Select(l => l.Length));
    }
}

public class CliOptionsTests
{
    [Fact]
    public void Reads_every_option()
    {
        var options = CliOptions.Parse(["--story", "brackenford", "--seed", "7", "--plain", "--width", "60", "--saves", "s", "--script", "f"], out var error);

        Assert.Null(error);
        Assert.Equal(new CliOptions { Story = "brackenford", Seed = 7, Plain = true, Width = 60, SaveDirectory = "s", Script = "f" }, options);
    }

    [Fact]
    public void Island_map_is_a_flag() =>
        Assert.True(CliOptions.Parse(["--island-map", "--seed", "3"], out _).IslandMap);

    [Fact]
    public void Unknown_options_and_missing_values_show_help_with_a_reason()
    {
        Assert.True(CliOptions.Parse(["--colour"], out var unknown).Help);
        Assert.Contains("--colour", unknown, StringComparison.Ordinal);

        Assert.True(CliOptions.Parse(["--seed"], out var missing).Help);
        Assert.Contains("needs a value", missing, StringComparison.Ordinal);
    }
}

public class RendererTests
{
    [Fact]
    public void Plain_mode_writes_no_escape_codes()
    {
        var output = new StringWriter();
        var renderer = new Renderer(output, plain: true, () => 40);
        var result = new GameOutput();
        result.Add(OutputKind.Title, "Brackenford");
        result.Add(OutputKind.Error, "You can't go that way.");

        renderer.Write(result);

        Assert.DoesNotContain('\u001b', output.ToString());
        Assert.Contains("BRACKENFORD", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Colour_mode_styles_errors()
    {
        var output = new StringWriter();
        var renderer = new Renderer(output, plain: false, () => 40);
        var result = new GameOutput();
        result.Error("You can't go that way.");

        renderer.Write(result);

        Assert.Contains("\u001b[31mYou can't go that way.\u001b[0m", output.ToString(), StringComparison.Ordinal);
    }
}

public class MapRenderingTests
{
    private static GameSession NewGame()
    {
        var game = new GameSession(Engine.Packs.PackLoader.Load(Engine.Packs.DirectoryPackSource.FindAll(Launcher.FindPacks()!), "brackenford"), 1);
        game.Begin();
        return game;
    }

    [Theory]
    [InlineData("box", '╔')]
    [InlineData("ascii", '#')]
    public void MAP_is_drawn_in_the_chosen_style(string style, char mark)
    {
        var output = new StringWriter();
        var renderer = new Renderer(output, plain: true, () => 100, style);

        renderer.Write(NewGame().Submit("map"));

        Assert.Contains(mark, output.ToString());
        Assert.DoesNotContain("Ways out:", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void The_text_style_says_the_map_in_words()
    {
        var output = new StringWriter();
        var renderer = new Renderer(output, plain: true, () => 100, "text");

        renderer.Write(NewGame().Submit("map"));

        Assert.Contains("Ways out:", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain('╔', output.ToString());
    }

    [Fact]
    public void Map_style_is_an_option()
    {
        Assert.Equal("ascii", CliOptions.Parse(["--map", "ascii"], out _).Map);
        Assert.True(CliOptions.Parse(["--map", "fancy"], out var error).Help);
        Assert.Contains("box, ascii or text", error, StringComparison.Ordinal);
    }
}

public class PictureRenderingTests
{
    private static GameSession NewGame()
    {
        var game = new GameSession(Engine.Packs.PackLoader.Load(Engine.Packs.DirectoryPackSource.FindAll(Launcher.FindPacks()!), "brackenford"), 1);
        return game;
    }

    [Fact]
    public void In_colour_each_new_place_gets_a_picture_in_half_blocks()
    {
        var game = NewGame();
        var output = new StringWriter();
        var renderer = new Renderer(output, plain: false, () => 60, "box", () => game.Pictures.Enabled);

        renderer.Write(game.Begin());
        var once = output.ToString().Count(ch => ch == '▀');
        renderer.Write(game.Submit("look"));

        Assert.Equal(59 * 15, once);
        Assert.Equal(once, output.ToString().Count(ch => ch == '▀'));
    }

    [Fact]
    public void Plain_mode_and_PICTURES_OFF_show_none()
    {
        var game = NewGame();
        var plain = new StringWriter();
        new Renderer(plain, plain: true, () => 60, "box", () => true).Write(game.Begin());
        game.Submit("pictures off");
        var off = new StringWriter();
        new Renderer(off, plain: false, () => 60, "box", () => game.Pictures.Enabled).Write(game.Submit("n"));

        Assert.DoesNotContain('▀', plain.ToString());
        Assert.DoesNotContain('▀', off.ToString());
    }
}

public class LauncherTests
{
    [Fact]
    public void Finds_the_packs_and_lists_stories_but_not_the_base_pack()
    {
        var packs = Launcher.FindPacks();

        Assert.NotNull(packs);
        var stories = Launcher.Stories(Engine.Packs.DirectoryPackSource.FindAll(packs));
        Assert.Contains(stories, s => s.Id == "brackenford");
        Assert.DoesNotContain(stories, s => s.Id == "base");
    }

    [Fact]
    public void With_several_stories_and_none_named_the_bundled_sandbox_plays()
    {
        var packs = Engine.Packs.DirectoryPackSource.FindAll(Launcher.FindPacks()!);

        Assert.Equal("isle", Launcher.DefaultStory(packs));
    }
}
