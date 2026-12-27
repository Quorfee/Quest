# Making your own Quest pack

A Quest pack is a folder of text files. It can be a whole story, or changes to one: new creatures,
recipes, people and places. There's nothing to compile and no code to write, and the game can check
a pack for you and say what's wrong with it.

This page builds a small story a file at a time, then changes the big island. Both packs are
finished in [`examples`](../examples): copy one and start changing it. [PACKS.md](PACKS.md) is the
reference for everything a pack can hold.

## What you need

- The game. The desktop app plays your pack; the command-line version (`quest`) also checks it.
- A text editor. The files are YAML (lists and `name: value` pairs, where the spaces at the start of
  a line matter) and Markdown (prose with a few lines of YAML on top).

Below, `quest` stands for the command-line version. From a copy of the source code, use
`dotnet run --project src/Quest.Cli --` in its place.

## 1. Say what it is: `pack.yaml`

Make a folder called `lighthouse` and put `pack.yaml` in it:

```yaml
id: lighthouse
name: The Lamp at Skerry Point
version: 1.0.0
depends:
  base: ">=1.0.0"
settings:
  title: The Lamp at Skerry Point
  region: lighthouse:point
  start: lane
  start-time: "day 1, 17:00"
  weather: base:drizzle
  intro: >
    The carter wouldn't take you past the last gate. Below you the sea is getting up, and out beyond
    the skerries a ship's bell is ringing, slow and lost.
```

- **`id`** is the pack's name to other packs: lower-case letters, digits and hyphens. Everything you
  define belongs to it, so your `lane` is really `lighthouse:lane` and can't clash with anyone
  else's. You only write it in full from another pack.
- **`depends`** lists the packs yours builds on. `base` has the verbs, the weather and everyday things.
  `">=1.0.0"` means that version or later, `"1.2"` means 1.2 or later but not 2, and `"*"` any.
- **`title`** makes the pack a story people can choose. Leave it out of a pack that's only for others to
  build on.

