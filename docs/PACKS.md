# Writing Quest packs

A Quest pack is a folder of YAML and Markdown files with a `pack.yaml` manifest. This page grows as
the engine does; for the design behind it see [PLAN.md](PLAN.md). New to packs? Start with
[Making your own Quest pack](MODDING.md), which builds one step by step. `quest --check <pack>` checks
one for mistakes.

## Adding, extending and overriding

Bare ids belong to the pack that writes them (`lamp` in pack `base` is `base:lamp`). To change
another pack's definition, name it in full and give a mode:

```yaml
items:
  - id: base:lamp
    mode: extend      # merge these fields into it (or 'override' to replace it)
    weight: 1
```

Bare names inside it are still your own pack's: `sells: { honey: 2 }` added to `base:innkeeper` by pack
`wilder-isle` is `wilder-isle:honey`.

## Groups and variants

A definition can start from another of the same kind with `like:`, and `abstract: true` makes a
group that is never spawned, placed or made directly.

```yaml
creatures:
  - id: bear
    abstract: true
    nouns: [bear]
    stats: { strength: 16, stamina: 14 }
  - id: brown-bear
    like: bear
    name: brown bear
    +adjectives: [brown]
    stats: { strength: +2 }
  - id: grizzly-bear
    like: bear
    name: grizzly bear
    stats: { strength: +4, health: x1.2 }
    vary: { strength: 2 }      # each grizzly differs by up to 2 either way
```

How a variant's fields combine with its parent's:

| You write | What happens |
| --- | --- |
| a map (`stats`, `behaviours`, a behaviour's parameters) | merged key by key |
| `key: ~` | removes what the parent had, e.g. `behaviours: { edible: ~ }` |
| a list or a plain value | replaces the parent's |
| `+nouns: [loaf]` | adds to the parent's list |
| `-habitat: [moor]` | takes things out of the parent's list |
| `+2`, `+-2`, `x1.2` where the parent has a number | adds, takes away, scales |
| `=+2` | sets the value outright, even where it looks relative |

- Chains can go several levels deep (bear, brown bear, cave bear). Loops and missing parents are load errors.
- A bare `like:` names something in your own pack; use `like: base:bear` for another pack's. What a
  variant inherits still means the other pack's things (its loot, its den), and so takes its full
  name to remove: `-loot: [base:bones]`.
- Variants are worked out after every pack has loaded, so a pack that extends `base:bear` changes every bear.
- Places, NPCs, loot and recipe products must name a concrete variant. A recipe ingredient may name a
  group: `needs: { axe: 1 }` takes any axe.

## Item stats, condition and effects

Items can carry stats from the `item` group (`durability`, `sharpness`, `hardness`, `insulation`, or
your own). Durability wears down with use; an item's condition is its durability now against new,
and shows in its name ("a battered knife"), when examined, and in how well it works. At zero it breaks.

```yaml
items:
  - id: knife
    stats: { durability: 200, sharpness: 30, hardness: 20 }
    vary: { durability: 20 }                       # each knife made differs a little
    effects:
      damage: { min: 1, max: 4, stat: sharpness, attribute: strength }   # add 'mode: multiply' to scale
    behaviours:
      repairable: { needs: stone, restores: 80 }   # 'repair knife' uses up a stone
  - id: crown-of-the-north
    unique: true                                   # exists once; recipes can't make it
```

## Doors, locks and keys

A building's front doorway can have a door hung in it. Closed doors block movement and sight; walking
through an unlocked one opens it. Locked doors and containers need a key that fits, though from
inside a building you can bolt or unbolt its door without one. An owner carries their key and locks
up at dusk, never while you're in the doorway's places.

```yaml
regions:
  - id: vale
    buildings:
      - { at: "56,44 - 64,50", door: south, fitted: { item: base:door, state: open, key: mill-key, owner: oswy } }
items:
  - id: mill-key
    like: base:key                 # any key answers to "key"
    name: iron key
  - id: strongbox
    like: base:chest
    name: iron-bound strongbox
    behaviours:
      lockable: { key: mill-key, locked: true, owner: oswy }
```

## Crafting: tools, tiers, workstations and yields

```yaml
items:
  - id: stone-axe
    like: axe
    behaviours:
      tool: { kinds: axe, tier: 1 }            # 1 stone or flint, 2 bronze or iron, 3 steel
  - id: forge
    portable: false
    behaviours:
      workstation: { kinds: forge fire }       # what recipes' 'station' can name
  - id: stick
    behaviours:
      gatherable: { near: leaves, per-day: 9, total: 18, regrow-days: 14 }   # a wood runs out, then regrows
materials:
  - { id: iron-ore, tool: pick, tool-tier: 2 }  # needs an iron pick or better
recipes:
  - id: iron-knife
    makes: knife
    needs: { iron-bar: 1, stick: 1 }
    station: anvil        # an item here or carried, a place tag (tags: [anvil]) or a recognised feature
    tool: hammer
    tool-tier: 2
    min-skill: 10
    hidden: true          # unknown until the player has the fact below (a teacher's knowledge 'sets' it)
    learned-by: knows-smithing
  - { id: stone-axe, makes: stone-axe, needs: { stick: 1, stone: 1, rope: 1 }, inherit: true, weight-factor: 0.4 }
```

Every made item's stats reflect the crafter's skill above the recipe's minimum (0.8 for a beginner up
to 1.2 for a master). With `inherit: true` the product also weighs what its parts did (times
`weight-factor`) and worn parts make a weaker product. `recipes` lists what the player knows.

## Skills, trees and perks

Skills grow by use, as before: each use adds experience, faster with higher governing stats, and stops at a cap the same stats set (40 + 3 per point, so an average 10 caps at 70). Each skill names the `tree` it belongs to, which is how SKILLS groups them (the base pack has warrior, thief, mage, crafter, wilds and social), and may list `perks`:

