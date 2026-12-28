using Quest.Cli;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.World;

var options = CliOptions.Parse(args, out var error);
if (options.Help)
{
    if (error is not null)
    {
        Console.Error.WriteLine(error);
    }

    Console.WriteLine(CliOptions.Usage);
    return error is null ? 0 : 2;
}

var packsDirectory = options.PacksDirectory ?? Launcher.FindPacks();
if (packsDirectory is null || !Directory.Exists(packsDirectory))
{
    Console.Error.WriteLine("Can't find the packs folder. Use --packs to say where it is.");
    return 2;
}

var packs = InstalledPacks.Find(packsDirectory, options.PacksDirectory is null ? InstalledPacks.PlayersFolder : null);
if (options.Check is { } check)
{
    return PackCheck.Run(packs, check, Console.Out);
}

var stories = Launcher.Stories(packs);
if (options.ListStories)
{
    foreach (var (id, name) in stories)
    {
        Console.WriteLine($"{id}\t{name}");
    }

    return 0;
}

var story = options.Story ?? Launcher.DefaultStory(packs);
if (story is null)
{
    Console.Error.WriteLine($"Choose a story with --story: {string.Join(", ", stories.Select(s => s.Id))}.");
    return 2;
}

if (options.IslandMap)
{
    try
    {
        var content = PackLoader.Load(packs, story);
        var island = IslandPlan.Choose(content);
        var plan = new IslandPlan(island, options.Seed);
        Console.WriteLine($"{island.Name}, seed {options.Seed}");
        Console.WriteLine(IslandMap.Render(plan));
        Console.WriteLine(IslandMap.Key);
        Console.WriteLine();
        foreach (var settlement in plan.Settlements.OrderByDescending(s => s.Kind).ThenBy(s => s.Name, StringComparer.Ordinal))
        {
            Console.WriteLine(IslandGenerator.Describe(settlement));
        }

        return 0;
    }
    catch (PackLoadException e)
    {
        Console.Error.WriteLine(e.Message);
        return 1;
    }
}

GameSession game;
try
{
    game = GameSession.Start(new GameOptions
    {
        Packs = packs,
        Story = story,
        Seed = options.Seed,
        SaveDirectory = options.SaveDirectory ?? Launcher.DefaultSaves(story),
        Survival = options.Survival,
        Combat = options.Combat,
        NoMainQuest = options.NoQuest,
        AiDialogue = options.AiEndpoint is { } endpoint
            ? new AiDialogueSettings
            {
                Endpoint = endpoint,
                Model = options.AiModel ?? Environment.GetEnvironmentVariable("QUEST_AI_MODEL") ?? "gpt-4o-mini",
                ApiKey = Environment.GetEnvironmentVariable("QUEST_AI_KEY"),
            }
            : AiDialogueSettings.FromEnvironment(),
    });
}
catch (PackLoadException e)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
catch (ArgumentException e)
{
    Console.Error.WriteLine(e.Message);
    return 2;
}

game.DebugMode = options.Debug;
game.Feedback.Path = Path.Combine(options.SaveDirectory ?? Launcher.DataFolder, Feedback.FileName);

var plain = options.Plain || Console.IsOutputRedirected || Environment.GetEnvironmentVariable("NO_COLOR") is not null;
var mapStyle = options.Map ?? (options.Plain ? "text" : "box");
game.Pictures.Enabled = !options.NoPictures && !plain;
var renderer = new Renderer(Console.Out, plain, () => options.Width ?? Launcher.TerminalWidth(), mapStyle, () => game.Pictures.Enabled);
renderer.Write(game.Begin());

if (options.Script is { } script)
{
    foreach (var line in File.ReadLines(script))
    {
        renderer.Prompt();
        Console.WriteLine(line);
        var result = game.Submit(line);
        renderer.Write(result);
        if (result.Quit)
        {
            break;
        }
    }

    Console.WriteLine();
    return 0;
}

var editor = new LineEditor();
while (true)
{
    renderer.Prompt();
    var line = editor.ReadLine();
    if (line is null)
    {
        break;
    }

    var result = game.Submit(line);
    renderer.Write(result);
    if (result.Quit)
    {
        break;
    }
}

Console.WriteLine();
return 0;
