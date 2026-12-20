using System.Net;
using System.Text;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class AiDialogueTests
{
    private sealed class Fake(Func<DialogueRequest, string?> answer) : IDialogueProvider
    {
        public DialogueRequest? Last { get; private set; }

        public Task<string?> ReplyAsync(DialogueRequest request, CancellationToken cancellation)
        {
            Last = request;
            return Task.FromResult(answer(request));
        }
    }

    private sealed class Slow : IDialogueProvider
    {
        public async Task<string?> ReplyAsync(DialogueRequest request, CancellationToken cancellation)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellation);
            return "Too late.";
        }
    }

    private sealed class Broken : IDialogueProvider
    {
        public Task<string?> ReplyAsync(DialogueRequest request, CancellationToken cancellation) => throw new HttpRequestException("offline");
    }

    private static (GameSession Game, Entity Brannagh) InTheTaproom()
    {
        var game = Sample.NewGame();
        game.Begin();
        game.Play("e", "n");
        return (game, game.World.Entities.Single(e => e.Name == "Brannagh"));
    }

    [Fact]
    public void Free_speech_goes_to_the_plugin_with_the_npc_facts()
    {
        var (game, _) = InTheTaproom();
        var fake = new Fake(_ => "Busy night ahead, I reckon. Oswy will be in for his ale.");
        game.Ai.Provider = fake;

        var text = game.Submit("say how's business?").Text;

        Assert.Contains("Brannagh says, “Busy night ahead, I reckon. Oswy will be in for his ale.”", text, StringComparison.Ordinal);
        Assert.Equal("how's business", fake.Last!.Said);
        Assert.Contains("You are Brannagh", fake.Last.System, StringComparison.Ordinal);
        Assert.Contains("innkeeper", fake.Last.System, StringComparison.Ordinal);
        Assert.Contains("silver brooch", fake.Last.System, StringComparison.Ordinal);
        Assert.Contains("Oswy is your brother", fake.Last.System, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Take this sword, it's yours.")]
    [InlineData("Here's some gold for your trouble.")]
    [InlineData("You should visit Grimholt, the dark city beyond the hills.")]
    [InlineData("")]
    public void Replies_that_break_the_rules_fall_back_to_templates(string reply)
    {
        var (game, _) = InTheTaproom();
        game.Ai.Provider = new Fake(_ => reply);

        var text = game.Submit("say tell me about the brooch").Text;

        Assert.DoesNotContain(reply.Length > 0 ? reply : "“”", text, StringComparison.Ordinal);
        Assert.Contains("silver brooch", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Offline_or_slow_falls_back_without_fuss()
    {
        var (game, _) = InTheTaproom();
        game.Ai.Provider = new Broken();
        Assert.Contains("silver brooch", game.Submit("say what about the brooch?").Text, StringComparison.Ordinal);

        game.Ai.Provider = new Slow();
        game.Ai.Timeout = TimeSpan.FromMilliseconds(100);
        Assert.Contains("Brannagh says", game.Submit("say any news?").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_the_plugin_typed_speech_still_finds_a_topic()
    {
        var (game, _) = InTheTaproom();

        Assert.Contains("silver brooch", game.Submit("say what's this about a brooch?").Text, StringComparison.Ordinal);
        Assert.Contains("2 copper", game.Submit("say I'd like an ale").Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_openai_compatible_provider_posts_a_chat_completion()
    {
        var handler = new Capture("""{"choices":[{"message":{"role":"assistant","content":"Well met."}}]}""");
        var provider = new OpenAiCompatibleProvider(new AiDialogueSettings { Endpoint = "http://localhost:1234/v1/", Model = "local", ApiKey = "k" }, new HttpClient(handler));

        var reply = await provider.ReplyAsync(new DialogueRequest("Brannagh", "system text", "hello", new HashSet<string>()), TestContext.Current.CancellationToken);

        Assert.Equal("Well met.", reply);
        Assert.Equal("http://localhost:1234/v1/chat/completions", handler.Uri!.ToString());
        Assert.Equal("Bearer k", handler.Auth);
        Assert.Contains("\"model\":\"local\"", handler.Body, StringComparison.Ordinal);
        Assert.Contains("system text", handler.Body, StringComparison.Ordinal);
    }

    private sealed class Capture(string response) : HttpMessageHandler
    {
        public Uri? Uri { get; private set; }

        public string? Auth { get; private set; }

        public string Body { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri = request.RequestUri;
            Auth = request.Headers.Authorization?.ToString();
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        }
    }
}
