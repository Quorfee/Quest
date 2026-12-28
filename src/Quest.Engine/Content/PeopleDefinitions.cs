using Quest.Engine.Core;
using Quest.Engine.Packs;

namespace Quest.Engine.Content;

/// <summary>Something an NPC knows and can tell you about.</summary>
public sealed record KnowledgeDefinition
{
    /// <summary>A short id for the topic, lower-case with hyphens.</summary>
    public required string Topic { get; init; }

    /// <summary>Words the player might use to ask about it.</summary>
    public IReadOnlyList<string> Keywords { get; init; } = [];

    /// <summary>What they say, in plain form; their voice is added around it.</summary>
    public required string Says { get; init; }

    /// <summary>A fact set for the player when they hear it (drives quests).</summary>
    public Id Sets { get; init; }
}

/// <summary>The first NPC layer: body, lifespan, senses, base stats.</summary>
public sealed record SpeciesDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    public IReadOnlyDictionary<string, double> Stats { get; init; } = new Dictionary<string, double>();

    public int Lifespan { get; init; } = 70;

    /// <summary>The age they come of age and can hold an occupation.</summary>
    public int Adult { get; init; } = 16;

    /// <summary>Skill id to starting level, for every one of the species.</summary>
    [PackIds]
    public IReadOnlyDictionary<string, int> Skills { get; init; } = new Dictionary<string, int>();

    /// <summary>
    /// How strongly each core need (hunger, thirst, rest, warmth, safety, company) drives them:
    /// 1 is ordinary, 0 means it never moves them. Needs left out count as 1.
    /// </summary>
    public IReadOnlyDictionary<string, double> Needs { get; init; } = new Dictionary<string, double>();

    /// <summary>Where they will go: home, work, inn. Empty means all of them.</summary>
    public IReadOnlyList<string> Haunts { get; init; } = [];

    /// <summary>
    /// How they are built ("tall, burly"). The last word marks one out from another of the same trade
    /// until the player knows their name: "the burly innkeeper".
    /// </summary>
    public IReadOnlyList<string> Builds { get; init; } = [];

    /// <summary>What you'd notice about their face or hair, to follow "with": "a florid face".</summary>
    public IReadOnlyList<string> Faces { get; init; } = [];
}

/// <summary>The second NPC layer: homeland, naming, greetings, beliefs.</summary>
public sealed record CultureDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    /// <summary>Name syllables: a name is one start, maybe a middle, and one end.</summary>
    public IReadOnlyList<string> NameStarts { get; init; } = [];

    public IReadOnlyList<string> NameMiddles { get; init; } = [];

    public IReadOnlyList<string> NameEnds { get; init; } = [];

    public IReadOnlyList<string> Greetings { get; init; } = ["Good day."];

    public IReadOnlyList<string> Farewells { get; init; } = ["Farewell."];

    /// <summary>Lines of personal history, with {place} and {relative} filled in.</summary>
    public IReadOnlyList<string> Histories { get; init; } = [];

    public IReadOnlyDictionary<string, double> Stats { get; init; } = new Dictionary<string, double>();

    /// <summary>Skill id to starting level, from upbringing.</summary>
    [PackIds]
    public IReadOnlyDictionary<string, int> Skills { get; init; } = new Dictionary<string, int>();

    /// <summary>Skills folk take up for pleasure; each NPC may have one, at a low level.</summary>
    [PackIds]
    public IReadOnlyList<string> Pastimes { get; init; } = [];

    /// <summary>Faces and hair seen among its people, besides those of their species: "fair hair in a long braid".</summary>
    public IReadOnlyList<string> Faces { get; init; } = [];

    /// <summary>How warmly they meet a stranger, -100 to 100.</summary>
    public double Regard { get; init; }

    /// <summary>What the culture thinks of places, by id, -100 to 100.</summary>
    [PackIds]
    public IReadOnlyDictionary<string, double> Opinions { get; init; } = new Dictionary<string, double>();

    /// <summary>The faiths its people follow, by id, with relative weights; "none" for unbelievers.</summary>
    [PackIds("none")]
    public IReadOnlyDictionary<string, double> Faiths { get; init; } = new Dictionary<string, double>();

    /// <summary>The factions its people join, by id, with relative weights; "none" for folk who keep out of it.</summary>
    [PackIds("none")]
    public IReadOnlyDictionary<string, double> Factions { get; init; } = new Dictionary<string, double>();
}

