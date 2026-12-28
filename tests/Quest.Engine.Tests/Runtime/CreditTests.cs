using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class CreditTests
{
    [Fact]
    public void CreditsNameWhatTheGameIsBuiltOnWithoutTakingATurn()
    {
        var game = Sample.NewGame();
        game.Begin();
        var before = game.Turns;

        var text = game.Submit("credits").Text;

        Assert.Contains("Avalonia", text, StringComparison.Ordinal);
        Assert.Contains("SQLite", text, StringComparison.Ordinal);
        Assert.DoesNotContain("WITHOUT WARRANTY", text, StringComparison.Ordinal);
        Assert.Equal(before, game.Turns);
    }

    [Fact]
    public void CreditsInFullGiveEachLicence()
    {
        var game = Sample.NewGame();
        game.Begin();

        var text = game.Submit("credits in full").Text;

        Assert.Contains("WITHOUT WARRANTY OF ANY KIND", text, StringComparison.Ordinal);
        Assert.Contains("Apache License", text, StringComparison.Ordinal);
        Assert.Contains("SIL OPEN FONT LICENSE", text, StringComparison.Ordinal);
        Assert.Contains("GNU LIBRARY GENERAL PUBLIC LICENSE", text, StringComparison.Ordinal);
    }
}
