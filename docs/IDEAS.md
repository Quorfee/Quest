# Quest ideas register

Ideas that may grow into features later, kept here so they don't clog the milestones. Each idea has a GitHub issue labelled `idea` with no milestone, where it can be discussed and refined.

## How an idea moves

1. **Captured**: add an entry below and open an `idea` issue (no milestone).
2. **Shaped**: discuss on the issue; note what it builds on and its risks.
3. **Promoted**: when it's ready and wanted, turn it into a `type:feature` issue on a milestone, link it here, and mark the entry as promoted.
4. **Parked or dropped**: say why, so the reasoning isn't lost.

## Ideas

| Idea | Status | Issue |
| --- | --- | --- |
| Buildings and settlements you build, run and trade | Captured, V2 and beyond | [#96](https://github.com/Quorfee/Quest/issues/96) |
| Quest 2 "Undead Apocalypse" story pack | Captured, next major version | [#109](https://github.com/Quorfee/Quest/issues/109) |
| Voice-activated, read-aloud play on watch, car and TV | Captured | [#126](https://github.com/Quorfee/Quest/issues/126) |

### Buildings and settlements you build, run and trade

Over a long game you gradually construct, refine, repair and embellish whole buildings, and clusters of them become fully functional settlements as the natural result of your building.

- Construct buildings block by block; the feature recogniser promotes them to named places
- Refine and upgrade them over time (better materials, extensions, decoration), and repair damage
- Give a building an occupation (mill, inn, temple, smithy) and it starts working: NPCs take jobs there, and it produces goods and income
- Buy, sell and rent buildings, with rents and debts held in the ledger as obligations
- Costs are not only money: upkeep, staff and attention. A growing estate can draw a rival faction's notice, and accidents happen (fires, sabotage, theft, a collapsed roof)

**Builds on:** recogniser expansion (#49), crafting tiers (#50), NPC generation and schedules (#54, #55), economy (#61), factions (#62).

### Quest 2 "Undead Apocalypse" story pack

You wash ashore on an island with no life: no skills, no armour, nobody to trade with, and cold, hunger and thirst all kill. All life is now undead, graded by what it was in life, from angry undead rats and rabbits to zombies, wraiths and vampires. A central force drives them: dead yet not dead, she despises life and feeds off it. You survive first, then heal the undead back to life through magic, items, herbalism and potions. Each level restores the world region by region, your power grows, and the nemesis can no longer hide, until the showdown.

**Leans on:** Quest packs (decision 8), template groups for undead variants (decision 20, #107), conservation magic where each cure draws on the nemesis's stolen life (decision 14, #65), seeded knowledge and herbalism (#99), survival presets (#51), story bends never breaks (decision 12), quest stage graphs (#59).

**Engine gaps:** NPCs transforming between variants while keeping identity and memories; per-region restoration state driving descriptions, spawns and returning NPCs; pack-defined starting conditions (shipwreck, nothing, no economy); undead needs trees; a world-scale hidden antagonist acting as a director; quest stages gated on world-state thresholds.

### Voice-activated, read-aloud play on watch, car and TV

Play Quest by voice: the narrator reads the prose aloud and you speak commands, which go through the existing parser. A glanceable screen shows the last line and a few quick chips where there is a screen at all.

- **Wear OS: feasible.** A .NET for Android head can host the engine with Android speech-to-text and text-to-speech; it also covers current Galaxy Watches.
- **Android Auto: parked only.** Games are allowed on car screens only while parked and must stop, audio included, when the car moves. A drive-time voice mode can't be an Android Auto app.
- **Tizen: watches no, TVs maybe.** Tizen watch apps are discontinued; Samsung TVs still run Tizen with .NET support, so a TV version is possible later.

**Builds on:** the parser, quick chips and Suspend/Resume from Android (#45), conversation topics and tiles (decision 18, #105), the optional AI dialogue plug-in.

**Engine gaps:** a narration layer that summarises lists and long descriptions for listening; speech-tolerant parsing with confirmation for risky actions; a brief/verbose setting per device; cross-device save sync.
