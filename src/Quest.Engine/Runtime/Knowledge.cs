using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;

namespace Quest.Engine.Runtime;

/// <summary>
/// Knowledge seeded per playthrough: which plant has which virtue, and the words of the language of
/// magic. Both are dealt out from the seed by rules (related plants share tendencies, looks hint at
/// use; words follow the island's sounds), so a new game means learning afresh. What the player
/// believes is kept as ledger facts, and books can be wrong.
/// </summary>
public sealed class Knowledge(GameSession game)
{
    private static readonly Id Herbalism = Id.Of("base", "herbalism");

    private Dictionary<Id, VirtueDefinition>? _virtues;
    private Dictionary<Id, string>? _words;

    /// <summary>The plants: items with the <c>herb</c> behaviour.</summary>
    public IEnumerable<ItemDefinition> Herbs =>
        game.Content.Items.Values.Where(i => i.Behaviours.ContainsKey("herb")).OrderBy(i => i.Id);

    /// <summary>Whether the story deals this kind of knowledge out per seed (setting <c>seeded-knowledge</c>).</summary>
    public bool Seeded(string kind) =>
        (game.Content.Setting("seeded-knowledge") ?? "herbs words").Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Contains(kind);

    public static string FamilyOf(ItemDefinition herb) => Param(herb, "family") ?? herb.Id.Name;

    public static IReadOnlyList<string> HintsOf(ItemDefinition herb) =>
        (Param(herb, "hints") ?? string.Empty).Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The virtue a plant truly has in this game.</summary>
    public VirtueDefinition? VirtueOf(Id herb) => Virtues().GetValueOrDefault(herb);

    // Herbs.

    /// <summary>What the player believes a plant does, or null if they don't know.</summary>
    public VirtueDefinition? Believed(Entity who, Id herb) =>
        game.World.Fact(new FactKey(HerbFact(herb), who.Id)) is { } id && Id.TryParse(id, out var virtue)
            ? game.Content.Virtues.GetValueOrDefault(virtue)
            : null;

    /// <summary>Records what someone now believes a plant does. Returns false if they already believed it.</summary>
    public bool Learn(Entity who, Id herb, VirtueDefinition virtue, Cause cause)
    {
        if (Believed(who, herb)?.Id == virtue.Id)
        {
            return false;
        }

        game.Ledger.SetFact(new FactKey(HerbFact(herb), who.Id), virtue.Id.ToString(), cause);
        return true;
    }

    /// <summary>A plant's name for the journal: "yarrow".</summary>
    public string HerbName(Id herb) => game.Content.Items.GetValueOrDefault(herb)?.Name ?? herb.Name;

    /// <summary>A hint from what the player knows of a plant's kin: "Plants of the yarrow kind you know of ease wounds."</summary>
    public string? KinHint(Entity who, ItemDefinition herb)
    {
        var family = FamilyOf(herb);
        var kin = Herbs.Where(h => h.Id != herb.Id && FamilyOf(h) == family && Believed(who, h.Id) is not null).ToList();
        if (kin.Count == 0)
        {
            return null;
        }

        var common = kin.GroupBy(k => Believed(who, k.Id)!.Id).OrderByDescending(g => g.Count()).First();
        var virtue = game.Content.Virtues[common.Key];
        return $"Its kin, {Text.List(common.Select(k => k.Name))}, {(common.Count() == 1 ? "has" : "have")} the virtue of {virtue.Name}; perhaps it does too.";
    }

    /// <summary>A plant someone knows nothing of yet, if there is one.</summary>
    public ItemDefinition? UnknownHerb(Entity who, Random random)
    {
        var unknown = Herbs.Where(h => Believed(who, h.Id) is null).ToList();
        return unknown.Count == 0 ? null : unknown[random.Next(unknown.Count)];
    }

    // Words.

    /// <summary>The word for a concept in this game's language of magic.</summary>
    public string WordFor(Id concept) => Words().GetValueOrDefault(concept) ?? concept.Name;

    /// <summary>The concept a word means, if it is a word of the language.</summary>
    public SpellConceptDefinition? Meaning(string word) =>
        Words().FirstOrDefault(w => string.Equals(w.Value, word, StringComparison.OrdinalIgnoreCase)) is { Key.IsEmpty: false } found
            ? game.Content.SpellConcepts[found.Key]
            : null;

