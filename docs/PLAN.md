# Quest project plan

Living plan for Quest (aka VaxVox). Work is tracked as GitHub milestones and issues: features carry the `type:feature` label, tasks `type:task`, and open design questions `type:design`. In Milestone 1, tasks are sub-issues of their feature; in later milestones, tasks are checklists inside each feature issue until that milestone starts.

## The pitch

Quest (aka VaxVox) is a text-first adventure. You type commands into a parser and read prose, the way the Level 9 games worked, but the world underneath is a living, block-built simulation in the spirit of Minecraft, with the breadth of a semi-open-world RPG like Skyrim: towns, people with their own lives, quests, skills that grow with use. Everything is original: no names, characters, lore or assets from those games, only the genres and mechanics they made famous.

The hook: because the world is made of blocks, you can dig, build and reshape it, and the prose describing it is generated from what is actually there. Tunnel through a hill and the description of that hill changes.

## Foundational decisions

Twenty decisions shape everything else, so they are settled before any code is written.

**1. Blocks are the simulation, not the narration.** The world is stored as blocks so it can be dug, built and generated, but the player never hears about blocks. A describer layer recognises clusters of blocks as named features ("a hut", "a pine wood", "a collapsed tunnel") and narrates what matters from where you stand. When the world changes, only the salient change is told: "The pine crashes down, opening a view east to the river."

**2. One engine, a front end per form factor.** The engine knows nothing about screens. On Android the story view resizes above the keyboard so the latest text is never hidden, with tappable verb and noun chips and command history so typing is optional. On Windows desktop it is a plain input line and a real keyboard. There is also a first-class command-line front end, 1980s style, that runs in any terminal.

**3. Saves are one SQLite file.** World chunks are stored as compressed blobs keyed by region, and only chunks that differ from the generated world are saved. Player, NPC and quest state live in ordinary tables. Authored content (items, recipes, set-piece places) stays in readable text files in the repo, where it is easy to edit and review.

**4. Two tiers of scale and time.** Inside places (a village, an inn, a cave) the game works room by room, and a move takes seconds to minutes. Between notable places it switches to an overland tier: "go north" travels to the next landmark, takes hours of game time, and can be interrupted ("Halfway to the forest, you hear wolves"). "Enter hut" drops from the overland or outdoor scale into the room tier. Block clusters the game recognises are promoted to named places, so they can be entered, referred to and remembered.

Quest 1's default travel scale (a pack can change it):

| Place | Time to cross on foot |
| --- | --- |
| Geographic block (open country) | about 2 hours |
| Big town | about 1 hour |
| Village | about 15 minutes |
| Hamlet | about 5 minutes |

Travelling through the night saves daylight hours but carries much greater risk: predators, bandits, cold, fatigue and getting lost. Travel time is game time, so the physical size of a geographic block in the block grid can be smaller than a real two-hour walk if that keeps generation manageable.

Paid transport cuts out repetitive walking so time goes on real exploring. A cart between towns costs a few copper pieces; the stage coach to a city costs a couple of silver.

- Journeys pass game time and can meet weather and encounters on the way (a lame horse, a washed-out ford, highwaymen).
- Routes, fares and timetables are pack data ("the coach leaves the Bridge Inn at dawn").
- Fellow passengers are NPCs, so a journey is a chance to hear rumours, and the places you pass get marked as known for later.

**5. World model: one block grid, with a place graph built on top.** Neither a mesh nor nested arrays.

- *Truth layer.* One continuous, sparse voxel grid split into 16×16×16 chunks. Empty and untouched chunks cost nothing; changed chunks are saved as blobs in SQLite. Towns and buildings are regions inside this grid, not separate worlds, so walking from a field into a house is the same space at every scale.
- *Derived layer.* A hierarchical graph of places (town > building > room) joined by openings: doors, gaps, tunnels, bridges. Routing ("go to the inn", overland travel) runs A\* on this graph, coarse levels first, so it stays fast across a big world. When a chunk changes, only that chunk's part of the graph is rebuilt: dig through a wall and a new opening appears; brick up a door and the edge disappears.
- *Visibility.* Doom's trick (BSP trees) precomputes visibility for walls that never move, which an editable world breaks. Instead, the same openings act as portals: you see into the next place through its door or window. Each chunk also records which of its faces connect through open space (the cave-culling flood fill block games use), so hidden areas are skipped cheaply. Short voxel raycasts confirm line of sight, landmarks such as towers and mountains are flagged as visible from far away, and darkness, fog and weather shorten sight. The describer only narrates what passes this test.