```yaml
skills:
  - id: sneaking
    name: sneaking
    tree: thief
    governing-stats: [agility, focus]
    perks:
      - { id: soft-step, name: soft step, level: 5, description: You move more quietly., bonuses: { sneak: 2 } }
      - { id: shadow, name: shadow, level: 15, requires: [soft-step], needs: { agility: 12 }, bonuses: { sneak-dark: 3 } }
```

- `level` is the level in this skill that opens the perk; `requires` lists perks (from any skill) that must be held first; `needs` sets lowest attribute values.
- `stats` change for good when the perk is taken, as ledger entries.
- `bonuses` are named numbers the engine's systems add up across every perk held. The base engine reads `melee-hit`, `melee-damage` (a fraction), `unarmed-damage`, `evasion`, `trade-price` (a fraction off) and `gather-yield`; later systems add their own (sneaking, lockpicking, armour, spells), each listed in its section below. A bonus nobody reads does nothing, so packs can add their own for future handlers.

The player earns one perk to choose for every five levels gained in any skill, and is told when one is waiting. PERKS lists those within reach and those coming next; LEARN SOFT STEP takes one (and UNDO gives it back). Everyone else simply has the perks their levels reach, so a seasoned poacher sneaks like one without anyone choosing for them.

## Equipment, armour and enchanting

Wearables name a `slot`, and only one thing fits each: `head`, `neck`, `shoulders`, `body`, `hands`, `finger`, `legs`, `feet` and `off-hand` (shields). WIELD takes a weapon in hand, putting away whatever was held, and SHEATHE puts it away. A weapon with `hands: 2` (a spear) can't be wielded with a shield on. Fighting without naming a weapon uses the one in hand, or else the best weapon you carry. EQUIPMENT lists what you wear and wield and how well protected you are.

- **Armour** is the `armour` item stat: how much of a blow a piece turns, out of 100. Worn pieces add up, scaled by condition (a battered helm turns less), to at most 80%. A creature's own `armour` stat is its hide or shell. The `armour` skill grows as you take blows in armour and adds a little; the `armour` perk bonus adds a fraction more. Each blow wears one struck piece, and a piece can break.
- **What worn things give.** A wearable's other numeric parameters (a cloak's `warmth: 15`) and an enchantment's wearer stats are ledger modifiers on the wearer with the item as their source. They last while the thing is worn or wielded and go when it is taken off, dropped, put away, given or sold. The ledger's snapshots keep them separate, so they can always be removed.
- **Mending.** `repairable` can name a `skill` (`skill: smithing` for metal); otherwise mending practises crafting. The `repair` perk bonus restores a fraction more.
- **Enchanting** binds an essence into a made thing: ENCHANT THE KNIFE WITH THE GARNET. An item with the `essence` behaviour can give two things. `stat` and `amount` strengthen a property the thing already has: magic never makes one from nothing, so a garnet can't sharpen a club. `wearer` and `wearer-amount` give whoever wears or wields the thing a stat. The essence gives up its virtue and crumbles, and the thing takes the essence's `word` ("keen"). Each thing holds one enchantment. The enchanting skill and the `enchant-power` perk bonus make enchantments stronger.

```yaml
- { id: garnet, name: garnet, behaviours: { essence: { stat: sharpness, amount: 10, word: keen } } }
- { id: moonstone, name: moonstone, behaviours: { essence: { wearer: agility, wearer-amount: 1, word: fleet } } }
```

## Combat rules, tempers and mercy

A story picks its combat rules with the `combat` setting, and a player can choose others at the start (`--combat hit-parry-avoid` in the CLI, `GameOptions.Combat` for front ends; the choice is kept in the save).

