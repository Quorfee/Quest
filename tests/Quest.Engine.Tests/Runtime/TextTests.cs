using Quest.Engine.Runtime;

namespace Quest.Engine.Tests.Runtime;

public class TextTests
{
    [Theory]
    [InlineData("stick", "sticks")]
    [InlineData("box", "boxes")]
    [InlineData("torch", "torches")]
    [InlineData("berry", "berries")]
    [InlineData("key", "keys")]
    [InlineData("loaf of bread", "loafs of bread")]
    public void Plurals_follow_the_usual_rules(string one, string many) => Assert.Equal(many, Text.Plural(one));

    [Fact]
    public void Lists_read_as_english()
    {
        Assert.Equal("a", Text.List(["a"]));
        Assert.Equal("a and b", Text.List(["a", "b"]));
        Assert.Equal("a, b and c", Text.List(["a", "b", "c"]));
    }

    [Fact]
    public void Small_numbers_are_words()
    {
        Assert.Equal("one", Text.Number(1));
        Assert.Equal("twelve", Text.Number(12));
        Assert.Equal("13", Text.Number(13));
    }
}
