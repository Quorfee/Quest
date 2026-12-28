# Quest
Quest (aka VaxVox) is a time-travel experiment in gaming. It asks "what would happen if we mashed voxel, procedurally generated 100% manipulatable engines and AAA open world adventure games... with 1980s text only adventure games"?

## Download the latest beta

Every merge to `main` that passes its tests is published on the
[latest release](https://github.com/Quorfee/Quest/releases/latest) page:

- [Android](https://github.com/Quorfee/Quest/releases/latest/download/Quest-android.apk): open the
  APK on your phone and allow the install.
- [Windows](https://github.com/Quorfee/Quest/releases/latest/download/Quest-win-x64.zip): unzip it
  and run `Quest.exe`. Windows may warn that it's from an unknown publisher.
- [Linux](https://github.com/Quorfee/Quest/releases/latest/download/Quest-linux-x64.zip): unzip it
  and run `./Quest`.
- Command line, for [Windows](https://github.com/Quorfee/Quest/releases/latest/download/Quest-cli-win-x64.zip)
  or [Linux](https://github.com/Quorfee/Quest/releases/latest/download/Quest-cli-linux-x64.zip): the
  1980s-style version, which also checks packs you write.
- Web: `Quest-web.zip` holds the browser version, ready to put on any web host.

The Android builds update in place when the repository has an `ANDROID_BETA_KEYSTORE` secret: a
base64 keystore whose alias and passwords are `quest-beta`. Without it each build is signed with a
new key, and the old one has to be uninstalled first.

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
| `src/Quest.App` | What the graphical front ends share: the game view model and the touch layout |
| `src/Quest.Desktop` | The Avalonia desktop front end |
| `src/Quest.Android` | The Android app (needs `dotnet workload install android` and an Android SDK; not in the solution) |
| `src/Quest.Web` | The browser version (needs `dotnet workload install wasm-tools`; not in the solution) |
| `tests/Quest.Engine.Tests` | xUnit tests, including transcript tests that play scripted commands |
| `tests/Quest.Cli.Tests` | Tests for the command-line front end |
| `tests/Quest.App.Tests` | Tests for the shared front-end model: chips, topic tiles, suspend and resume |
| `examples` | Two example packs for people writing their own |
| `packs/base` | The base pack every story builds on: stats, materials, items, verbs, weather |
| `packs/brackenford` | The sample story: a village where the road crosses a river |
| `packs/isle` | The Open Isle: a whole generated island to wander, with no story |
| `packs/oath` | Quest 1, The Broken Oath: accused of treason on the Open Isle, ten days to clear your name |

## Playing

```sh
dotnet run --project src/Quest.Cli
```

That plays the bundled sandbox, The Open Isle. `--story oath` plays Quest 1's main story, The
Broken Oath, and `--story brackenford` the small sample; `--list` shows them all. `--help` lists the options: `--plain` turns off
colour for screen readers and logs, `--seed` picks another world, and `--script file.txt` plays a
list of commands. Type HELP in the game for the verbs.

MAP draws the places around you, and MAP ISLAND the island as far as you've explored it. The
command line draws it in box-drawing characters; `--map ascii` uses plain ASCII and `--map text`
says it in words (the default with `--plain`). The desktop and phone apps have a Map button
(Ctrl+M on the desktop) that keeps a drawn map beside the story.

Each place has a picture, painted from what's there at that time of day, in that weather and
season, or the pack's own picture where it has one (see [docs/PACKS.md](docs/PACKS.md)). PICTURES
OFF turns them off; `--no-pictures` does too on the command line, which only draws them in a colour
terminal.

The apps also have an optional 3D view (the 3D button) of the same block world from your own eyes.
It faces the way you last went; drag it, or use the arrows, to look around.

The apps play sound too: wind, rain, rivers, the sea, birdsong, a crackling fire and voices in the
inn, and doors, footsteps and coins as you play. The Sound button sets the volume for each. All of
it is made by the game, so there are no recordings to ship, but a pack can add its own (see
[docs/PACKS.md](docs/PACKS.md)).

The apps' Game button starts any installed story, from the beginning or from a saved game, and
opens the one you last played next time. A world number gives the same island again; leave it empty
for a new one. *Save this game to a file* and *Open a game from a file* carry a game between devices.
Closing the app keeps your place; QUIT gives the game up.

The Aa button has the reading options, which are kept between runs:

- **Colours**: cream or espresso to match your device, either one always, or plain black and white.
- **Story font**: Literata for the look of a book, Atkinson Hyperlegible for low vision, or Lexend,
  which some readers with dyslexia find easier. All three come with the game, under the SIL Open
  Font License (in `src/Quest.App/Assets/Fonts`), as does Cinzel for the headings.
- **Text size** (Ctrl with + or - on the desktop), **more space between lines** and **reduce
  motion**. Reduce motion follows the device until you choose, and so does text size on Android.

With a screen reader (Narrator or NVDA on Windows, TalkBack on Android) each reply is spoken as it
arrives, places are headings you can jump between, and the picture and the map are described in
words. Escape goes back to the input line from anywhere on the desktop. On the command line use
`--plain`.

`dotnet run --project src/Quest.Desktop` opens the desktop window. Add `-- --touch` to try the phone
layout (chips, topic tiles, text size) in a phone-sized window, and resize it to try other screens.
To build the Android app:

```sh
dotnet workload install android
dotnet build src/Quest.Android -c Release -p:AndroidSdkDirectory=<your Android SDK>
```

The browser version is the same game compiled to WebAssembly:

```sh
dotnet workload install wasm-tools
dotnet publish src/Quest.Web -c Release -o out     # then serve out/wwwroot with any web server
```

It keeps your game and settings in the browser's own storage a moment after each turn, so clearing
the site's data clears them: save to a file from the Game menu to be sure of a game. Replies are
spoken by screen readers, but the rest of the page is a drawing that they can't explore, so the
desktop or command-line version suits them better.

### Telling us what you think

Type `feedback` and whatever is on your mind at any point (`feedback the wolves are too fierce`), or use
the notes box under the apps' Game button. The game takes no time over it: it writes your words, the
last ten turns and the state of the world to `quest-feedback.txt` on your own device. Nothing is ever
sent anywhere; share the file only if you want to.

## Writing your own stories

Everything in the game's stories is in plain text files called Quest packs, and anyone can write one.
[docs/MODDING.md](docs/MODDING.md) builds a small story step by step and
[docs/PACKS.md](docs/PACKS.md) is the full reference. `quest --check my-pack` says what's wrong with a
pack, and [`examples`](examples) has two to copy: a short story on its own map, and a pack that
changes the Open Isle.

## Releasing

[docs/RELEASING.md](docs/RELEASING.md) covers putting the game on itch.io, Steam and Google Play. The
words and settings for each shop page are in [`release/store`](release/store).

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