- `base:dice-roll` (the default): a d20 plus Strength and close combat against 10 plus the defender's Agility and evasion; a hit rolls the weapon's damage.
- `base:hit-parry-avoid`: the same dice, plus a choice each turn. PARRY turns the next blow with a weapon or shield (melee, Strength, a shield's +3 and the `parry` perk bonus against the attack roll). AVOID leaps clear (evasion, Agility, +4). HIT presses the attack. Foes choose too: armed people sometimes parry, and quick creatures sometimes dart aside. With the `riposte` perk bonus, a parried blow gives a free strike back.

Weapon style meets armour: blunt blows come through armour best (it turns only 60% as much), points find the gaps (80%), and edges meet it full on. A creature's `attack-style` (slash, thrust or blunt) says which its attack is.

Creatures fight by `temper`:

| temper | does |
| --- | --- |
| `timid` | runs as soon as it is attacked (rabbits, deer) |
| `wary` | fights back if attacked, runs below 30% health (the default for creatures that aren't hostile) |
| `fierce` | attacks, runs below 15% health (the default for hostile creatures) |
| `relentless` | never runs (a wolf cornered in its den, the undead) |

`flees-at: 0.5` overrides the share of health. A fleeing creature runs to a neighbouring place and stops fighting. `pack: true` means attacking one turns the rest of its kind in the place on you.

People don't run: below a fifth of their health they yield, unless they lean `relentless`. SPARE lets them go, which those who see it remember well (news of mercy). Striking someone who has yielded is cruelty, and that news travels badly. FLEE breaks away through a way out (Agility and evasion against the quickest foe, harder against many). SURRENDER ends a fight with people at the cost of half your purse; beasts don't know the word.

## Stealth, locks and crime

SNEAK to move softly (STOP SNEAKING to walk normally). Whether someone notices you is a roll each time it matters: their Wisdom, `awareness` skill and `perception` perk bonus against your concealment. Concealment is 10 plus Agility, sneaking skill and the `sneak` perk bonus. Darkness adds 5 more (and `sneak-dark`); a lit lamp costs 4 and heavy armour 3. Sleepers notice far less. If you aren't sneaking, in the light, you are simply seen. Sneaking grows by use whenever someone might have spotted you.

- **Unseen.** A foe that hasn't noticed you doesn't strike. Your first blow on one that hasn't seen you always lands, for double damage (triple with the `sneak-attack` bonus of the backstab perk). After that it knows you're there.
- **Locks.** PICK THE LOCK ON THE CHEST needs a tool of kind `lockpick` (the base `lockpicks`). You roll d20 + Dexterity + lockpicking/5 + the `lockpick` perk bonus against the lock's `difficulty` (on `lockable`, default 12). A failed try may snap a pick, less often with `pick-care`. Picking an owned lock in front of anyone is trespass.
- **What is whose.** A thing belongs to the person carrying it, to the owner of the container it's in (or the door owner's, for fitted locks), or to whoever its `owned-by` property names. Taking someone else's thing marks it stolen.
- **Stealing.** STEAL THE KEY FROM THE MILLER, STEAL ROPE FROM THE MERCHANT (from their stock), STEAL COINS FROM HIM, or PICKPOCKET THE MILLER for whatever comes to hand. You roll d20 + Dexterity + pickpocketing/5 + the `pickpocket` bonus (+3 if sneaking unseen, +10 if they sleep, minus the thing's weight) against 10 + their Wisdom, awareness/5 and `perception`. If they catch you, they shout "Thief!".
- **Crime and bounty.** Theft, trespass, assault (attacking someone peaceable) and murder (killing someone you attacked without cause) only count if someone sees. Each raises your bounty: 10, 10, 40 or 300 coppers, plus twice the value of what was taken. The news spreads as gossip, and the victim's faction hears of it.
- **The law.** An occupation with `enforces: true` (the base `guard`) arrests a wanted player on sight, unless you slip past unseen. PAY FINE settles up; SUBMIT spends a day in the cells for every 50 coppers (at most a week). Either way, stolen goods go back to their owners. Doing anything else is resisting arrest: the guard attacks and the bounty rises by 20.

## Seeded knowledge: herbs, books, teachers and the words of power

Some knowledge is dealt out fresh for each seed, so a new game means learning again. The `seeded-knowledge` setting lists what is randomised (default `herbs words`); leave a kind out to keep it the same in every game.

- **Virtues** (`virtues:`) are what plants can do: `effect` (how the journal puts it), `feel` (how taking it feels), `stats` (a full remedy's changes; meters change for good, attributes last `hours`), `hints` (looks that make it likelier) and `harmful`.
- **Plants** are items with the `herb` behaviour: `family` and `hints`, and optionally `virtue` to fix it in every game. Each family draws a leaning, weighted by its members' hints, which most members share; the rest follow their own hints. So related plants share tendencies and looks give clues, and learning is deduction rather than luck. EXAMINE a plant to see what you believe it does, or what its known kin do.
- **Finding out.** EAT a plant raw to try it at half strength (risky: some are poison). BREW it over a fire into a draught at full strength, stronger with herbalism. READ a book with the `book` behaviour (`teaches: herbs` or `words`, `count`, `accuracy`); some of what it says may be wrong, and the lore skill and `insight` perk bonus add more. STUDY WITH someone who knows (herbalism for plants; spellcraft, or lore 3, for words) for 2 silver, or free if they're obliged to you.
- **The language of magic** (`spell-concepts:`) has operations (enhance, strengthen, weaken, mimic), properties (heat, life, vigour...) and magnitudes. Each concept's word is made per seed from the sounds of a culture's names (setting `magic-culture`, else the first culture), unless it names a fixed `word`.
- What you believe is kept as ledger facts and shown in the JOURNAL and KNOWLEDGE. Trying a plant corrects a wrong belief.

## Magic: words of power and the price of everything

CAST speaks a spell in the seeded language: an operation and a property, and maybe a magnitude, in any order. Add ON a target (default: yourself) and, for mimic, FROM a source: CAST VELIN KARO ON THE WOLF, CAST ... ON THE SWORD FROM THE AXE. Words that aren't the language do nothing and cost nothing. A spell that works teaches you its words.

- **Only what is there.** Magic enhances (for two hours), strengthens (for good), weakens, or mimics (borrows from a source that has more, for an hour). It never creates: a club has no edge to sharpen.
- **Equal reaction.** Every effect is drawn from somewhere, as a second ledger entry with the same cause. A property's `source` says where from. `surroundings` (heat) comes from others standing nearby, or else from the land (frost creeps across the ground). `living` (life, vigour, might, swiftness) comes from a hostile or creature here, else a plant you carry (which withers), else from you. Things' properties (`item-stat`, such as an edge) come from another thing here. A weakening sends what it took back to its source: a killing spell's life flows to you. Healing yourself with nothing alive near comes to nothing.
- **Cost and skill.** Casting costs fatigue: 10 × magnitude, × 2.5 for lasting workings, less with the `spell-cost` perk bonus. Too tired and you can't cast. A roll (d20 + Focus + spellcraft/5) must beat 6 + 3 × magnitude (+4 for lasting workings), or the working comes apart for half the cost. How much it moves is the property's `amount` × magnitude × Power/10 × spellcraft. `spell-reach` lets life be drawn from anyone nearby, not just foes and beasts.
- **Consequence.** A property's `deed` (life's is `death`) is what faiths and factions see when you draw it from a person or creature in front of witnesses. Faiths that forbid it think worse of you.

## Survival presets

`survival:` entries set how fast hunger, thirst and fatigue grow, how much the cold bites, how much
going without hurts (`harm` per hour for each need at its worst) and the health it can't take you below
(`floor`, 0 means it can kill). The base pack has `peaceful`, `realistic` and `brutal`; the `survival`
setting picks a story's default and players can choose another (`quest --survival brutal`). Sleeping
(`sleep`) clears fatigue fastest in a place tagged `bed` or `inn`, and heals while no need is at its
worst. Shelter warms you, and a fire (a place tagged `fire`, a forge, a campfire) warms you faster.

## Calendar, seasons and weather

`calendars:` define the months, seasons (each with a midpoint temperature, sunrise and sunset) and
festivals of a compressed year; values change day by day between season midpoints. The base pack's
year is 56 days: eight 7-day months and four 14-day seasons. A story sets `calendar-start` (the day of
the year that game day 1 falls on). Places can add a line per season:

```yaml
seasons:
  winter: Only the holly keeps its green; frost furs every bare branch.
```

Weather fronts arrive at the western edge and cross the land at `front-speed` blocks an hour
(default 200). Each weather state can shift the temperature (`temperature: -2`) and name what it becomes
at or below freezing (`frozen: snow`). Temperature falls with height by `lapse` degrees a block
(default 0.0195, about three times real). Gatherables can grow only in some seasons
(`seasons: summer autumn`).

## Location pictures

Every place gets a picture when pictures are on (the PICTURES command, the Pictures button in the
apps, `--no-pictures` on the command line). By default it is painted from what the place is: indoors
or out, the time of day, the weather, the season, the lie of the land, water, trees, cottages, and
furnishings guessed from the place's tags and nouns (a bed, a hearth, barrels, an anvil, an altar,
shelves).

A place can have its own picture instead: give it `picture:` with a PNG or JPEG path inside the pack.

```yaml
---
content: place
id: smithy
name: the smithy
picture: pictures/smithy.png
---
```

The path is looked for in the story's pack first, then the packs it depends on, and can't point
outside a pack. A 2:1 picture fits best. The desktop and phone apps show it; the command line keeps
to the painted picture, which it draws in coloured half-blocks.

## Sounds

The apps play the sounds of where you are and what you do. Ambience is worked out from the same
scene as the picture: `wind`, `rain`, `storm` (with thunder now and then), `river`, `sea`, `birds`
(by day, not in rain), `night` (insects), `fire` (a hearth), `crowd` (people about, or an inn) and
`drips` (caves). Effects come from verbs: give a verb `sound:` and it plays when the verb succeeds.

```yaml
verbs:
  - { id: ring, sound: chime, words: [ring], takes: required }
```

The base pack's effects are `steps`, `hooves`, `pickup`, `door`, `lock`, `eat`, `drink`, `fire`,
`dig`, `craft`, `chop`, `hit`, `parry`, `spell`, `coins`, `chime` (also played when the score goes up),
`sleep` and `thunder`.

Every one of them is made by the game itself, so nothing needs recording. A pack can replace any
sound, or add one for its own verbs, by putting `sounds/<name>.wav` in the pack (uncompressed 8- or
16-bit WAV, any rate, mono or stereo). Ambient sounds loop, so record them to loop cleanly.

## Block colours and the 3D view

The apps' optional 3D view draws the blocks themselves, coloured by each material's `colour:`
(`"#rrggbb"`; grey if left out). A pack that adds a material should give it one.

```yaml
materials:
  - { id: slate, colour: "#4a525a", name: slate, hardness: 6, tool: pick, yields: stone }
```

## Islands

An `islands:` entry describes a generated island (plan decision 11). A story chooses one with the
`island` setting; without one the base pack's `base:island` is used. Generation is staged on a
coarse plan of `size` × `size` cells, each `cell` blocks across:

1. **Shape**: a ragged coastline and heightmap, with only the largest landmass kept.
2. **Climate**: weather comes off the western sea, so the west is wet and hills cast rain shadows;
   the north and high ground are colder.
3. **Hydrology**: every hollow fills to its spill point (lakes), and water drains downhill to a lake
   or the sea. Cells draining more than `river-threshold` show as rivers; above `ford-limit` a
   river is too deep to ford.
4. **Settlements**: `cities`, `towns`, `villages` and `hamlets` go where people would settle: fords,
   bridges, confluences, river mouths, sheltered bays, mines and good farmland. Names come from the
   `name-starts`, `name-middles` and `name-ends` syllables and say something about the place
   (a ford town ends in -ford, a harbour in -mouth or -hithe).
5. **Roads**: least-cost paths that prefer easy ground, join every settlement, and cross water only
   at a ford, a bridge or a ferry.
6. **Set pieces**: each `set-pieces` rule puts an authored place where the geography suits it. The
   place's own name, prose, nouns and tags are used, and its items and any creature that lists it
   under `places` are put there when the player first comes. People in the nearest settlement
   speak of it, and from then on `go to <its name>` works.

```yaml
islands:
  - id: base:island
    mode: extend          # change the base island's numbers from your own pack
    cities: 3
    set-pieces:
      - { place: old-watchtower, biomes: [hills, mountains], high: true, remote: 5 }
      - { place: ford-shrine, near: river }            # river, coast, road, lake or settlement
```

Blocks are made from the plan a chunk at a time, on demand, and every chunk depends only on the
plan and the seed. A story plays on an island when its `pack.yaml` sets `island:` (see
`packs/isle`, a sandbox with no story). An island is far too big to hold at once, so the game keeps
only a window of places round the player, moves it as they travel, makes the chunks just beyond it
in the background, and drops far, unchanged chunks when it holds more than its budget. Towns and
villages are split into quarters ("the north side of Oakhithe") round their middle. To see an island without playing, run
`dotnet run --project src/Quest.Cli -- --island-map --seed 7`.

## Overland journeys and travel events

On an island, "go to Ashwick" sets off on a journey across the island's plan: along the roads if
they lead there, otherwise across country. You can head for a settlement you have been to, one a
signpost names (every settlement's signpost lists where its roads go), or one you can see from
open ground (a city's walls, a town's roofs, a village's chimney smoke, or the lights of a town at
night). The island's `minutes-per-cell` sets the pace of a road by day; rough ground, hills and
marsh are slower, the dark half as slow again, and the season has its say: rain floods the fords,
hard frost freezes rivers so you can walk across them, and snow closes the mountain passes.

Things happen on the way. A `travel-events:` entry says what, where and when:

```yaml
travel-events:
  - id: wolves
    text: Wolves lope out of the trees and circle you.
    chance: 0.05          # per hour of travel; tripled at night
    biomes: [forest, hills]
    road: false           # true: only on roads; false: only off them; leave out for either
    night: true           # true: only at night; false: only by day; leave out for either
    weather: [snow]       # only in this weather; leave out for any
    creature: wolf        # turns up, and the journey stops
  - { id: downpour, text: "A downpour sends you under a hedge.", weather: [rain], delay: 30 }  # costs minutes
  - { id: noise, text: "Something moves in the dark.", night: true, stop: true }            # stops the journey
```

A stopped journey can be taken up again with `continue`. Off the road, fog or darkness can get you
lost: you lose an hour or two and find your bearings somewhere off the way.

## Paid transport and money

A `transport:` entry is a service between settlements on an island. Routes follow the roads.

```yaml
transport:
  - id: coach
    name: the stage coach
    nouns: [coach, stagecoach]
    serves: [town, city]          # settlement kinds it stops at
    next-stop-only: false         # true: only to the next stop along each road, like a carrier
    fare: 1.5                     # coppers for each plan cell of road
    pace: 0.45                    # share of walking time the ride takes
    departs: [9]                  # hours it leaves
    passengers: [a wool merchant, a priest on his rounds]
    rumours: ["The garrison at {town} has been doubled."]   # {town} becomes known to the player
```

Players use `fares` (or `timetable`) to see what leaves and `ride the cart to Penford` (or
`catch the coach to Ashwick`) to go. Every settlement passed on the way becomes known, so the
player can walk back there with `go to`.

Coins are stats of kind `coin`; each coin's `worth` is its value in the smallest coin, so the
engine can make change. A story's `purse` setting (`purse: "3 silver, 10 copper"`) is what the
player starts with, and `ferry-fare` is what a ferryman charges to cross a lake on foot.

## Verbs on touch screens (chips)

The phone app builds commands from chips instead of typing, and every chip is a command the parser
reads like typed text. Which verbs show for what comes from `verbs.yaml`, so a pack's own verbs get
chips without any front-end change:

```yaml
- { id: look, words: [look, l], takes: none, quick: true }        # a chip of its own
- { id: eat, words: [eat, munch], takes: required, for: [edible] } # offered for edible things
- { id: unlock, words: [unlock], takes: required, for: [lockable, door], with: with, with-for: [key] }
```

- `quick: true` puts the verb on the top row (look, inventory, wait). `continue` and `fares` only
  show when there's a journey to continue or transport where you stand.
- `for` lists tags. A verb is offered for a thing that has any of them. The tags are `any`, `carried`,
  `here`, `takeable`, `worn`, `person`, `creature`, `feature`, `lit`, `unlit`, `open`, `shut`, and every
  item behaviour the thing has (`edible`, `door`, `container`, `weapon`...).
- `with` and `with-for` ask for a second thing: "unlock the door" then "with the iron key". Only
  things with a `with-for` tag are offered.
- The chip is labelled with the verb's first word, so put the plainest word first.

Tapping a person also shows topic tiles: what their pack knowledge covers first, then themselves,
then the people and places they know.

## People: layers, tiers and who lives where

An NPC is built from layers: `species`, `cultures`, `occupations`, then the person. Each layer can
add `stats` and `skills` (skill id to starting level); everyone's levels vary a little.

```yaml
species:
  - { id: human, name: human, lifespan: 70, adult: 16, skills: { persuasion: 1 } }
cultures:
  - id: dunfolk
    name-starts: [bran, cad]      # a name is a start, maybe a middle, and an end
    name-ends: [wen, ric]
    histories: ["Born in {place}, and never saw much reason to leave."]
    pastimes: [fishing, lore]     # one may be taken up at a low level
    regard: 5                     # how warmly they meet a stranger, -100 to 100
    opinions: { brackenford:wood: -20 }   # what they think of places
```

There are three tiers of NPC:

- **Specific**: an `npcs:` entry, written by the author.
- **Quest-vital**: a specific NPC with `roles: [witness]`; quests bind to roles, not to the person.
- **Template**: made as needed. On an island, a settlement's people are made when the player first
  comes there, a household to each house, from the `residents:` entry that best fits its tags
  (`hamlet`, `village`, `town`, `city`, and why it grew: `harbour`, `ford`, `mine`...).

```yaml
residents:
  - id: village-folk
    where: [village]
    species: { base:human: 1 }                    # weights
    cultures: { dunfolk: 3, skerrifolk: 1 }
    fixed: { base:innkeeper: 1, base:smith: 1 }   # every such place has these
    others: { base:farmer: 4, base:herder: 2 }    # everyone else, by weight
    household: 1-3
```

One trade fills a building: once a household has someone with `premises` (below), anyone else in it
whose trade needs premises takes up the same one. Houses the author has put people in are left to them.

Everyone gets an age, leanings, a regard for the player (`opinions: { player: 20 }` on an NPC sets
it) and a short history. `events:` are things that happened before the story; anyone old enough
lived through them, can be asked about them, and may have a history tied to one (an NPC's
`event:` ties it on purpose).

```yaml
events:
  - id: great-storm
    name: the great storm
    years-ago: 12
    keywords: [storm, wreck]
    says: "Twelve years back the great storm came in off the western sea..."
    histories: ["Lost a {relative} in {event}, {years} years ago."]
```

### Authored people on a generated island

A generated island's places have no authored ids, so on an island an `npcs:` entry says which
settlement it lives in instead of giving a `place`:

```yaml
npcs:
  - id: eadric
    lives-in: start        # the town the story begins in
    household: keep        # people with the same household share a house
  - id: asvald
    lives-in: harbour      # or a kind: hamlet, village, town, city; or a reason: ford, bridge...
```

The nearest matching settlement to the start with houses in it is chosen, other than the start
itself unless nothing else fits; if the island has none of that kind, the nearest other settlement
stands in. Households take the houses nearest the middle of their settlement, in the order of
their names, so in the start the first household lives right where the story begins. People
answer to their first name as well as their whole one.

### Looks and names

People are strangers until the player learns who they are. The first time someone is seen, and on
LOOK or EXAMINE, their looks are described; the rest of the time they are "the burly innkeeper"
until their name is known. An authored NPC's looks are its `description`, with an `epithet` for the
word that marks them out. Everyone else's are drawn from their layers:

```yaml
species:
  - id: human
    builds: ["tall, burly", "lean, wiry"]     # the last word marks them out: "the burly innkeeper"
    faces: [a florid face, a broken nose]     # follows "with"
cultures:
  - id: skerrifolk
    faces: [fair hair in a long braid]        # added to the species' own
occupations:
  - id: innkeeper
    wears: [a beer-soaked apron]              # "with a florid face and a beer-soaked apron"
npcs:
  - id: brannagh
    epithet: red-faced
    description: A broad, red-faced woman with flour on her sleeves and a sharp eye for coin.
```

Within a settlement no two people of a trade share a build while there are enough to go round.
A name is learned when they introduce themselves (the chatty do, unasked), when they are asked
(`ask the weaver her name`, `who are you?`; not if they dislike the player), or when somebody else
uses it: calling across the room, telling news, or answering `ask the smith about the weaver`.
Calling someone by the right name works too, and they answer to it. Phrases with `use:`
`introduction`, `called-over`, `name` and `name-refused` reword it all, with `{name}` filled in.

## Wildlife by habitat

A creature with `habitats` turns up unbidden where they match: island biomes (`forest`, `heath`,
`moor`, `marsh`, `coast`, `grassland`, `hills`, `mountains`) or a region place's tags, id and kind
(`fields`, `wood`, `cave`). Settlements only get creatures that list `settlement`.

```yaml
creatures:
  - id: red-deer
    habitats: [forest, moor, hills]
    group: 1-3       # how many together: a herd or a pack
    chance: 0.3      # chance a place has some on a visit
    hostile: false   # fights only if attacked
```

Once a place's creatures are gone, more come after a few days. Creatures with `places:` are still
put exactly where the author says.

### Dens, hours, venom, resistance and the dead

```yaml
creatures:
  - id: badger
    active: night            # any (default), day or night: only turns up in its habitats then
    den: badger-sett         # a fixed container item made once where it lives
    den-loot: [bones]        # what lies in the den
  - id: adder
    venom: 3                 # extra harm on every bite (not to the undead)
  - id: skeleton
    undead: true             # never flees, sees in the dark, life magic burns it
    resist: { slash: 0.5, thrust: 0.4, blunt: 1.5 }   # share of each style of blow it takes
  - id: wraith
    resist: { all: 0.25 }    # `all` covers any style not named
```

A beast standing at its own den doesn't flee. Enchanted weapons ignore any resistance below 1, so
a wraith is worth an enchanter's visit. Casting life into the undead burns them (the source still
pays the price), and there is no life in them to draw. The base pack's adventure species are the
grey wolf, giant spider, bog hound and troll; its dead are skeletons, barrow-wights, the drowned
dead and wraiths, who mostly walk at night. Packs can put places tagged `barrow` on the map for
the wights.

## Daily lives: schedules, homes and needs

NPCs keep hours. An occupation's `schedule` says where they are through the day; without one they
keep the ordinary working day (asleep 21-6, breakfast at home, work 7-18, then leisure).

```yaml
occupations:
  - id: fisher
    works: waterside          # where generated folk work: see below
    schedule:
      - { hours: 20-4, at: home, sleep: true }    # hours can run past midnight
      - { hours: 4-14, at: work }
      - { hours: 14-20, at: leisure }             # the inn if they're sociable, else home
```

Places are `home`, `work`, `inn` and `leisure`. An authored NPC works at their `place` and lives
at their `home:` (the same place if left out); generated townsfolk live in their house. The inn
is the place tagged `inn`, or on an island the innkeeper's house.

On an island an occupation's `works` says where the work is done, and `premises` what a house
becomes when it is done indoors:

- `indoors`: in their own house, which takes the name and description of their `premises`.
- `market`: the middle of the settlement.
- `fields`: open ground past the last houses.
- `waterside`: the nearest water's edge away from the middle, or the fields if there is none.
- `outdoors` (the default): in the street by their door. Best kept for guards and the like.

```yaml
occupations:
  - id: smith
    works: indoors
    premises:
      name: a smithy
      description: Heat rolls off the forge, and the anvil gleams where it is struck most.
```

Core needs (hunger, thirst, rest, warmth, safety and company) come before the schedule: hungry
folk go to eat, the timid hide from danger, people caught outdoors in heavy weather go home, and
the lonely head for the inn. A species can weigh needs and limit where it goes:

```yaml
species:
  - id: human
    needs: { company: 1.2 }       # 0 means a need never moves them
    haunts: [home, work, inn]
```

Asleep NPCs can't be talked to, and the player sees people come and go.

## Relationships and social clusters

People are bound to each other: households become spouses, siblings, parents and children, and
neighbours with things in common (leanings, trade, culture) become friends, while those at odds
become rivals or enemies. Authored NPCs can name their own bonds:

```yaml
npcs:
  - id: oswy
    bonds: { brannagh: sibling }   # spouse, sibling, parent, child, friend, rival, enemy
```

Bonds are facts both ways, and how warmly one person feels about another is the pairwise `regard`
stat. Regard grows (or sours) hour by hour as people share a place, and serving someone their
meal warms them to you. Attack someone and everyone who cares about them thinks less of you;
kin who see it turn on you. When a quest role's holder is gone, their kin, then friends, are
first in line to take it up.

## News, rumours and memory

What NPCs see the player do becomes news they hold, with a source and the day they heard it:
an attack, a kill, a death, a gift, a quest stage reached, and money the player owes them
(a creditor's `owed` stat towards the player). News spreads hour by hour between people who share
a place, more readily from the chatty and between friends, and changes what each listener thinks
of the player. The further it travels the taller it grows. A pack can reword each kind with
phrases whose `use` is `rumour-<kind>` (`attack`, `kill`, `death`, `kindness`, `debt`, `deed`):
the first variant is first-hand, the next is heard once removed, and the last is tall tales.
`{who}`, `{what}`, `{where}` and `{amount}` are filled in.

```yaml
phrases:
  - id: rumour-kill
    use: rumour-kill
    variants: ["I saw you finish off {what}.", "You killed {what} out by {where}, I hear.", "They say you killed {what} with your bare hands."]
```

NPCs remember meeting the player: a second greeting is "Back again?", a fond one "Hello, my
friend!", a cold one "Ah, you again..." (phrases `greeting-again`, `greeting-warm`,
`greeting-cold`), and they bring up what they have heard of the player once. "Ask X about the
news" gets the freshest thing they know.

## Talking: the menu of intents

"Talk to X" greets you, then offers a numbered menu; type the number or ask in your own words.
The options come from your needs (thirsty, hungry), what they sell, the news, what they are known
for, a compliment, an insult, goodbye and something else. Every option is an ordinary command
(`ask brannagh about a drink`, `compliment brannagh`, `insult brannagh`, `say goodbye to brannagh`),
and the same options are the touch-screen tiles. Each comes across with a sentiment that writes
the NPC's regard for you.

An occupation's `serves` is what it sells across the counter, in the smallest coin:

```yaml
occupations:
  - id: innkeeper
    serves: { drink: 2, food: 4 }
```

Packs can reword any line with phrases: `talk-drink`, `talk-food`, `talk-news`, `talk-topic`,
`talk-flatter`, `talk-insult` and `talk-farewell` for what you say, and `reply-served`,
`reply-broke`, `reply-none`, `reply-flatter`, `reply-insult` (or with `-brave`, `-timid` or
`-sceptical`) for what they answer. The `nod` phrase is what an old guard says, rarely and once a
game, about the end of their wandering days.

## Optional AI dialogue

Players can switch on richer conversation with any OpenAI-compatible chat endpoint, hosted or
local (bring your own key or model). In the command line: `quest --ai http://localhost:11434/v1
--ai-model llama3`, with any key in `QUEST_AI_KEY`; every front end also reads
`QUEST_AI_ENDPOINT`, `QUEST_AI_MODEL` and `QUEST_AI_KEY`. Keys are never saved in a game.

`say ...` (or "Something else..." on the talk menu) speaks freely to whoever you are talking to.
The model is given only the NPC's facts, history, knowledge, news, bonds, mood and leanings, and
its reply is checked: no promises or gifts, nothing too long, and no names it wasn't given. Packs
need do nothing. If the reply breaks a rule, or the endpoint is slow or offline, the templates
answer instead, and without the plug-in `say` finds the nearest topic, as `ask` does.

## Shops, prices and credit

An occupation can sell and buy. `sells` maps items to how many the shopkeeper keeps in stock;
stock comes back each morning. `buys` lists items or groups they'll take off you (`any` for a
merchant who buys everything); they also buy back whatever they sell. Items name a `value` in
coppers and, optionally, the `sources` where they're plentiful (biomes such as `forest`, or a
settlement's kind or reason such as `town`, `harbour`, `mine`).