**6. One scoring system and a ledger of facts.** Players, NPCs, creatures, items and places all share one set of stats, and every change to a stat is recorded as an entry in a ledger.

| Group | Stats | Behaves like |
| --- | --- | --- |
| Physical | Strength, Stamina, Dexterity, Resilience, Agility | Slow attributes, change over weeks of play |
| Mental | Intelligence, Resourcefulness, Flexibility, Wisdom, Fortitude | Slow attributes |
| Spiritual | Peace, Compassion, Goodness, Focus, Power | Slow attributes |
| Temporal | Hunger, Thirst, Fatigue, Health, Warmth | Fast meters, change minute to minute |
| Fiscal | Platinum, Gold, Silver, Copper | Inventory: coins you carry, with weight |
| Fiscal | Obligation, Respect, Owed, Trade | Relationships, held between two specific people |

- Every stat has an ID and goes through the same modifier pipeline, so a cloak adding Warmth, a curse draining Focus and a feast filling Hunger all work the same way.
- Obligation and respect are pairwise: the miller owes *you*, the guard respects *her captain*. NPCs gossip about these, so a debt left unpaid gets around.
- A ledger entry records source, target, stat, change, duration (permanent, timed, or while a condition holds) and cause. A stat's current value is its base plus all active entries, with periodic snapshots so it stays fast. Expired entries move to history in the save file.
- Because every change has a cause, the narrator can explain it: "You are shivering. Your cloak is soaked from the river crossing."
- Skills and learning trees are separate from stats. They grow by use, and attributes set how fast you learn and how far you can go (high Dexterity makes lockpicking come quicker).
- NPCs are generated with the same stats and skills, so the layers in the NPC design below are just different starting values and ledger histories.

**7. A rich parser that boils input down to a simple frame.** Players can type naturally, but every command is reduced to a verb, an object, an instrument and modifiers before the game acts on it. "I would like to impale the goblin with the rusty axe in my armoured left hand" becomes *hit goblin with axe*, with "left hand" kept as a hint.

- Filler words ("I would like to", "please", "the") are stripped.
- Synonyms map to a canonical verb (impale, stab, strike, whack all become *hit*), but the original word is kept as a manner hint. Combat can treat "impale" as a thrust, and the narration can echo it, or explain why an axe is poor at impaling.
- Adjectives ("rusty", "armoured") are used only to tell objects apart. "In my left hand" is a slot hint saying which item you mean.
- Pronouns, "all" and chained commands are resolved against what you can see and what was mentioned most recently.
- When a command is ambiguous, the game asks ("Which axe, the rusty one or the hand axe?") instead of guessing. An unknown word that matters is named back to you; one that doesn't is ignored.
- Android's verb and noun chips build the same frame directly, so typed and tapped commands go through one pipeline.

**8. One engine, many stories: Quest packs.** The engine is story-agnostic. Terrain is procedural, with authored set pieces placed into it. Each story ships as a Quest pack, so Quest 1 and Quest 2 run on the same engine with completely different worlds and plots.

A pack is a folder of easy, human-readable text files:

- **Setting**: world name, climate, history, tone, terrain and biome rules.
- **Species and cultures**: the NPC layers, with starting stats and naming rules.
- **Set pieces**: authored places (a village, a ruined abbey) with placement rules ("near a river, two days from the coast").
- **Key quest lines**: stages linked in a graph, each stage unlocked by facts in the ledger ("has the abbey key", "miller owes player").
- **Radiant quest templates**: semi-procedural quests filled from live world facts ("\[NPC\] needs \[item\] from \[nearby place\], guarded by \[local creature\]").
- **Lore and vocabulary**: books, rumours, place names, words the parser should know.

Writing a set piece should feel like writing a Level 9 room: a paragraph of prose plus a few tags.

```markdown
---
id: millers-cottage
kind: building
place: edge of village, beside the river
tags: [home, miller, flour]
exits: { out: village-green, up: loft }
---
A low cottage smelling of flour and woodsmoke. Beyond the back wall
the great wheel creaks and splashes, never quite in time.
```

Everything is data, and packs can extend all of it: item classes, crafting trees, block and material types, NPC species, cultures, occupations, skill trees, stats used by those, and parser verbs. A pack about seafaring could add ships, rope-making, a new coastal species and a "sail" verb without touching the engine.

**How packs stack**

- A shared base pack holds what every story needs (common materials, everyday items, basic creatures, core verbs). Story and add-on packs build on it.
- Each pack declares its dependencies, and the engine works out a load order from them.
- IDs are namespaced by pack (`base:iron-axe`, `seafaring:rope`), so two packs never clash by accident.
- A pack can add new things, extend existing ones (add a recipe to the base anvil) or deliberately override them. Conflicting overrides are reported at load time, not discovered mid-game.
- Saves record which packs and versions they were made with.

