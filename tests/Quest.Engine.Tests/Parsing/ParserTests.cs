using Quest.Engine.Core;
using Quest.Engine.Parsing;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Parsing;

public class ParserTests
{
    private readonly Lexicon _lexicon = Lexicon.From(BasePack.Content);
    private readonly InputNormaliser _normaliser;
    private readonly CommandParser _parser;

    public ParserTests()
    {
        _lexicon.Learn(["lamp", "rusty axe", "hand axe", "brass key", "iron key", "oak chest", "goblin", "rope", "miller", "cave", "stone wall", "sword", "torch"]);
        _normaliser = new InputNormaliser(_lexicon);
        _parser = new CommandParser(_lexicon);
    }

    private CommandFrame Parse(string line)
    {
        var commands = _normaliser.Split(line);
        var result = _parser.Parse(Assert.Single(commands));
        Assert.True(result.Succeeded, result.Error);
        return result.Frame!;
    }

    private string Fails(string line) => _parser.Parse(_normaliser.Split(line).Single()).Error!;

    [Fact]
    public void Boils_a_rich_sentence_down_to_a_frame_keeping_manner_and_slot_hints()
    {
        var frame = Parse("I would like to impale the goblin with the rusty axe in my armoured left hand");

        Assert.Equal(Id.Parse("base:hit"), frame.Verb);
        Assert.Equal("impale", frame.VerbWord);
        Assert.Equal("goblin", frame.DirectObject!.Items.Single().Head);
        var axe = frame.Instrument!.Items.Single();
        Assert.Equal("axe", axe.Head);
        Assert.Equal(["rusty"], axe.Adjectives);
        Assert.Equal(["left hand"], frame.Hints);
    }

    [Theory]
    [InlineData("n", "base:go", Direction.North)]
    [InlineData("SW", "base:go", Direction.SouthWest)]
    [InlineData("u", "base:go", Direction.Up)]
    [InlineData("go north", "base:go", Direction.North)]
    [InlineData("walk to the east", "base:go", Direction.East)]
    [InlineData("in", "base:go", Direction.In)]
    [InlineData("dig down", "base:dig", Direction.Down)]
    public void Parses_directions(string line, string verb, Direction direction)
    {
        var frame = Parse(line);
        Assert.Equal(Id.Parse(verb), frame.Verb);
        Assert.Equal(direction, frame.Direction);
    }

    [Theory]
    [InlineData("i", "base:inventory")]
    [InlineData("l", "base:look")]
    [InlineData("x lamp", "base:examine")]
    [InlineData("z", "base:wait")]
    [InlineData("g", "base:again")]
    [InlineData("look at the lamp", "base:examine")]
    [InlineData("pick up the lamp", "base:take")]
    [InlineData("pick the lamp up", "base:take")]
    [InlineData("put the lamp down", "base:drop")]
    [InlineData("please kindly take the lamp", "base:take")]
    [InlineData("go in", "base:enter")]
    [InlineData("put the torch out", "base:extinguish")]
    public void Maps_abbreviations_synonyms_and_phrasal_verbs_to_canonical_verbs(string line, string verb) =>
        Assert.Equal(Id.Parse(verb), Parse(line).Verb);

    [Fact]
    public void Prepositions_become_indirect_objects()
    {
        var frame = Parse("put the brass key in the oak chest");

        Assert.Equal(Id.Parse("base:put"), frame.Verb);
        Assert.Equal(["brass"], frame.DirectObject!.Items.Single().Adjectives);
        Assert.Equal("in", frame.Indirect!.Preposition);
        Assert.Equal("chest", frame.Indirect.Noun.Items.Single().Head);
    }

    [Fact]
    public void Multiple_objects_and_all_except()
    {
        Assert.Equal(["lamp", "rope"], Parse("take the lamp and the rope").DirectObject!.Items.Select(i => i.Head));
        Assert.Equal(["lamp", "rope", "sword"], Parse("take lamp, rope and sword").DirectObject!.Items.Select(i => i.Head));

        var all = Parse("take all except the rope and lamp").DirectObject!;
        Assert.True(all.All);
        Assert.Equal(["rope", "lamp"], all.Except.Select(i => i.Head));
        Assert.True(Parse("drop everything").DirectObject!.All);
    }

    [Fact]
    public void Splits_chained_commands()
    {
        var commands = _normaliser.Split("n, n, take lamp then light it. e; take rope and drop it");

        Assert.Equal(
            ["n", "n", "take lamp", "light it", "e", "take rope", "drop it"],
            commands.Select(c => string.Join(' ', c)));
    }

    [Fact]
    public void Pronouns_are_marked_for_the_resolver()
    {
        var item = Parse("light it").DirectObject!.Items.Single();
        Assert.Equal("it", item.Pronoun);
    }

    [Fact]
    public void About_takes_a_free_text_topic()
    {
        var frame = Parse("ask the miller about the old cave");

        Assert.Equal("miller", frame.DirectObject!.Items.Single().Head);
        Assert.Equal("old cave", frame.Topic);
    }

    [Fact]
    public void Build_takes_a_thing_and_a_direction()
    {
        var frame = Parse("build a stone wall east");

        Assert.Equal(Id.Parse("base:build"), frame.Verb);
        Assert.Equal(Direction.East, frame.Direction);
        var wall = frame.DirectObject!.Items.Single();
        Assert.Equal("wall", wall.Head);
        Assert.Equal(["stone"], wall.Adjectives);
    }

    [Fact]
    public void Unknown_words_that_matter_are_named_back()
    {
        Assert.Contains("\"flibbet\"", Fails("take the flibbet"), StringComparison.Ordinal);
        Assert.Contains("\"frobnicate\"", Fails("frobnicate the lamp"), StringComparison.Ordinal);
    }

    [Fact]
    public void Unknown_adjectives_are_ignored()
    {
        var lamp = Parse("take the shiny lamp").DirectObject!.Items.Single();
        Assert.Equal("lamp", lamp.Head);
        Assert.Empty(lamp.Adjectives);
    }

    [Fact]
    public void Missing_objects_get_a_friendly_question()
    {
        Assert.Equal("Take what?", Fails("take"));
        Assert.Equal("Which way do you want to dig?", Fails("dig"));
        Assert.Equal("I beg your pardon?", _parser.Parse([]).Error);
    }
}
