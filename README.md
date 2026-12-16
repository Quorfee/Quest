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

The design lives in [docs/PLAN.md](docs/PLAN.md).
