using Quest.Engine.Core;

namespace Quest.Engine.Tests.Core;

public class IdTests
{
    [Fact]
    public void Parse_splits_namespace_and_name()
    {
        var id = Id.Parse("base:iron-axe");

        Assert.Equal("base", id.Namespace);
        Assert.Equal("iron-axe", id.Name);
        Assert.Equal("base:iron-axe", id.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("iron-axe")]
    [InlineData(":axe")]
    [InlineData("base:")]
    [InlineData("a:b:c")]
    [InlineData("Base:axe")]
    [InlineData("base:iron axe")]
    public void TryParse_rejects_malformed_ids(string text) => Assert.False(Id.TryParse(text, out _));

    [Fact]
    public void Qualify_puts_bare_names_in_the_default_namespace()
    {
        Assert.Equal(Id.Parse("village:miller"), Id.Qualify("miller", "village"));
        Assert.Equal(Id.Parse("base:lamp"), Id.Qualify("base:lamp", "village"));
    }

    [Fact]
    public void Ids_are_values_and_order_by_namespace_then_name()
    {
        Assert.Equal(Id.Parse("a:b"), Id.Of("a", "b"));
        Assert.True(Id.Parse("a:z") < Id.Parse("b:a"));
        Assert.True(Id.Parse("a:a") < Id.Parse("a:b"));
    }
}