/// <summary>The third NPC layer: work, schedule, tools, what they notice.</summary>
public sealed record OccupationDefinition : IDefinition
{
    /// <summary>Keeps the law: arrests wanted people on sight (guards, watchmen, reeves).</summary>
    public bool Enforces { get; init; }

    public required Id Id { get; init; }

    public required string Name { get; init; }

    /// <summary>What they are seen doing ("sweeping flour from the step").</summary>
    public IReadOnlyList<string> Doing { get; init; } = [];

    public IReadOnlyList<KnowledgeDefinition> Knowledge { get; init; } = [];

    public IReadOnlyDictionary<string, double> Stats { get; init; } = new Dictionary<string, double>();

    /// <summary>Skill id to starting level.</summary>
    [PackIds]
    public IReadOnlyDictionary<string, int> Skills { get; init; } = new Dictionary<string, int>();

    public IReadOnlyList<Id> Items { get; init; } = [];

    /// <summary>Their day, hour by hour; the engine's ordinary working day if left out.</summary>
    public IReadOnlyList<ScheduleBlock> Schedule { get; init; } = [];

    /// <summary>Goods they keep in stock, item id to how many; restocked each day.</summary>
    [PackIds]
    public IReadOnlyDictionary<string, int> Sells { get; init; } = new Dictionary<string, int>();

    /// <summary>What they will buy, by item or group id; "any" buys anything with a value.</summary>
    [PackIds("any")]
    public IReadOnlyList<string> Buys { get; init; } = [];

    /// <summary>What they sell across the counter (drink, food) to its price in the smallest coin.</summary>
    public IReadOnlyDictionary<string, int> Serves { get; init; } = new Dictionary<string, int>();

    /// <summary>
    /// Where the work is done when it isn't an authored place: indoors (in their own house or
    /// <see cref="Premises"/>), market (the middle of the settlement), fields (beyond the houses),
    /// waterside (the nearest water's edge) or outdoors (in the street by their door).
    /// </summary>
    public string Works { get; init; } = "outdoors";

    /// <summary>What a house becomes when someone of this trade works in it: an inn, a smithy.</summary>
    public PremisesDefinition? Premises { get; init; }

    /// <summary>What they wear or carry for the work, to follow "with": "a beer-soaked apron".</summary>
    public IReadOnlyList<string> Wears { get; init; } = [];
}

/// <summary>The building a trade is carried on in.</summary>
public sealed record PremisesDefinition
{
    /// <summary>With its article, as places are named: "an inn".</summary>
    public required string Name { get; init; }

    /// <summary>What it is like inside.</summary>
    public string? Description { get; init; }
}

/// <summary>A stretch of an NPC's day: where they are and what they do there.</summary>
public sealed record ScheduleBlock
{
    /// <summary>Hours as a range on the clock, "8-18"; "21-6" runs past midnight.</summary>
    public required string Hours { get; init; }

    /// <summary>home, work or inn.</summary>
    public string At { get; init; } = "work";

    /// <summary>What they are seen doing; the occupation's own doings at work if left out.</summary>
    public IReadOnlyList<string> Doing { get; init; } = [];

    /// <summary>Asleep in this stretch.</summary>
    public bool Sleep { get; init; }
}

/// <summary>A particular NPC placed in the story. Anything left out is generated from the layers.</summary>
public sealed record NpcDefinition : IDefinition
{
    public required Id Id { get; init; }

    public string? Name { get; init; }

    public required Id Species { get; init; }

    public required Id Culture { get; init; }

    public required Id Occupation { get; init; }

    /// <summary>The place they start in, and where they work. On a generated island, use <see cref="LivesIn"/> instead.</summary>
    public Id Place { get; init; }

    /// <summary>Where they live, if not where they work.</summary>
    public Id Home { get; init; }

    /// <summary>
    /// On a generated island, the settlement they live in, since its places have no authored ids:
    /// <c>start</c> (where the story begins), a kind (<c>hamlet</c>, <c>village</c>, <c>town</c>,
    /// <c>city</c>) or why it grew (<c>harbour</c>, <c>ford</c>, <c>bridge</c>...). The nearest
    /// match to the start is chosen, other than the start itself unless nothing else fits.
    /// </summary>
    public string? LivesIn { get; init; }