**Caveat.** The engine supplies the behaviours (edible, wearable, container, light source, weapon, tool, and so on), and packs combine them freely. In V1, packs are data only: a genuinely new mechanic needs engine code. A sandboxed scripting layer for pack-defined mechanics is deferred to V2 to keep scope and risk down. This same format is what makes modding possible: anyone can write a pack.

**Hard rule: build V1 script-open.** Nothing in V1 may be coded in a way that would block scripting later.

- All behaviour runs through named extension points: verbs, events, effects and conditions are handlers looked up by name in a registry.
- Pack data refers to handler names (`on-use: base:light-source`), never to hard-coded switches in the engine.
- The engine's own built-in behaviours register through that same registry, so the extension path is used and tested from day one.
- Handlers act on the world only through the ledger and the event bus, which is exactly the surface a sandboxed script would get.
- A V2 script host then just registers new handlers, with no rewrite and no static coupling to unpick.

**9. Rules a pack can switch.** Combat and saving are handlers chosen per pack, through the same registry.

- *Combat.* The default is a dice roll with a classic tabletop feel: a roll plus attribute and skill modifiers against the defender. An optional handler adds basic hit, parry and avoid choices. Other combat systems can plug in later, as engine handlers in V1 or scripts in V2.
- *Saving.* The default is save on demand. A pack can instead, or as well, save when you sleep, or only at gods and shrines. On Android, where the system can close the app at any moment, a suspend save is always made and deleted on resume, so it never breaks a pack's stricter rules.
- *Survival.* Three presets for the Temporal meters: **Peaceful** (flavour only, never harmful), **Realistic** (needs matter but are forgiving) and **Brutal** (cold, hunger and exhaustion can kill).

**10. Weather that matters.** Weather is based on UK weather: drizzle, showers, sea mist, fog, gales, frost, snow, and the occasional glorious day. Fronts roll in from the west and move across the island.

- It changes outdoor descriptions and what NPCs do (they shelter, close shutters, stay off the moor).
- It applies timed ledger effects: soaked clothing drains Warmth, fog shortens sight, wind spoils archery, snow slows travel, rain kills campfires and washes out tracks.

**11. Geography that makes sense.** The island is generated in stages, each building on the last, so rivers never flow uphill and towns sit where towns would grow.

1. **Island plan.** Coastline and a heightmap for the whole island from the seed: hills, moors, valleys, cliffs.
2. **Climate.** Rain from the west, so the west is wetter and greener; altitude and exposure set biomes.
3. **Water.** Rivers start in the high ground and flow downhill to lakes or the sea, carving valleys; lakes fill hollows; marshes form where water pools.
4. **Settlements.** Placed by logic: at fords and bridges, river mouths and harbours, where rivers meet, near good farmland, timber, stone or ore. Bigger sites get bigger settlements.
5. **Roads.** Least-cost paths between settlements, following valleys and avoiding steep climbs. Where a road meets water it gets a bridge, ford or ferry, and busy crossings attract a village or inn.
6. **Set pieces.** Authored places from packs are slotted in where their placement rules fit ("beside a river crossing, a day from the coast") and must respect the generated geography.

These stages run at island scale as a coarse plan that is fixed by the seed. Block-level chunks are then generated on demand from that plan, so the world stays consistent wherever the player goes first.

**12. The story bends, it never breaks.** No NPC is mysteriously immortal, and players are free to change the world, so quests are written to survive it. If something breaks, the player can often unbreak it, and if not, the world adapts.
- *Roles, not individuals.* Quest stages bind to roles ("the witness", "the clan elder"), not to specific NPCs. If a role holder dies or vanishes, the role is re-cast from ledger knowledge: whoever read their journal, their kin, or the people they gossiped to.
- *Function, not exact place or item.* Places and items are matched by what they do: any shrine of that god will serve, and a desecrated shrine can be reconsecrated. Knowledge the player has gained is a ledger fact, so burning a letter after reading it doesn't erase what it said.
- *Fallback chains.* Every stage declares an ordered list of fallbacks, ending in the world adapting (another faction steps in, a rumour surfaces, time moves events on).
- *Fail forward.* True dead ends become new branches rather than game over. Kill the traitor before exposing them and you now look guilty, and the story continues from there. The narrator acknowledges what happened rather than pretending.
- *Consequences are real.* Killing a core NPC is allowed. It is recorded in the ledger, NPCs react to it, and factions remember.
- *Authored in packs.* The pack format lets authors declare each stage's roles, fallbacks and fail-forward branches. Transcript tests remove each role holder in turn and check the story still reaches an ending.
**13. Knowledge is seeded per playthrough.** Some things the player learns are generated fresh for each game, so a restart means genuine re-learning rather than remembering answers.
- *Spell words.* Each seed generates a language of magic: a small lexicon of words for properties (heat, weight, light, life...), operations (enhance, strengthen, weaken, mimic), targets and magnitudes. A spell is a short pattern of these words, a bit like a three-word address for an effect. Word sounds follow per-culture rules so the language feels native to the island.
- *Flora.* Each plant species is assigned properties for that playthrough (healing, poison, warmth, sleep, sight...). The assignment follows logical rules (related plants share tendencies, appearance hints at use) so learning is deduction, not pure luck.
- *Finding it out.* Knowledge is hidden in books and scrolls (some partial, some wrong), taught by knowledgeable NPCs (at a cost in coin, respect or obligation), or found by risky experiment.
- *In the ledger.* What the player knows is stored as ledger facts and shown in their journal. Herbalism, magic and lore skills grow by use and set how much a single experiment or reading reveals.
- Packs choose what is randomised and what stays canon.