```yaml
occupations:
  - id: smith
    sells: { knife: 2, hand-axe: 2, iron-bar: 2 }
    buys: [iron-ore, charcoal]

items:
  - { id: rope, value: 6, sources: [harbour, rivermouth], ... }
```

The asking price starts at the value and is cheaper where an item is plentiful (×0.7) and
dearer elsewhere (×1.3). The last of the stock costs up to 40% more. Goodwill brings it down:
a shopkeeper who likes you, your record of trade with them (the pairwise Trade stat) and your
trading skill. They pay about half value for what you sell.

Players type `wares` (also a chip when a shopkeeper is present), `buy the rope (from Ida)`,
`sell the knife (to the smith)` and `buy bread on credit`. Credit needs the shopkeeper's regard
at 25 or more, and stops at 60 coppers owed. Debts are the pairwise Owed stat, so they show up as
rumours. `repay Ida` pays back what the purse allows. Clearing a debt raises their regard and
ends the rumour.

## Factions, faiths and reputation

Packs define `faiths` and `factions`. Cultures say how their people divide between them, with
relative weights (`none` for folk who keep out of it). A faction can claim every member of an
occupation (guards to the crown), and a faction that keeps a faith brings most of its people to it.
An authored NPC can name its own `faction` and `faith`.

```yaml
faiths:
  - id: tide
    name: the Tide
    god: Morrach, who keeps the drowned
    holy: [harbour, rivermouth]      # place ids, or a settlement's kind or reason
    blessing: { thirst: -20 }        # once a day when you pray at a shrine or holy site
    forbids: [insult]                # rumour kinds the faithful hold against you

factions:
  - id: crown
    name: the Crown's Wardens
    member: warden
    faith: sky
    occupations: [base:guard]
    allies: [guild]
    rivals: [clans]
    standing: 0                      # how it meets a newcomer

cultures:
  - id: dunfolk
    faiths: { hearth: 4, sky: 2, none: 1 }
    factions: { clans: 2, guild: 1, none: 6 }
```