    /// <summary>The word the player believes means a concept, or null.</summary>
    public string? BelievedWord(Entity who, Id concept) => game.World.Fact(new FactKey(WordFact(concept), who.Id));

    /// <summary>What the player believes a word means, from the words they have learned.</summary>
    public SpellConceptDefinition? BelievedMeaning(Entity who, string word) =>
        game.Content.SpellConcepts.Values.FirstOrDefault(c => string.Equals(BelievedWord(who, c.Id), word, StringComparison.OrdinalIgnoreCase));

    public bool LearnWord(Entity who, Id concept, string word, Cause cause)
    {
        if (BelievedWord(who, concept) == word)
        {
            return false;
        }

        game.Ledger.SetFact(new FactKey(WordFact(concept), who.Id), word, cause);
        return true;
    }

    public SpellConceptDefinition? UnknownConcept(Entity who, Random random)
    {
        var unknown = game.Content.SpellConcepts.Values.OrderBy(c => c.Id).Where(c => BelievedWord(who, c.Id) is null).ToList();
        return unknown.Count == 0 ? null : unknown[random.Next(unknown.Count)];
    }

    /// <summary>
    /// Teaches one thing of a kind (herbs or words): true with the given accuracy, otherwise a
    /// plausible mistake. Returns the line to tell the player, or null if there is nothing left to learn.
    /// </summary>
    public string? TeachOne(Entity who, string kind, double accuracy, Cause cause)
    {
        var random = game.Random;
        var right = random.NextDouble() < accuracy;
        if (kind == "herbs" && UnknownHerb(who, random) is { } herb && VirtueOf(herb.Id) is { } truth)
        {
            var virtues = game.Content.Virtues.Values.OrderBy(v => v.Id).ToList();
            var taught = right || virtues.Count < 2 ? truth : virtues.Where(v => v != truth).ElementAt(random.Next(virtues.Count - 1));
            Learn(who, herb.Id, taught, cause);
            return $"{Text.Capitalise(herb.Name)} {taught.Effect}.";
        }

        if (kind == "words" && UnknownConcept(who, random) is { } concept)
        {
            var word = WordFor(concept.Id);
            if (!right)
            {
                var others = game.Content.SpellConcepts.Keys.Where(k => k != concept.Id).OrderBy(k => k).ToList();
                word = others.Count == 0 ? word : WordFor(others[random.Next(others.Count)]);
            }

            LearnWord(who, concept.Id, word, cause);
            return $"\"{Text.Capitalise(word)}\" means {concept.Name}.";
        }

        return null;
    }

    /// <summary>The journal's notes: plants and words the player believes they know.</summary>
    public IEnumerable<string> Notes(Entity who)
    {
        var herbs = Herbs.Select(h => (Herb: h, Virtue: Believed(who, h.Id))).Where(x => x.Virtue is not null).ToList();
        if (herbs.Count > 0)
        {
            yield return "Herbs: " + string.Join("; ", herbs.Select(x => $"{x.Herb.Name} {x.Virtue!.Effect}")) + ".";
        }

        var words = game.Content.SpellConcepts.Values.OrderBy(c => c.Kind, StringComparer.Ordinal).ThenBy(c => c.Id)
            .Select(c => (Concept: c, Word: BelievedWord(who, c.Id))).Where(x => x.Word is not null).ToList();
        if (words.Count > 0)
        {
            yield return "Words of power: " + string.Join("; ", words.Select(x => $"{x.Word} ({x.Concept.Name})")) + ".";
        }
    }

    /// <summary>How much more a reading or tasting reveals: herbalism or lore, and the insight perk bonus.</summary>
    public int Insight(Entity who, Id skill) =>
        (game.Content.Skills.ContainsKey(skill) ? game.Skills.Level(who.Id, skill) / 15 : 0) + (int)game.Perks.Bonus(who.Id, "insight");

    private static Id HerbFact(Id herb) => Id.Of("base", $"knows-herb-{herb.Namespace}-{herb.Name}");

    private static Id WordFact(Id concept) => Id.Of("base", $"knows-word-{concept.Namespace}-{concept.Name}");

    private static string? Param(ItemDefinition item, string key) =>
        item.Behaviours.GetValueOrDefault("herb")?.GetValueOrDefault(key);