    /// <summary>
    /// With <see cref="LivesIn"/>: people with the same household share a house. Households take the
    /// houses nearest the middle of the settlement (where the story begins, in the start) in the
    /// order of their names.
    /// </summary>
    public string? Household { get; init; }

    /// <summary>he, she or they.</summary>
    public string Pronoun { get; init; } = "they";

    public string? Description { get; init; }

    /// <summary>The word that marks them out until the player knows their name: "red-faced" for "the red-faced innkeeper".</summary>
    public string? Epithet { get; init; }

    /// <summary>Leaning name (brave, generous, pious, chatty...) to strength 0-1; others are rolled.</summary>
    public IReadOnlyDictionary<string, double> Leanings { get; init; } = new Dictionary<string, double>();

    public IReadOnlyList<KnowledgeDefinition> Knowledge { get; init; } = [];

    public IReadOnlyList<Id> Items { get; init; } = [];

    public IReadOnlyList<string> Doing { get; init; } = [];

    /// <summary>Quest roles they fill ("witness", "clan-elder"), which makes them quest-vital.</summary>
    public IReadOnlyList<string> Roles { get; init; } = [];

    /// <summary>Their age in years; rolled from the species if left out.</summary>
    public int? Age { get; init; }

    /// <summary>What they think of places, people and the player (<c>player</c>), by id, -100 to 100.</summary>
    [PackIds("player")]
    public IReadOnlyDictionary<string, double> Opinions { get; init; } = new Dictionary<string, double>();

    /// <summary>Their family and friends among the other authored NPCs, by id: spouse, sibling, parent, child, friend, rival, enemy.</summary>
    [PackIds]
    public IReadOnlyDictionary<string, string> Bonds { get; init; } = new Dictionary<string, string>();

    /// <summary>A world event their history is tied to, rather than one picked for them.</summary>
    public Id Event { get; init; }

    /// <summary>The faction they belong to; otherwise one is drawn from their culture or occupation.</summary>
    public Id Faction { get; init; }

    /// <summary>The faith they follow; otherwise one is drawn from their culture.</summary>
    public Id Faith { get; init; }
}

/// <summary>
/// Something that happened before the story began (a flood, a hard winter, a war), so people can
/// have lived through it, lost someone to it and talk about it.
/// </summary>
public sealed record WorldEventDefinition : IDefinition
{
    public required Id Id { get; init; }

    /// <summary>How it is spoken of: "the great flood".</summary>
    public required string Name { get; init; }

    public int YearsAgo { get; init; } = 10;

    /// <summary>Words the player might use to ask about it.</summary>
    public IReadOnlyList<string> Keywords { get; init; } = [];

    /// <summary>What people say about it when asked.</summary>
    public required string Says { get; init; }

    /// <summary>History lines for someone who lived through it, with {event}, {years}, {place} and {relative}.</summary>
    public IReadOnlyList<string> Histories { get; init; } = [];

    /// <summary>Only folk of these cultures were there; anyone if empty.</summary>
    public IReadOnlyList<Id> Cultures { get; init; } = [];
}

/// <summary>
/// Who lives in a generated settlement: template NPCs made as needed, a household to a house,
/// when the player first comes there.
/// </summary>
public sealed record ResidentsDefinition : IDefinition
{
    public required Id Id { get; init; }

    /// <summary>Settlement tags this applies to (hamlet, village, town, city, harbour...); any if empty.</summary>
    public IReadOnlyList<string> Where { get; init; } = [];

    /// <summary>Species to weight.</summary>
    [PackIds]
    public IReadOnlyDictionary<string, double> Species { get; init; } = new Dictionary<string, double>();

    /// <summary>Cultures to weight.</summary>
    [PackIds]
    public IReadOnlyDictionary<string, double> Cultures { get; init; } = new Dictionary<string, double>();

    /// <summary>Occupations every such settlement has, to how many: one innkeeper, one smith.</summary>
    [PackIds]
    public IReadOnlyDictionary<string, int> Fixed { get; init; } = new Dictionary<string, int>();

    /// <summary>Occupations for everyone else, to weight.</summary>
    [PackIds]
    public IReadOnlyDictionary<string, double> Others { get; init; } = new Dictionary<string, double>();

    /// <summary>People to a household, as a range: "1-3".</summary>
    public string Household { get; init; } = "1-3";
}