Each faction and faith keeps a standing with the player, from -100 to 100 (its Respect towards
you). Half a faction's standing, and a third of a faith's, is added to how warmly each member
treats you, so it changes greetings, prices and credit. Standing moves when a member sees what you
do. Attack, kill, insult or help one of them and their faction hears of it. Their allies move half
as far the same way, and their rivals half as far the other way. A deed nobody sees changes
nothing. A faith loses patience with you when its followers see you do what it `forbids`.

`pray` works at a shrine: a place tagged `shrine:<faith>`, a priest's own house, or a faith's holy
site. Once a day it gives the faith's blessing and raises your standing with it. Meters are topped
up for good, and attributes are lifted for a day. `reputation` lists where you stand. With the
`shrine` save policy, these same shrines are where you can save. Members talk about their own
faction, its allies and its rivals, and about their faith.

## Quests: stage graphs, roles, fallbacks and the journal

A quest is a graph of stages. Each stage is reached when its `when` conditions hold. The first
stage starts things off. After that, the stages in `next` are tried in order and the first that
holds wins. Without `next`, the stage after it in the list follows. A stage with `ends: true` ends
the story. Progress is stored in the ledger as facts, so it is saved with the game like
everything else.

Stages name **roles**, not people. A role binds to the NPC carrying its tag, and if that person
dies the part passes on by the role's `recast` chain: `kin`, `friend`, `heard` (anyone who has news
of them), `faction`, `occupation`, `fond` (anyone who liked them) and `anyone`. The narrator says
so in the role's `text`. `{role}` in any text names whoever plays the part now, and `text-recast`
replaces a stage's text when a role it names has passed on.