    /// <summary>
    /// Deals out the virtues. Each family of plants draws a leaning, weighted by how its members look;
    /// most members share it, the rest follow their own looks. Plants that name a virtue keep it.
    /// </summary>
    private Dictionary<Id, VirtueDefinition> Virtues()
    {
        if (_virtues is not null)
        {
            return _virtues;
        }

        var virtues = game.Content.Virtues.Values.OrderBy(v => v.Id).ToList();
        _virtues = [];
        if (virtues.Count == 0)
        {
            return _virtues;
        }

        var seed = Seeded("herbs") ? game.Seed : 0;
        var random = new Random(unchecked((seed * 7919) + 104729));
        var herbs = Herbs.ToList();
        var leanings = new Dictionary<string, VirtueDefinition>(StringComparer.Ordinal);
        foreach (var family in herbs.GroupBy(FamilyOf).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            leanings[family.Key] = Pick(virtues, family.SelectMany(HintsOf).ToList(), random);
        }

        foreach (var herb in herbs)
        {
            if (Param(herb, "virtue") is { } canon && game.Content.Virtues.GetValueOrDefault(Id.Qualify(canon, herb.Id.Namespace)) is { } fixedVirtue)
            {
                _virtues[herb.Id] = fixedVirtue;
                continue;
            }

            _virtues[herb.Id] = random.NextDouble() < 0.65 ? leanings[FamilyOf(herb)] : Pick(virtues, HintsOf(herb), random);
        }

        return _virtues;
    }

    private static VirtueDefinition Pick(List<VirtueDefinition> virtues, IReadOnlyList<string> hints, Random random)
    {
        var weights = virtues.Select(v => 1.0 + (3 * v.Hints.Count(hints.Contains))).ToList();
        var roll = random.NextDouble() * weights.Sum();
        for (var i = 0; i < virtues.Count; i++)
        {
            roll -= weights[i];
            if (roll <= 0)
            {
                return virtues[i];
            }
        }

        return virtues[^1];
    }

    /// <summary>
    /// Makes the language: a short word for every concept, built from the sounds of the island's
    /// people (setting <c>magic-culture</c>, else the first culture), all different.
    /// </summary>
    private Dictionary<Id, string> Words()
    {
        if (_words is not null)
        {
            return _words;
        }

        var culture = game.Content.Setting("magic-culture") is { } named
            ? game.Content.Cultures.GetValueOrDefault(Id.Qualify(named, game.StoryId))
            : game.Content.Cultures.Values.OrderBy(c => c.Id).FirstOrDefault();
        List<string> starts = culture is { NameStarts.Count: > 0 } ? [.. culture.NameStarts] : ["ka", "vel", "or", "thu", "mir", "sa", "dun", "el", "gor", "ny"];
        List<string> ends = culture is { NameEnds.Count: > 0 } ? [.. culture.NameEnds] : ["a", "en", "is", "oth", "ul", "ar", "e", "un"];
        var seed = Seeded("words") ? game.Seed : 0;
        var random = new Random(unchecked((seed * 6007) + 31337));
        _words = [];
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var concept in game.Content.SpellConcepts.Values.OrderBy(c => c.Id))
        {
            if (concept.Word is { } canon)
            {
                _words[concept.Id] = canon.ToLowerInvariant();
                used.Add(_words[concept.Id]);
            }
        }

        foreach (var concept in game.Content.SpellConcepts.Values.OrderBy(c => c.Id).Where(c => c.Word is null))
        {
            string word;
            var tries = 0;
            do
            {
                var start = Letters(starts[random.Next(starts.Count)]);
                var end = Letters(ends[random.Next(ends.Count)]);
                word = random.NextDouble() < 0.5 || start.Length >= 4 ? start + (end.Length > 0 && IsVowel(end[0]) == IsVowel(start[^1]) ? end[1..] : end) : start;
                if (word.Length < 2)
                {
                    word += end;
                }

                tries++;
            }
            while ((used.Contains(word) || game.Lexicon.TryVerb(word, out _) || word.Length > 8) && tries < 50);

            if (used.Contains(word))
            {
                word += used.Count.ToString(CultureInfo.InvariantCulture);
            }

            used.Add(word);
            _words[concept.Id] = word;
        }

        return _words;
    }

    private static string Letters(string text) => new([.. text.ToLowerInvariant().Where(char.IsLetter)]);

    private static bool IsVowel(char c) => "aeiouy".Contains(c, StringComparison.Ordinal);
}