/// <summary>An animal or monster.</summary>
public sealed record CreatureDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    public IReadOnlyList<string> Nouns { get; init; } = [];

    public IReadOnlyList<string> Adjectives { get; init; } = [];

    public string? Description { get; init; }

    public IReadOnlyDictionary<string, double> Stats { get; init; } = new Dictionary<string, double>();

    /// <summary>Per-instance variation: stat to how far each one may differ either way, so no two bears are identical.</summary>
    public IReadOnlyDictionary<string, double> Vary { get; init; } = new Dictionary<string, double>();

    /// <summary>Damage dice for its attack, e.g. 1d6.</summary>
    public string Attack { get; init; } = "1d4";

    /// <summary>How its attack reads ("The wolf snaps at your leg").</summary>
    public IReadOnlyList<string> AttackText { get; init; } = [];

    public bool Hostile { get; init; } = true;

    /// <summary>
    /// How it fights: <c>timid</c> (runs when attacked), <c>wary</c> (fights back, runs when hurt),
    /// <c>fierce</c> (fights until badly hurt) or <c>relentless</c> (never runs). Defaults to fierce
    /// for hostile creatures and wary for the rest.
    /// </summary>
    public string? Temper { get; init; }

    /// <summary>The share of its health, 0 to 1, below which it runs; overrides its temper's.</summary>
    public double? FleesAt { get; init; }

    /// <summary>Its kind stand together: attack one and the rest turn on you.</summary>
    public bool Pack { get; init; }

    /// <summary>What its attack is like against armour: slash (claws, teeth), thrust (tusks, horns) or blunt.</summary>
    public string AttackStyle { get; init; } = "slash";

    /// <summary>When it is about: any, day or night. It only turns up in its habitats then.</summary>
    public string Active { get; init; } = "any";

    /// <summary>The den, lair or nest it keeps where it lives: a container item, made once in a place it turns up in.</summary>
    public Id Den { get; init; }

    /// <summary>What lies in the den: bones, grave goods, things the unlucky dropped.</summary>
    public IReadOnlyList<Id> DenLoot { get; init; } = [];

    /// <summary>Extra harm its bite does, as venom burning in the wound.</summary>
    public int Venom { get; init; }

    /// <summary>The walking dead: never flee, care nothing for venom, see in the dark, and life magic works backwards on them.</summary>
    public bool Undead { get; init; }

    /// <summary>
    /// How much of each style of blow it takes: <c>{ slash: 0.5, blunt: 1.5 }</c> for bones that shrug
    /// off cuts but shatter under a club; <c>all</c> covers every style. Enchanted weapons ignore resistance.
    /// </summary>
    public IReadOnlyDictionary<string, double> Resist { get; init; } = new Dictionary<string, double>();

    /// <summary>Places it starts in.</summary>
    public IReadOnlyList<Id> Places { get; init; } = [];

    /// <summary>Items it drops when beaten.</summary>
    public IReadOnlyList<Id> Loot { get; init; } = [];

    /// <summary>A fact set for the player when it is defeated.</summary>
    public Id Defeated { get; init; }

    public string? Doing { get; init; }

    /// <summary>
    /// Where it lives wild, so it turns up there unbidden: biomes on an island (forest, heath, moor...)
    /// or place tags and kinds in a region (wood, field, cave). Settlements only if "settlement" is listed.
    /// </summary>
    public IReadOnlyList<string> Habitats { get; init; } = [];

    /// <summary>How many turn up together, as a range: "1", "2-5" for a herd or pack.</summary>
    public string Group { get; init; } = "1";

    /// <summary>The chance, 0 to 1, that a place in its habitat has some when first visited.</summary>
    public double Chance { get; init; } = 0.3;
}

/// <summary>A family of phrase variants that give NPCs their voice, chosen by leaning and kept fresh by cooldowns.</summary>
public sealed record PhraseDefinition : IDefinition
{
    public required Id Id { get; init; }

    /// <summary>opener, again, unknown, greeting-extra, remark.</summary>
    public required string Use { get; init; }

    /// <summary>Only for NPCs with this leaning (chatty, terse, generous...), or anyone if empty.</summary>
    public string? Leaning { get; init; }

    /// <summary>Only in this weather (for remarks in passing).</summary>
    public Id Weather { get; init; }

    public IReadOnlyList<string> Variants { get; init; } = [];
}

/// <summary>
/// A quest: a graph of stages unlocked by ledger facts, each worth points. Stages refer to roles,
/// not people, so when someone the story needs is gone the role passes to someone else and the
/// story bends rather than breaks.
/// </summary>
public sealed record QuestDefinition : IDefinition
{
    public required Id Id { get; init; }