```yaml
quests:
  - id: brooch
    name: The Silver Brooch
    roles:
      owner: { role: brooch-owner, recast: [kin, friend, heard, fond, anyone], text: "({was} is gone. It should go to {now}.)" }
    stages:
      - id: begun
        next: [heard, found]          # fail forward: you can stumble on it without being told
      - id: heard
        when: [{ fact: heard-of-brooch }]
        journal: "Find the brooch and bring it back to {owner}."
        fallbacks:
          - { after: 2 days, text: "(Word is the brooch is in the cave on Crow Hill.)" }
      - id: found
        when: [{ has: brooch }]
      - id: returned
        when: [{ gave: brooch, gave-to: owner }]
        ends: true
        text: "{owner} turns the brooch over in her hands..."
        text-recast: "{owner} turns the brooch over slowly. \"It was hers.\""
```

Conditions: `fact`, `not-fact`, `has` (an item, or anything in a group), `in` (a place), `at` (any
place with that function: a tag such as `forge`, or `shrine` / `shrine:<faith>`), `gave` (an item,
to anyone), `gave-to` (a role; together with `gave`, that item to that person), `near`, `alive`,
`dead` and `recast` (a role), and `stage` (reached already).

**Fallbacks** keep a stalled quest moving. While a stage waits for the next one, each fallback
fires once when its `after` time has passed: the narrator speaks, `sets` puts a fact on the player
to open up other conditions, and `reach: true` lets the world move on without you by reaching the
next stage anyway.

