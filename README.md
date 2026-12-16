# Quest
Quest (aka VaxVox) is a time-travel experiment in gaming. It asks "what would happen if we mashed voxel, procedurally generated 100% manipulatable engines and AAA open world adventure games... with 1980s text only adventure games"?

## Building

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```sh
dotnet build Quest.slnx
dotnet test --solution Quest.slnx
```

| Project | What it is |
| --- | --- |
| `src/Quest.Engine` | The UI-free engine library: world simulation, parser, describer, Quest pack loading |
| `src/Quest.Cli` | The command-line front end, 1980s style |
| `src/Quest.Desktop` | The Avalonia desktop front end |
| `tests/Quest.Engine.Tests` | xUnit tests, including transcript tests that play scripted commands |
| `tests/Quest.Cli.Tests` | Tests for the command-line front end |
| `packs/base` | The base pack every story builds on: stats, materials, items, verbs, weather |
| `packs/brackenford` | The sample story: a village where the road crosses a river |

## Playing

```sh
dotnet run --project src/Quest.Cli
```

That plays the only installed story, Brackenford. `--help` lists the options: `--plain` turns off
colour for screen readers and logs, `--seed` picks another world, and `--script file.txt` plays a
list of commands. Type HELP in the game for the verbs.

## Transcript tests

Each file in `tests/Quest.Engine.Tests/Transcripts` is a whole session: a header naming the story
and seed, then every command and the game's reply. The tests replay the commands and expect the same
words back, so any change to what the game says shows up as a failing test with a `.actual` file
beside the transcript. When a change is deliberate, accept it and review the diff:

```sh
QUEST_ACCEPT_TRANSCRIPTS=1 dotnet test --solution Quest.slnx
git diff tests/Quest.Engine.Tests/Transcripts
```

To add a transcript, write the header and the `> command` lines, then run with
`QUEST_ACCEPT_TRANSCRIPTS=1` to fill in the replies.

The design lives in [docs/PLAN.md](docs/PLAN.md).
