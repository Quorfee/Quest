using System.Globalization;

namespace Quest.Cli;

/// <summary>Command-line options. Parsing is hand-rolled: there are few, and no dependency is worth it.</summary>
internal sealed record CliOptions
{
    public string? PacksDirectory { get; init; }

    public string? Story { get; init; }

    public int Seed { get; init; } = 1;

    public bool Plain { get; init; }

    public int? Width { get; init; }

    public string? SaveDirectory { get; init; }

    public string? Script { get; init; }

    public bool ListStories { get; init; }

    public bool Debug { get; init; }

    public string? Survival { get; init; }

    public string? Combat { get; init; }

    public bool IslandMap { get; init; }

    public bool NoQuest { get; init; }

    public bool Help { get; init; }

    /// <summary>A pack to check for mistakes instead of playing: its folder, or the id of an installed one.</summary>
    public string? Check { get; init; }

    /// <summary>How MAP draws: box (box-drawing lines), ascii, or text (said in words). Null: box, or text with --plain.</summary>
    public string? Map { get; init; }

    /// <summary>No location pictures, even in a colour terminal.</summary>
    public bool NoPictures { get; init; }

    public string? AiEndpoint { get; init; }

    public string? AiModel { get; init; }

    public const string Usage = """
        quest [options]

          --story <id>       the story pack to play (default: the only story, else the bundled sandbox)
          --no-quest         play the story's world as a sandbox, without its main quest
          --packs <folder>   where packs are installed (default: next to the program, and your own packs folder)
          --seed <number>    world seed (default: 1)
          --saves <folder>   where saved games go
          --survival <name>  peaceful, realistic or brutal (default: the story's choice)
          --combat <name>    dice-roll or hit-parry-avoid (default: the story's choice)
          --plain            no colour or cursor tricks: best for screen readers and logs
          --no-pictures      no picture of each place (pictures need a colour terminal; PICTURES OFF in play)
          --map <style>      how MAP shows the map: box, ascii or text (default: box, or text with --plain)
          --width <columns>  wrap text at this width (default: the terminal's)
          --script <file>    play the commands in a file, echoing each, then stop
          --debug            allow slash commands such as /dump, /goto and /undo
          --ai <url>         optional AI dialogue: an OpenAI-compatible endpoint (key in QUEST_AI_KEY)
          --ai-model <name>  the model to ask (default: QUEST_AI_MODEL, else gpt-4o-mini)
          --island-map       print the story's island for the seed as a character map, then stop
          --list             list installed stories
          --check <pack>     check a pack you're writing, by folder or id, and say what's wrong with it
          --help             show this help
        """;

    public static CliOptions Parse(IReadOnlyList<string> args, out string? error)
    {
        error = null;
        var options = new CliOptions();
        for (var i = 0; i < args.Count; i++)
        {
            string Value()
            {
                if (i + 1 >= args.Count)
                {
                    throw new FormatException($"{args[i]} needs a value.");
                }

                return args[++i];
            }

            try
            {
                options = args[i] switch
                {
                    "--story" => options with { Story = Value() },
                    "--packs" => options with { PacksDirectory = Value() },
                    "--seed" => options with { Seed = int.Parse(Value(), CultureInfo.InvariantCulture) },
                    "--saves" => options with { SaveDirectory = Value() },
                    "--survival" => options with { Survival = Value() },
                    "--combat" => options with { Combat = Value() },
                    "--plain" => options with { Plain = true },
                    "--no-pictures" => options with { NoPictures = true },
                    "--map" => options with { Map = Value() is var style && style is "box" or "ascii" or "text" ? style : throw new FormatException("--map takes box, ascii or text.") },
                    "--width" => options with { Width = int.Parse(Value(), CultureInfo.InvariantCulture) },
                    "--script" => options with { Script = Value() },
                    "--debug" => options with { Debug = true },
                    "--no-quest" => options with { NoQuest = true },
                    "--island-map" => options with { IslandMap = true },
                    "--ai" => options with { AiEndpoint = Value() },
                    "--ai-model" => options with { AiModel = Value() },
                    "--check" => options with { Check = Value() },
                    "--list" => options with { ListStories = true },
                    "--help" or "-h" or "-?" => options with { Help = true },
                    _ => throw new FormatException($"Unknown option {args[i]}."),
                };
            }
            catch (FormatException e)
            {
                error = e.Message;
                return options with { Help = true };
            }
        }

        return options;
    }
}
