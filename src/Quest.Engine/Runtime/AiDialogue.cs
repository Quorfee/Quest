using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Quest.Engine.State;

namespace Quest.Engine.Runtime;

/// <summary>Where the optional AI dialogue plug-in talks to: any OpenAI-compatible chat endpoint, hosted or local.</summary>
public sealed record AiDialogueSettings
{
    /// <summary>The API's base address, such as https://api.example.com/v1 or http://localhost:11434/v1.</summary>
    public required string Endpoint { get; init; }

    public required string Model { get; init; }

    /// <summary>The key, if the endpoint needs one. Bring your own; it is never saved in a game.</summary>
    public string? ApiKey { get; init; }

    /// <summary>How long to wait before falling back to the templates.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>Settings from QUEST_AI_ENDPOINT, QUEST_AI_MODEL and QUEST_AI_KEY, or null when no endpoint is set.</summary>
    public static AiDialogueSettings? FromEnvironment() =>
        Environment.GetEnvironmentVariable("QUEST_AI_ENDPOINT") is { Length: > 0 } endpoint
            ? new AiDialogueSettings
            {
                Endpoint = endpoint,
                Model = Environment.GetEnvironmentVariable("QUEST_AI_MODEL") is { Length: > 0 } model ? model : "gpt-4o-mini",
                ApiKey = Environment.GetEnvironmentVariable("QUEST_AI_KEY"),
            }
            : null;
}

/// <summary>What an NPC knows and is like, handed to a dialogue provider with what the player said.</summary>
public sealed record DialogueRequest(string Npc, string System, string Said, IReadOnlySet<string> AllowedNames);

/// <summary>
/// A source of free-text NPC replies. The engine asks it and checks the answer; anything slow,
/// failing or against the rules falls back to the templates without the player noticing.
/// </summary>
public interface IDialogueProvider
{
    /// <summary>A line of speech, or null if there is none to give.</summary>
    Task<string?> ReplyAsync(DialogueRequest request, CancellationToken cancellation);
}

/// <summary>The OpenAI-compatible chat completions API, which many hosted services and local model runners speak.</summary>
public sealed class OpenAiCompatibleProvider(AiDialogueSettings settings, HttpClient? http = null) : IDialogueProvider
{
    private readonly HttpClient _http = http ?? new HttpClient();

    public AiDialogueSettings Settings { get; } = settings;

    public async Task<string?> ReplyAsync(DialogueRequest request, CancellationToken cancellation)
    {
        var body = JsonSerializer.Serialize(new
        {
            model = Settings.Model,
            max_tokens = 160,
            temperature = 0.8,
            messages = new object[]
            {
                new { role = "system", content = request.System },
                new { role = "user", content = request.Said },
            },
        });
        using var message = new HttpRequestMessage(HttpMethod.Post, Settings.Endpoint.TrimEnd('/') + "/chat/completions")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        if (!string.IsNullOrEmpty(Settings.ApiKey))
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Settings.ApiKey);
        }

        using var response = await _http.SendAsync(message, cancellation).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false), cancellationToken: cancellation).ConfigureAwait(false);
        return json.RootElement.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0
            && choices[0].TryGetProperty("message", out var reply) && reply.TryGetProperty("content", out var content)
            ? content.GetString()
            : null;
    }
}

/// <summary>
/// The optional AI dialogue plug-in (#58): builds an NPC's context from their facts, memories,
/// leanings and voice, asks the provider, and checks the answer. The AI can only speak: it cannot
/// change the world, hand out anything or invent people and places, and if it tries (or is
/// offline, or slow) the templates answer instead.
/// </summary>
public sealed partial class AiDialogue(GameSession game)
{
    /// <summary>The provider in use, or null for templates only. Front ends set it from the player's settings.</summary>
    public IDialogueProvider? Provider { get; set; }

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(8);

    /// <summary>The most a reply may run to.</summary>
    public const int MaxLength = 400;