**Shortlists** make a different culprit each game. A role with `pick` draws one of the listed
role tags for the seed, and goes to whoever carries it. Every shortlist in a quest draws the same
number, so lists of the same length line up: here the sister goes with the reavers' man and the son
or mother with the clans'. `recast: []` keeps the part from passing on, so the dead stay guilty.

```yaml
roles:
  traitor: { pick: [suspect-sister, suspect-son, suspect-mother], recast: [] }
  contact: { pick: [reaver-contact, clan-contact, clan-contact], recast: [] }
```

Reaching a stage can change the world:

| key | does |
| --- | --- |
| `plants: { cipher-letter: contact }` | puts an item in the keeping of whoever plays a role |
| `gives: [elder-reading]` | hands the player items |
| `bounty: 100` | puts a price on the player's head, or adds to it; guards will arrest |
| `pardon: true` | clears the player's bounty |
| `standing: { isle:crown: 30, contact: -20 }` | moves faction or faith standing; a role's name means that person's faction |
| `sets: [outlawed]` | sets facts on the player |

Two more conditions help with deadlines and branches that rejoin: `not-stage: proof` holds until
that stage has been reached, and `after: 10 days` holds once that long has passed since the quest
began, whatever stage it's at. A deadline is easiest as a second quest of its own that runs
alongside. `{role:where}` in any text names the settlement where that role's holder lives.