    public required string Name { get; init; }

    /// <summary>The people the quest needs, by the name stages use for them ("owner").</summary>
    public IReadOnlyDictionary<string, QuestRoleDefinition> Roles { get; init; } = new Dictionary<string, QuestRoleDefinition>();

    public IReadOnlyList<QuestStageDefinition> Stages { get; init; } = [];
}

/// <summary>A part someone plays in a quest, and who takes it on if they can't.</summary>
public sealed record QuestRoleDefinition
{
    /// <summary>The role tag an NPC carries (<c>roles: [brooch-owner]</c>); the role's own name if left out.</summary>
    public string? Role { get; init; }

    /// <summary>
    /// Who takes the part when its holder is gone, tried in order: kin, friend, heard (anyone who
    /// heard news of them), faction, occupation, fond (anyone who thought well of them), anyone.
    /// </summary>
    public IReadOnlyList<string> Recast { get; init; } = ["kin", "friend", "heard", "occupation", "fond"];

    /// <summary>
    /// An authored shortlist of role tags: one is drawn per seed and the part goes to whoever carries
    /// it, so the same story can have a different culprit each game. Every shortlist in a quest draws
    /// the same number, so lists of the same length line up: the second suspect goes with the second
    /// accomplice.
    /// </summary>
    public IReadOnlyList<string> Pick { get; init; } = [];

    /// <summary>What the narrator says when the part passes on, with {was} and {now}.</summary>
    public string? Text { get; init; }
}

public sealed record QuestStageDefinition
{
    public required string Id { get; init; }

    /// <summary>Shown when the stage is reached; {role} names whoever plays that role now.</summary>
    public string? Text { get; init; }

    /// <summary>Shown instead of the text when a role it names has passed to someone else.</summary>
    public string? TextRecast { get; init; }

    /// <summary>What the journal says while this is the latest stage reached.</summary>
    public string? Journal { get; init; }

    public int Points { get; init; }

    /// <summary>
    /// Conditions, all needed: <c>fact</c>, <c>not-fact</c>, <c>has</c> (an item or any of a group),
    /// <c>in</c> (a place), <c>at</c> (any place with that function: a tag, or shrine), <c>gave</c>
    /// (an item, to anyone), <c>gave-to</c> (a role), <c>near</c>, <c>alive</c>, <c>dead</c> and
    /// <c>recast</c> (a role), <c>stage</c> (reached already).
    /// </summary>
    public IReadOnlyList<Dictionary<string, string>> When { get; init; } = [];

    /// <summary>The stages that can follow, the first whose conditions hold winning; the next in the list if left out.</summary>
    public IReadOnlyList<string> Next { get; init; } = [];

    /// <summary>What happens, in order, while the stage after this one waits too long.</summary>
    public IReadOnlyList<QuestFallbackDefinition> Fallbacks { get; init; } = [];

    /// <summary>Puts a price on the player's head when reached (or adds to it).</summary>
    public int Bounty { get; init; }

    /// <summary>Clears the player's bounty when reached: a pardon, a name cleared.</summary>
    public bool Pardon { get; init; }

    /// <summary>
    /// Faction or faith standing changes when reached, by id: <c>{ crown: 30, clans: -20 }</c>. A role's
    /// name stands for the faction of whoever plays it.
    /// </summary>
    public IReadOnlyDictionary<string, double> Standing { get; init; } = new Dictionary<string, double>();

    /// <summary>Items handed to the player when reached.</summary>
    public IReadOnlyList<Id> Gives { get; init; } = [];

    /// <summary>Items put in the keeping of whoever plays a role when reached, by item: <c>{ letter: contact }</c>.</summary>
    [PackIds]
    public IReadOnlyDictionary<string, string> Plants { get; init; } = new Dictionary<string, string>();

    /// <summary>Facts set on the player when reached.</summary>
    public IReadOnlyList<Id> Sets { get; init; } = [];

    /// <summary>Ends the story when reached.</summary>
    public bool Ends { get; init; }
}

/// <summary>A nudge when a quest stalls: a rumour surfaces, someone steps in, or time moves events on.</summary>
public sealed record QuestFallbackDefinition
{
    /// <summary>How long after the stage was reached ("2 days", "6 hours").</summary>
    public required string After { get; init; }