**14. Magic is natural and has a price.** Magic can only enhance, strengthen, weaken or mimic physical properties. It never creates from nothing.
- *Conservation.* Every effect has a reaction of equal weight. Heat to light a fire is drawn from the surroundings, which grow colder. Healing draws vitality from somewhere. Resurrection needs a death; a killing spell returns life elsewhere.
- *Cost.* The caster pays in Focus, Power and Fatigue, scaled by magnitude and range.
- *Paired ledger entries.* Each cast writes the effect and its reaction as linked ledger entries with one cause, so the narrator can explain both ("The fire catches; frost creeps across the window").
- *Danger and consequence.* If nothing suitable is nearby, the reaction falls on the caster. Faiths and factions have views on what you trade, especially life for life.

**15. A calendar fast enough to see the seasons.** Game time is compressed so a player sees summer turn to winter, and the island's climate is starker than real England so the seasons and altitude genuinely matter.
- *Suggested default calendar:* a 56-day year of eight 7-day months, two months per season (14 days each). With travel and sleep, typical play passes about 2 to 3 game days per real hour, so a season lasts roughly 5 to 7 hours of play and a full year 20 to 30 hours. Packs can change it.
- Seasons change gradually day by day, not in sudden jumps. Ages, crop growth and building work are tuned to the compressed year rather than counted literally.
- *Starker climate:* temperature falls with height about three times faster than in real England, winter snow covers the moors and the highest peaks keep it all year, the west–east rain contrast is stronger, and summers bring real dry, hot spells.
- *Seasonal effects:* frozen rivers you can cross in winter, flooded fords in spring, passes closed by snow, longer summer days and darker winter ones, harvests and festivals.
**16. Items have real stats, condition and lineage.** Every item is built from the same stat system as everything else.
- *Stats and condition.* Items carry weight and stats such as sharpness, hardness, durability and warmth. Condition is read from current stats against base: an axe at a third of its base durability is described as ragged or nearly broken, and performs like it.
- *Effect ranges.* Effects are ranges ("damage to Health 2 to 6"), then added to or multiplied by the user's relevant skill and attributes. The base pack already gives weapons dice ranges; skill modifiers build on that.
- *Crafted items inherit.* A crafted item inherits weight and attributes from its ingredients, with a logical adjustment from the recipe and the crafter's skill. A stone axe weighs about a branch plus a stone, but hits far harder than either.
- *Skill-gated recipes.* Recipes need a minimum skill level, so nobody crafts an obsidian broadsword when they can barely whittle a stick. Recipes can also be hidden until learned (see decision 13).
- *Template and unique items.* Template items can be made endlessly given time and ingredients (axes, bread, rope). Unique items exist once in the world and are tracked by identity.
- *Finite yields.* Sources yield a limited amount before they are spent: a tree gives a handful of sticks before it is wrecked, a seam of ore runs out. Other trees still give sticks, and some sources regrow with the seasons.
- *Containers, doors and locks.* Chests, cupboards, doors and locks protect wealth and mean nobody (player or NPC) has to carry everything. Keys, lockpicking and break-ins tie into stealth and crime.