The **journal** (`journal`) shows each quest you've started with the `journal` line of the latest
stage that has one. Finished quests come last.

## Radiant quests: errands from local trouble

`radiant` templates are errands that grow from people's everyday problems. When the player asks
someone if there's anything they can do (`ask Ida about errands`, or the talk menu's "Is there
anything I can do for you?"), the first template that fits the person's occupation, and passes
its daily `chance`, fills its slots from the live world.

```yaml
radiant:
  - id: short-of-supplies
    kind: fetch                      # fetch: bring them things; hunt: deal with a creature
    givers: [smith, innkeeper]       # occupations who ask; anyone if left out
    wants: [trade]                   # item ids or groups, creature ids, or "trade" (what the giver buys)
    count: 2-3
    reward: 1.5                      # times the goods' value, or the creature's toughness
    chance: 0.6                      # how likely they have it on a given day
    ask: "I'm short of {item}. Bring me {count} and I'll give you {reward}."
    journal: "Bring {count} to {giver}."
    thanks: "Just what I needed. Here's {reward}."
```

Slots: `{giver}`, `{item}` or `{creature}`, `{count}` ("three lumps of iron ore") and `{reward}`.
Rewards are balanced from the goods: value × count × `reward` for a fetch, and
(health + strength) ÷ 2 × count × `reward` for a hunt, with a small minimum. A fetch is done when
the last item is handed over. A hunt is paid when you're back in the same place as the giver.
Finishing an errand pays the reward, raises the giver's regard and their faction's standing, and
gets talked about. Each person sets you at most one errand a day. Open errands show in the
journal and are saved with the game.

## Playing without a story

The game plays out of the box. The bundled packs are ordinary packs: `base` holds materials,
everyday items, crafting trees, wildlife by habitat, the human species, occupations, shops and
errands. `isle` ("The Open Isle") adds a whole generated island, with cultures, residents for each
kind of settlement, faiths and factions. It has no main quest. A story pack marks itself as the
bundled sandbox with `sandbox: "true"` in its settings. When several stories are installed and
none is named, that's the one that plays.

Any story's world can also be played as a sandbox, without its main quest. In the command line use
`quest --story brackenford --no-quest`, and on the desktop use `--no-quest`. Front ends pass
`NoMainQuest` in `GameOptions`. The choice is kept in the save. Radiant errands, trade, factions
and everything else still work.