    /// <summary>What the narrator says.</summary>
    public string? Text { get; init; }

    /// <summary>A fact set on the player, so other conditions can open up.</summary>
    public Id Sets { get; init; }

    /// <summary>The world moves on: this stage's first follower is reached regardless.</summary>
    public bool Reach { get; init; }
}

/// <summary>A faith: its gods, its shrines and holy sites, and what its followers frown on.</summary>
public sealed record FaithDefinition : IDefinition
{
    public required Id Id { get; init; }

    /// <summary>"the Old Ways".</summary>
    public required string Name { get; init; }

    /// <summary>Words for it ("old ways", "the hearth").</summary>
    public IReadOnlyList<string> Nouns { get; init; } = [];

    /// <summary>What a follower is called ("hearth-keeper").</summary>
    public string Follower { get; init; } = "follower";

    /// <summary>The god or gods prayed to, for prose.</summary>
    public string? God { get; init; }

    /// <summary>What a follower says of it.</summary>
    public string? Says { get; init; }

    /// <summary>Holy sites: place ids, settlement kinds or reasons (harbour, mine) where praying needs no shrine.</summary>
    public IReadOnlyList<string> Holy { get; init; } = [];

    /// <summary>What praying at a shrine or holy site gives, stat id to amount (once a day).</summary>
    public IReadOnlyDictionary<string, double> Blessing { get; init; } = new Dictionary<string, double>();

    /// <summary>What the faithful see you do and hold against you: rumour kinds (kill, attack, insult).</summary>
    public IReadOnlyList<string> Forbids { get; init; } = [];
}

/// <summary>A faction: a clan, guild, order or crown, with friends, enemies and a long memory.</summary>
public sealed record FactionDefinition : IDefinition
{
    public required Id Id { get; init; }

    /// <summary>"the Wardens of the Crossing".</summary>
    public required string Name { get; init; }

    public IReadOnlyList<string> Nouns { get; init; } = [];

    /// <summary>What a member is called ("warden").</summary>
    public string Member { get; init; } = "member";

    /// <summary>What a member says of it.</summary>
    public string? Says { get; init; }

    /// <summary>Its faith, if it keeps one.</summary>
    public Id Faith { get; init; }

    /// <summary>Occupations whose people always belong to it (guards to the crown).</summary>
    [PackIds]
    public IReadOnlyList<string> Occupations { get; init; } = [];

    /// <summary>Factions it stands with: good deeds for one please the other.</summary>
    [PackIds]
    public IReadOnlyList<string> Allies { get; init; } = [];

    /// <summary>Factions it is at odds with: harm one and the other quietly approves.</summary>
    [PackIds]
    public IReadOnlyList<string> Rivals { get; init; } = [];

    /// <summary>How it regards a newcomer, -100 to 100.</summary>
    public double Standing { get; init; }
}

/// <summary>
/// A radiant quest template: an errand that grows from someone's ordinary problems. The slots
/// ({giver}, {item}, {count}, {reward}) are filled from the live world when they ask.
/// </summary>
public sealed record RadiantDefinition : IDefinition
{
    public required Id Id { get; init; }

    /// <summary>fetch (bring them things) or hunt (deal with a creature).</summary>
    public string Kind { get; init; } = "fetch";

    /// <summary>Occupations who might ask, by id; anyone if left out.</summary>
    [PackIds]
    public IReadOnlyList<string> Givers { get; init; } = [];

    /// <summary>
    /// What they want: item ids or groups (fetch), creature ids (hunt), or "trade" for whatever the
    /// giver's occupation buys.
    /// </summary>
    [PackIds("trade")]
    public IReadOnlyList<string> Wants { get; init; } = [];

    /// <summary>How many, as a range ("2-4").</summary>
    public string Count { get; init; } = "1";

    /// <summary>The reward as a multiple of the goods' value (fetch) or the creature's toughness (hunt).</summary>
    public double Reward { get; init; } = 1.5;

    /// <summary>How they put it.</summary>
    public required string Ask { get; init; }

    /// <summary>The journal line while it's open.</summary>
    public string? Journal { get; init; }

    /// <summary>What they say when it's done.</summary>
    public string Thanks { get; init; } = "That's grand. Here's {reward}, as promised.";

    /// <summary>How likely they are to have it on any given day, 0 to 1.</summary>
    public double Chance { get; init; } = 0.6;
}