**17. NPCs live by needs, and form relationships.**
- *Three tiers.* Specific NPCs are individuals with names and histories. Template NPCs are generated as needed and can be numerous (wolves, rabbits, bandits), spawning by habitat in herds or packs. Quest-vital NPCs fill roles in a quest (and still follow decision 12).
- *Needs drive actions.* Every NPC has core needs (hunger, thirst, rest, warmth, safety, company) feeding an action tree: hungry means cook, buy food or go to the inn; tired means go home to bed, especially at night. Species weights shape the tree, so rabbits do not become regulars at the inn.
- *Social clusters.* NPCs form logical groups within their species (spouses, siblings, friends, rivals, enemies) based on location, religion, faction and occupation.
- *Relationships evolve.* Bonds, good and bad, grow from characteristics, shared places and work, crossing paths and meeting each other's needs. They are pairwise ledger stats, like the player's own.

**18. Talking to NPCs: one conversation system, three ways in.** NPCs remember you, and "talk to" opens a menu of things you might want to say.
- *Memory and greetings.* NPCs remember the player and greet you by how they feel about you: "Ah, you again..." from someone wary, "Hello, my friend!" from someone fond.
- *Talk menu.* "Talk to the innkeeper" shows a short, generated multi-choice menu of intents, for example:
    1. Can I have a drink? (thirsty)
    2. Can I buy some food? (hungry)
    3. Tell me what's been going on. (knowledge)
    4. You look like a goblin that's eaten a wasps' nest. (aggressive)
    5. Want to buy some bread? (trade)
    6. Something else...
- *Where options come from.* The player's needs and stats (thirst, hunger, Temporal meters), the NPC's occupation and stock, topics the player knows about, and the relationship so far. Wording comes from voice-coloured templates, so the same intent sounds different from a gruff player or to a suspicious NPC.
- *Sentiment.* Every option carries a sentiment tag (friendly, polite, neutral, rude, aggressive, flattering). Choosing it writes relationship entries in the ledger, which shape future greetings, prices, gossip and help.
- *Typed:* anything you type to an NPC goes through the same parser into the same intents and topics ("ask the miller about the flood").
- *Tapped:* the same menu becomes the tap tiles on Android, so conversation needs no keyboard.
- *Something else:* opens typed input, or free text through the optional AI plug-in (see the NPC design), whose answers still stay within the NPC's facts.

**19. The base game plays out of the box.** The game ships with bundled packs, so with no story pack loaded it plays like a sandbox: a basic block-building survival game or an open-world adventure without a main quest.
- Bundled packs cover core materials and objects, crafting trees, wildlife and common creatures, NPC species, cultures and occupations, building templates and settlements.
- They are ordinary packs (the same format as any story pack), loaded by default and replaceable or extendable by others.

**20. Template groups and variants.** Packs define a group once and derive variants from it, so the world grows rich quickly. A group such as *bear* holds the shared definition; *brown bear* and *grizzly bear* say `like: bear` and change only what differs.
- Works for items, creatures, NPC species and other kinds where useful (a group *axe* with stone, iron and steel variants).
- Groups can be abstract, meaning never spawned or crafted directly.
- Variants inherit every field, override what they need, add or remove behaviours, and adjust stats relatively (+2, x1.2) or absolutely.
- Chains can go several levels deep (bear, brown bear, cave bear), and a pack can add variants to another pack's group.
- Instances can vary within ranges, so no two bears are quite the same.
- Recipes, quests and the parser can ask for any member of a group ("any axe", "a bear").

**Risks and caveats**

- Recognising player-built structures is the hardest problem here. Start with a small catalogue (wall, roof, door, room, tunnel, bridge) and fall back to plain material descriptions ("a rough stone structure") rather than guessing wrong.
- Both tiers should sit on the same block world, not a separate overland map, so changes persist everywhere. That makes the describer and travel system the biggest technical risks, so Milestone 1 tackles them first.
- SQLite in a web browser runs through WebAssembly and keeps saves in browser storage, so web saves need export and import. Desktop and Android are simpler, so web comes after them.

## NPC design

Every NPC is built from layers, and everything they say comes from what they actually know, so no two villagers sound alike and nobody recites the same line twice.

**Layers that make an NPC**

1. **Species**: body, lifespan, senses, what they can eat or survive.
2. **Culture**: homeland, language habits, beliefs, customs, how they greet and insult.
3. **Occupation**: daily schedule, workplace, tools, what they buy and sell, what they notice.
4. **Leanings**: a few personality traits (brave or timid, greedy or generous, pious or sceptical, chatty or terse) plus opinions of factions, places and the player.
5. **Skill trees**: what they are good at, so a smith can actually judge your sword and a hunter can actually track.
6. **Personal history**: a short generated life tied to real world events ("lost a brother when the mine flooded"), which gives them things to talk about.

**How they talk**