    /// <summary>Everything the NPC may draw on, as instructions for the model.</summary>
    public DialogueRequest Request(Entity npc, string said)
    {
        var people = game.People;
        var lines = new List<string>
        {
            $"You are {npc.Name}, a character in a text adventure. Stay in character and answer the traveller in one to three short sentences of plain speech, with no stage directions or quotation marks.",
            "Use only the facts below. Never invent people, places, events or items. Never promise, give, sell or take anything, and never agree to do anything: say you'd have to think on it.",
            $"You are the {npc.Property(PeopleService.TitleProp) ?? "local"}" + (people.AgeOf(npc) is { } age ? $", aged {age.ToString(CultureInfo.InvariantCulture)}" : string.Empty)
                + (people.CultureOf(npc) is { } culture ? $", one of the {culture.Name}" : string.Empty) + ".",
            $"Your nature: {string.Join(", ", people.Leanings(npc))}.",
        };
        if (npc.Property(PeopleService.HistoryProp) is { } history)
        {
            lines.Add($"Your past: {history}");
        }

        if (npc.Property(Props.Doing) is { } doing)
        {
            lines.Add($"Right now you are {doing}. It is {game.Clock.Now.Hour.ToString("00", CultureInfo.InvariantCulture)}:00 and the weather is {game.Weather.Current.Name}.");
        }

        var regard = people.RegardFor(npc, game.Player);
        lines.Add($"How you feel about the traveller: {(regard >= 30 ? "fond" : regard <= -20 ? "hostile and wary" : regard < 0 ? "cool" : "neutral")}. You have met them {game.Gossip.Meetings(npc).ToString(CultureInfo.InvariantCulture)} times before.");
        foreach (var (other, bond) in people.BondsOf(npc).Take(5))
        {
            lines.Add($"{other.Name} is your {people.CallsThem(npc, other)?["my ".Length..] ?? bond}.");
        }

        var known = game.Conversation.KnowledgeOf(npc).Where(k => k.Topic is not "news").Take(20).Select(k => k.Says);
        lines.Add("What you know: " + string.Join(" ", known));
        foreach (var rumour in game.Gossip.Known(npc).Take(4))
        {
            lines.Add($"News you've heard: {game.Gossip.Tell(rumour)}");
        }

        return new DialogueRequest(npc.Name, string.Join("\n", lines), said, AllowedNames(npc, string.Join(' ', lines)));
    }

    /// <summary>
    /// A reply from the plug-in for free text said to an NPC, or null to fall back to templates:
    /// when there is no provider, it fails or is slow, or what it says breaks the rules.
    /// </summary>
    public string? Reply(Entity npc, string said)
    {
        if (Provider is not { } provider)
        {
            return null;
        }

        var request = Request(npc, said);
        try
        {
            using var cancel = new CancellationTokenSource(Timeout);
            var task = provider.ReplyAsync(request, cancel.Token);
            if (!task.Wait(Timeout))
            {
                return null;
            }

            return Check(task.Result, request);
        }
        catch (AggregateException)
        {
            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    /// <summary>The reply if it keeps to the rules, else null: short, speech only, no promises, no strangers.</summary>
    public static string? Check(string? reply, DialogueRequest request)
    {
        if (string.IsNullOrWhiteSpace(reply))
        {
            return null;
        }

        var text = reply.Trim().Trim('"', '“', '”').Trim();
        if (text.Length > MaxLength || text.Contains('\n', StringComparison.Ordinal) || Promise().IsMatch(text))
        {
            return null;
        }

        // Every name it uses must be one it was given: no invented people or places.
        foreach (Match word in Capitalised().Matches(text))
        {
            var name = word.Value;
            var sentenceStart = word.Index == 0 || ".!?".Contains(text[..word.Index].TrimEnd().LastOrDefault(), StringComparison.Ordinal);
            if (!sentenceStart && !request.AllowedNames.Contains(name) && !CommonWords.Contains(name))
            {
                return null;
            }
        }

        return text;
    }

    private HashSet<string> AllowedNames(Entity npc, string context)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in Capitalised().Matches(context))
        {
            names.Add(match.Value);
        }

        names.UnionWith(game.World.Entities.Where(e => e.Kind is EntityKind.Npc && e.Flag(Props.Proper)).Select(e => e.Name));
        names.UnionWith(game.Places.Places.SelectMany(p => p.Name.Split(' ')).Where(w => w.Length > 0 && char.IsUpper(w[0])));
        names.Add(npc.Name);
        return names;
    }

    private static readonly HashSet<string> CommonWords = new(StringComparer.Ordinal) { "I", "I'm", "I'd", "I'll", "I've", "God", "Gods", "Mind", "Aye", "Nay" };

    [GeneratedRegex(@"\b[A-Z][a-z']+\b")]
    private static partial Regex Capitalised();

    [GeneratedRegex(@"\b(I'll give you|here'?s (some|a|your)|take this|I give you|have this|for free|free of charge|I'll pay|you can have)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Promise();
}