The [settings](#settings) are listed at the end.

## 2. Lay out the ground: `region.yaml`

A story happens either on a map you draw (a region) or on a generated island. Skerry Point is a
region: 64 blocks each way, a block being about a metre. X runs east, Y runs north, and a rectangle
is `"x0,y0 - x1,y1"`.

```yaml
regions:
  - id: point
    name: Skerry Point
    width: 64
    depth: 64
    start: 10,30
    roads:
      - { from: "2,30 - 46,30", width: 3 }
    buildings:
      - { at: "20,33 - 28,39", door: south }
      - { at: "44,33 - 50,39", walls: base:masonry, roof: base:masonry, door: south, height: 6 }
    hills:
      - { at: "30,6 - 58,24", height: 6, cave: "38,11 - 45,16", mouth: north }
```

You can also have one `river` (with a `bridge` and a `ford`), and `woods`.
[Brackenford](../packs/brackenford/region.yaml) has them all, and inner walls and a door with a lock.

The file can have any name, and you can split things between as many files as you like. What
matters is the word at the left-hand edge: `regions:`, `items:`, `npcs:` and so on.

## 3. Write the places

A place is prose laid over part of the map. Each is a Markdown file, wherever you like in the
pack; `places/cottage.md` is a good spot:

```markdown
---
content: place
kind: room
id: cottage
name: the keeper's cottage
bounds: 21,34 - 27,38
nouns: [cottage, house, kitchen]
tags: [fire]
items: [base:lamp, base:bread]
---
One low room, scrubbed clean, with a driftwood fire and a chart of the skerries pinned over the
mantel. Two cups are set out on the table.
```

- **`bounds`** is the part of the map it covers. For a building, that's the building's rectangle less
  its walls. Ground that no place covers is described by the game as open country.
- **`kind`** is `room`, `cave` or `tunnel`; leave it out for somewhere under the sky.
- **`tags`** say what the place is good for: `fire` (warmth and cooking), `bed`, `inn`, `shrine`, `wood`.
- **`items`** are what lies there. `base:lamp` is the base pack's lamp.

Don't write the exits. The game works them out from the ground, and they change if somebody digs
through a wall.

That's enough to play. **Check it:**

```sh
quest --check lighthouse
```

## 4. Make some things

```yaml
items:
  - id: oil-can
    name: can of whale oil
    nouns: [oil, can]
    adjectives: [whale, tin]
    description: A tin can stamped with the Trinity mark, heavy and slopping.
    weight: 4
    unique: true
  - id: brass-button
    like: base:old-coin
    name: brass button
    nouns: [button]
    description: A brass coat button with an anchor on it.
```

`nouns` and `adjectives` are the words a player might type for it. What a thing *does* comes from
[`behaviours`](#behaviours): `wearable`, `edible`, `container` and so on. `like:` starts from something
that exists and changes only what you say, which is the easiest way to get a working lamp, sword or
wolf. [How a variant's fields combine](PACKS.md#groups-and-variants) has the details.

## 5. Put people in it

People are built in layers: a species, a culture (how they talk and what they're called), an
occupation (what they do all day), and then themselves.

```yaml
cultures:
  - id: pointfolk
    name: Pointfolk
    greetings: ["You're a long way from anywhere.", "Shut the wind out."]

occupations:
  - id: keeper
    name: lighthouse keeper
    doing: [staring at the dark window, winding a clock that is already wound]

npcs:
  - id: morwenna
    name: Morwenna
    species: base:human
    culture: pointfolk
    occupation: keeper
    place: cottage
    pronoun: she
    epithet: grey-haired
    description: A straight-backed woman of seventy with lamp-black ground into her fingers.
    roles: [lamp-keeper]
    knowledge:
      - topic: light
        keywords: [light, lamp, oil, dark, help]
        says: "The oil boat never came. My brother's crowd used to hide a can or two in the cave, south of the Point."
        sets: heard-of-oil
```

`knowledge` is what they can be asked about. `sets` notes that the player has heard it, which quests
can wait for. The game adds the rest: a history, moods, needs, gossip, and what they think of you.

## 6. Give it a quest

A quest is a list of stages. The first is reached at once. After that, `next` lists the stages that can
follow, and the first whose conditions are met wins.

```yaml
quests:
  - id: lamp
    name: The Lamp at Skerry Point
    roles:
      keeper: { role: lamp-keeper, recast: [kin, anyone] }
    stages:
      - id: dark
        journal: "The lighthouse is dark, with a ship out in it."
        next: [asked, found]
      - id: asked
        when: [{ fact: heard-of-oil }]
        points: 5
        journal: "{keeper} needs oil for the lamp. There may be some in the cave south of the Point."
        next: [found]
      - id: found
        when: [{ has: oil-can }]
        points: 10
        journal: "You have the oil. Take it to {keeper}."
        next: [lit]
      - id: lit
        when: [{ gave: oil-can, gave-to: keeper }]
        points: 15
        ends: true
        text: "The whole window turns gold, and out beyond the skerries the bell stops ringing."
```

Quests name **roles**, not people. If Morwenna dies, `recast` passes her part to her kin, or to
anyone, and `{keeper}` becomes whoever that is. Two habits keep a story from getting stuck:

- Let stages be skipped. `dark` leads to `found` as well as `asked`, because a player may stumble on
  the oil before anyone mentions it.
- Give a stage that could stall a [`fallback`](PACKS.md#quests-stage-graphs-roles-fallbacks-and-the-journal),
  which drops a hint or moves events on after a while.

`examples/lighthouse` has a second ending for people who'd rather see the ship on the rocks.

## Changing another pack

The other example, `examples/wilder-isle`, is the Open Isle with more in it. It depends on `isle`, so it
has all of that pack's people and factions, and then does one of each of these.

**Add a creature made from an old one.** `+` adds to a list, and `+4` or `x1.8` changes a number:

```yaml
creatures:
  - id: old-tusker
    like: base:wild-boar
    name: old tusker
    +adjectives: [old, scarred]
    stats: { health: x1.8, strength: +4 }
    habitats: [forest]
    chance: 0.08
```

**Change something in place.** Name it in full, with `mode: extend` to add to it or `mode: override` to
replace it. This gives every innkeeper on the island something new to sell and to say:

```yaml
occupations:
  - id: base:innkeeper
    mode: extend
    sells: { honey-bread: 2 }
    knowledge:
      - topic: leaning-stone
        keywords: [stone, leaning]
        says: "The old stone? Nobody takes from it. Nobody who came back."
```

Your pack's own names stay yours wherever you write them, so `honey-bread` there is
`wilder-isle:honey-bread`.

**Put a place on the island.** Every seed makes a different island, so you give a rule instead of
bounds, and write the place as usual:

```yaml
islands:
  - id: base:island
    mode: extend
    set-pieces:
      - { place: leaning-stone, biomes: [moor, heath, hills], high: true, remote: 4 }
```

People in the nearest settlement will speak of it, after which the player can `go to the leaning stone`.
Its `items`, and any creature that lists it under `places`, are there waiting.

If two packs override the same thing and neither depends on the other, the game says so rather than
picking one.

## Checking it

```sh
quest --check lighthouse        # a folder, or the id of an installed pack
```

It reads the pack, starts the story, looks at every place and plays a few turns.

- **Errors** stop the pack working: a misspelt field, an item nobody has defined, a quest that waits for
  something that doesn't exist. Where a name is close to a real one it suggests it.
- **Warnings** are things that load but may not be what you meant: a place nobody can walk to, a stage
  nothing leads to, an item nobody can ever find, a story that never ends.

It can't tell you whether the story is any good. Play it, too:

- `quest --packs <folder> --story lighthouse` plays from a folder that holds your pack *and* `base`.
- `--script moves.txt` plays a list of commands from a file, which makes it quick to run through the
  whole story again after a change.
- `--debug` allows `/goto cottage`, `/undo` and `/dump`, so you can skip to the part you're working on.

## Playing it and passing it on

Put the pack's folder in your own packs folder, and it appears in the desktop app's Game menu and in
`quest --list`:

| | Your packs folder |
| --- | --- |
| Windows | `%LOCALAPPDATA%\Quest\packs` |
| Linux | `~/.local/share/Quest/packs` |

A new version of the game leaves that folder alone. To share a pack, zip its folder; whoever gets it
unzips it into theirs. Raise `version` when you change it, and be careful about renaming ids once
people have saved games. The Android and browser versions play only the packs that come with them.

A `README.md` in the pack is for people and is ignored by the game. Put your name in it, and say what
others may do with your words. Only use pictures and sounds that you have the right to share.

## Settings

These go under `settings:` in `pack.yaml`. A pack's settings win over those of the packs it depends on.

| Setting | What it does |
| --- | --- |
| `title` | The story's name. Having one makes the pack a story |
| `intro` | What the player reads first |
| `region` | The map to play on, in full: `lighthouse:point` |
| `island` | Play on a generated island instead: `base:island` |
| `start` | The place to begin in; otherwise the region's `start` or the island's biggest town |
| `start-time` | `"day 1, 08:00"` |
| `calendar`, `calendar-start` | Which calendar, and which day of its year day 1 is |
| `weather` | The weather to begin with, in full: `base:drizzle` |
| `purse` | Money to begin with: `"3 silver, 10 copper"` |
| `survival` | `peaceful`, `realistic` or `brutal`; the player can choose another |
| `combat` | `base:dice-roll` or `base:hit-parry-avoid` |
| `save-policy` | `base:on-demand`, `base:sleep` (only where there's a bed) or `base:shrine` |
| `sandbox` | `"true"` for a world with no story to finish |
| `max-score` | The most points; otherwise every stage's points added up |
| `ferry-fare` | What a ferry costs, in coppers |

## Behaviours

What a thing can do, under `behaviours:` on an item. Parameters go in the braces.

| Behaviour | Example |
| --- | --- |
| `edible`, `drinkable` | `edible: { hunger: -30 }`, `drinkable: { thirst: -40, uses: 3 }` |
| `container` | `container: { capacity: 10, openable: true }` |
| `lockable` | `lockable: { key: mill-key, locked: true }` |
| `light-source` | `light-source: { radius: 6 }` |
| `wearable`, `weapon`, `tool` | See [equipment](PACKS.md#equipment-armour-and-enchanting) and [crafting](PACKS.md#crafting-tools-tiers-workstations-and-yields) |
| `gatherable` | `gatherable: { tags: forest, count: 1, per-day: 2, seasons: summer autumn }` |
| `herb`, `book`, `remedy` | See [seeded knowledge](PACKS.md#seeded-knowledge-herbs-books-teachers-and-the-words-of-power) |

The base pack's [`items.yaml`](../packs/base/items.yaml) is the best place to see each one in use.
Packs can combine behaviours and give new words to the game's verbs, but can't add new kinds of
either: that would need code, which packs don't have yet.