- Each NPC holds knowledge as facts with a source and an age: things they saw, were told, or overheard. Rumours spread from person to person and can get distorted on the way.
- Each NPC remembers what they have told you and what you did. They say "as I said" rather than repeating themselves, and they bring up your deeds.
- Lines are built from those facts through grammar templates coloured by the NPC's voice (culture, leanings, mood), not picked from a list of canned lines.
- Cooldowns on phrases and topics, per NPC and across the whole world, stop the same wording turning up in different mouths.
- Short remarks in passing ("Mind the mud") are separate from real conversations, so the world feels busy without cluttering the story.

**The legendary nod.** A retired guard, very rarely and at most once per game, can grumble about the injury that ended their adventuring. It uses original wording that winks at the famous line rather than quoting it.

**Optional AI dialogue.** When online, a player can switch on an AI plug-in for richer conversation. Templates stay the offline default and the fallback.

- The plug-in sits behind a provider-agnostic interface using the OpenAI-compatible API style, which many hosted services and local model runners support.
- The AI is given the NPC’s facts, memories, leanings and voice, and must speak within them. It cannot invent world facts, hand out items or change the ledger; anything it promises goes through the normal handlers.
- If the connection drops or the answer breaks the rules, the game falls back to templates without the player noticing.

## Quest 1 setting

Quest 1 is set on an island nation bounded by impassable ocean, with the feel of medieval and Romano-British England and a northern, rugged edge.

- **Why an island works.** It gives the world a natural edge, and its size can be tuned per pack and per device, so quests never need a hundred "go north" commands. The ocean needs an in-world reason (endless storms, a sea everyone fears), which also gives later packs a hook for distant shores.
- **Peoples.** Clans loosely inspired by Celtic and Viking cultures, each with its own territory, customs and speech.
- **Faith.** Five invented religions with their own gods, shrines and holy sites, some of which act as save points.
- **Factions.** Five factions with standing grudges and alliances. They drive how warmly or frostily NPCs treat you, through the pairwise respect and obligation stats.
- **Creatures.** Many common adventure species alongside UK wildlife (deer, boar, foxes, badgers, wolves, ravens, adders), plus the very much less alive: undead of several kinds.
- **Occupations.** A wide range, from farmers, millers and smiths to ferrymen, coach drivers, priests, outlaws and gravediggers.
- **Weather.** The full UK range, as in decision 10.

**Main storyline: a name to clear.** One of the five factions accuses you of treason, and execution is coming. To clear your name you must find the real traitor.

1. You are accused, and escape or are given a deadline.
2. You gather evidence across the island, with factions helping or hindering depending on how they see you.
3. The set piece reveals the truth: the traitor is a sibling, child or parent of the accusing faction’s leader, secretly in league with a rival faction.
4. You choose how it ends: **support** the traitor, **condemn** them to the leader, or **walk away**, leave fate to take its course, and find peace.

## Tech stack

Decided (Dave is a professional C# developer): **C# on .NET 10 (LTS)** for a UI-free engine library, with **Avalonia UI** for the front ends. Avalonia targets Windows, macOS, Linux, Android and the browser from one C# codebase while letting each form factor have its own layout. SQLite has mature .NET support on desktop and Android. The repo's Visual Studio .gitignore already points this way, and the engine could later sit under a Godot or Unity visual layer without a rewrite.

| Option | Good for | Watch out for |
| --- | --- | --- |
| **C# / .NET 10 console + engine library** (recommended) | Fits Visual Studio; fast; strong typing for a big simulation; reusable in Godot or Unity later | Sharing a playable build means a download, not a link |
| TypeScript in the browser | Instant play from a link; easy to share with friends | Big simulations get messy without discipline; 3D later means a separate path |
| Python | Fastest to prototype the parser | Slow for large voxel worlds; weak route to visuals |
| Godot (C# or GDScript) from day one | Visuals and audio available from the start | Engine overhead for what is, at first, a text game |

## Milestone 1: vertical slice, "First Light"

Goal: a small, complete, playable area that proves the core idea: a parser game set in a block world you can change.

**Engine**

- Game loop, world state, and a game clock that runs at the speed of the current tier
- Common stat system and fact ledger shared by player, NPCs, items and places
- First skills that grow by use, gated by attributes
- Quest pack format and loader, plus a minimal base pack
- Save and load as a single SQLite file, plus undo of the last move
- Transcript-based automated tests (feed in commands, check the prose)
- Command-line front end as the first playable shell, then the Avalonia desktop front end

**Parser (Level 9 style, with modern comfort)**

- Verb and noun, adjectives, prepositions: "put the brass key in the oak chest"
- Multiple objects and "all": "take all except the rope"
- Pronouns ("it", "them") and chained commands ("n, n, take lamp then light it")
- Classic abbreviations: n s e w ne nw se sw u d, i, l, x, z
- Disambiguation questions: "Which key, the brass or the iron one?"
- Friendly failure messages that hint at valid verbs

**World**

- Chunked voxel data model (blocks with materials) as the simulation layer
- Feature recogniser that turns block clusters into named features and places, with a small starter catalogue
- Describer that narrates a place from its features, light and contents, and reports only salient changes
- A small sample Quest pack with one authored region (a village with an inn, fields, a wood and a cave), playable at both the room tier and the overland tier with interruptible travel
- Light and darkness (you need a lamp underground)
- Day and night clock and UK-style weather that change descriptions; weather also applies temporary effects

**Play**

- Take, drop, examine, inventory, containers, carrying limits
- Dig and place blocks: "dig north", "build a stone wall east"
- Simple crafting: a handful of recipes from gathered materials
- Two or three NPCs built from the layer system, with "ask X about Y" conversation generated from what they know
- Default dice-roll combat, and one short quest that ties it together, with score

## Milestone 2: "Open Country"

- Android front end: keyboard-safe layout, verb and noun chips, command history
- Staged island generation from a seed (terrain, climate, rivers, settlements, roads and crossings), with biomes (forest, moor, mountains, coast)
- Chunk streaming so the world can be very large
- Seasons on the compressed calendar, starker altitude and climate, and weather fronts that move across the whole island
- Bigger recogniser catalogue, so more player builds become named places
- Deeper crafting tiers and tools
- Optional survival needs (hunger, cold, rest), see open questions
- Paid transport (carts between towns, stage coaches to cities) and fast travel to places you have found

## Milestone 3: "Living World"

- Full layered NPC generation: species, cultures, occupations, leanings, skill trees, personal histories
- Daily schedules, homes and jobs driven by occupation
- Knowledge and memory facts, rumours that spread and distort
- Voice-coloured dialogue templates with phrase and topic cooldowns, plus the optional online AI dialogue plug-in
- Quest system with a journal
- Radiant quests: pack templates filled from live world facts and local NPCs' problems
- Towns, shops, trade and a simple economy
- Factions and reputation

## Milestone 4: "Hero"

- Skills that improve by use (sneaking, smithing, archery, and so on)
- Optional hit, parry and avoid combat handler, selectable per pack
- Magic: conservation-based natural magic, with spell words seeded per playthrough
- Herbalism: flora properties seeded per playthrough, learned from books, teachers and experiment
- Equipment, armour and enchanting
- Stealth, locks, theft and consequences

## Milestone 5: "Window on the World"

Optional visual layers on top of the text, never replacing it.

- Auto-map from one front-end-neutral map model: box-drawing room schematics and a character-grid overland map (ANSI colour, plain ASCII fallback) in the command line, a text-only map for screen readers, and graphics in Avalonia
- Per-location illustrations, like the illustrated 80s releases
- Optional 3D voxel view of the same world
- Sound and ambience

## Milestone 6: Polish and release

- Web front end, with save export and import
- Modding: tools and documentation so anyone can write a Quest pack
- Accessibility: screen-reader friendly by design, font and colour options
- Packaging and distribution (itch.io, Steam, Google Play)

## V2 and beyond

Deliberately out of scope for V1, to limit scope and risk.

- Sandboxed scripting in packs, so a pack can define genuinely new mechanics rather than only combining engine behaviours.
- Optional AI scene renderer that illustrates key moments and cut-scenes when online, built from the same facts the describer uses.
- Buildings and settlements you build, run and trade: construct, refine and repair whole buildings, give them occupations (mill, inn, temple), buy, sell and rent them, at the risk of drawing a rival faction's notice ([#96](https://github.com/Quorfee/Quest/issues/96)).
- Quest 2, "Undead Apocalypse": the story pack for the next major version. Shipwrecked on an island where all life is undead, you survive, then heal the world back to life region by region until the showdown with the nemesis who drives them. It reuses the engine, and adds identity-preserving transformations, region restoration state, pack-defined starts and a world-scale antagonist ([#109](https://github.com/Quorfee/Quest/issues/109), see the ideas register).

Ideas that aren't yet scheduled live in the [ideas register](IDEAS.md), as `idea` issues with no milestone.

## Tracking on GitHub

Labels: `type:feature`, `type:task`, `type:design`, `type:tech`, and areas `area:engine`, `area:parser`, `area:world`, `area:content`, `area:npc`, `area:combat`, `area:ui`, `area:ai`.

### [M1 First Light](https://github.com/Quorfee/Quest/milestone/1)

Vertical slice: a parser game in a block world you can change, one authored region, desktop front end.

- #3 Engine foundation
    - #4 Set up the solution
    - #5 Handler registry
    - #6 Event bus
    - #7 Game clock
    - #8 Transcript tests
- #9 Stats, ledger and skills
    - #10 Stats and modifier pipeline
    - #11 Fact ledger
    - #12 Skills v1
- #13 Quest packs
    - #14 Quest pack loader
    - #15 Minimal base pack
- #16 Parser
    - #17 Parser: normalising input
    - #18 Parser: command frames
    - #19 Parser: context
- #20 Block world and places
    - #21 Voxel chunk store
    - #22 Feature recogniser
    - #23 Place and portal graph
    - #24 Visibility
    - #25 Dig and build
- #26 Describer and atmosphere
    - #27 Describer
    - #28 Light and day cycle
    - #29 Weather v1
- #30 Movement and travel tiers
    - #31 Two-tier movement
- #32 Items and crafting
    - #33 Item basics
    - #34 Crafting v1
- #35 NPCs and conversation v1
    - #36 NPC generation v1
    - #37 Conversation v1
- #38 Combat and saves
    - #39 Dice-roll combat
    - #40 Save system
- #41 Sample Quest pack
    - #42 Sample Quest pack
- #43 Front ends: CLI and desktop
    - #91 CLI front end
    - #44 Desktop front end

### [M2 Open Country](https://github.com/Quorfee/Quest/milestone/2)

Android front end, staged island generation, streaming, seasons, survival presets, paid transport.

- #45 Android front end
- #46 Staged island generation
- #47 Chunk streaming and performance
- #48 Seasons and moving weather
- #49 Recogniser catalogue expansion
- #50 Crafting tiers and tools
- #51 Survival presets
- #52 Overland travel experience
- #53 Paid transport and fast travel
- #102 Item model: stats, condition and effect ranges
- #103 Doors, locks and keys
- #107 Template groups and variants in packs

### [M3 Living World](https://github.com/Quorfee/Quest/milestone/3)

Full NPC generation, knowledge and rumours, dialogue, optional AI dialogue, quests, economy, factions.

- #54 Full NPC generation
- #55 Schedules, homes and jobs
- #56 Knowledge, memory and rumours
- #57 Dialogue templates and voice
- #58 Optional AI dialogue plug-in
- #59 Quest system and journal
- #60 Radiant quests
- #61 Towns, shops and economy
- #62 Factions, faiths and reputation
- #104 Relationships and social clusters
- #105 Bundled sandbox packs

### [M4 Hero](https://github.com/Quorfee/Quest/milestone/4)

Skill trees, combat depth, magic, equipment, stealth, creatures, and Quest 1's main storyline.

- #63 Skill trees
- #64 Combat depth
- #65 Magic
- #66 Equipment and enchanting
- #67 Stealth, locks and crime
- #68 Creatures and undead
- #69 Quest 1 world and main storyline
- #99 Seeded knowledge and herbalism

### [M5 Window on the World](https://github.com/Quorfee/Quest/milestone/5)

Optional visual layers over the text: auto-map, illustrations, 3D view, sound.

- #70 Auto-map
- #71 Location illustrations
- #72 Optional 3D voxel view
- #73 Sound and ambience

### [M6 Polish and Release](https://github.com/Quorfee/Quest/milestone/6)

Web front end, modding tools, accessibility, playtesting, packaging and distribution.

- #74 Web front end
- #75 Modding tools and docs
- #76 Accessibility
- #77 Playtesting and balance
- #78 Packaging and distribution

### [V2](https://github.com/Quorfee/Quest/milestone/7)

Deliberately out of scope for V1: pack scripting, AI scene renderer, alternative combat scripts.

- #79 Sandboxed pack scripting
- #80 AI scene renderer
- #81 Alternative combat scripts

## Design decisions (interim, approved by Dave)

1. **Block size** (#82): one-metre blocks; the recogniser does the heavy lifting.
2. **The traitor** (#83): randomised per playthrough from an authored shortlist of relatives and rival factions.
3. **AI plug-in access** (#84): players bring their own key or local model; no hosted service.
4. **Island size per device** (#85): the same island everywhere so saves are portable; Android defaults to quicker travel.
5. **Android input** (#86): fully playable by tapping chips, with typing always available.
6. **Overland travel** (#87): both compass walking (stopping at landmarks) and "go to X" for known places.
7. **Visuals** (#88): the auto-map stays in Milestone 5; illustrations and 3D are decided after Milestone 4.
8. **Multiplayer** (#89): single-player for V1, without ruling it out later.
