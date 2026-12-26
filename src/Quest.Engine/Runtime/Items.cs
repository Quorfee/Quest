using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>Property ids the engine's own behaviours use.</summary>
public static class Props
{
    public static readonly Id Lit = Id.Of("base", "lit");
    public static readonly Id Open = Id.Of("base", "open");
    public static readonly Id Worn = Id.Of("base", "worn");
    public static readonly Id Wielded = Id.Of("base", "wielded");
    public static readonly Id Fuel = Id.Of("base", "fuel");
    public static readonly Id Uses = Id.Of("base", "uses");
    public static readonly Id Proper = Id.Of("base", "proper");
    public static readonly Id PlaceKey = Id.Of("base", "place-key");
    public static readonly Id Hostile = Id.Of("base", "hostile");
    public static readonly Id Dead = Id.Of("base", "dead");
    public static readonly Id Doing = Id.Of("base", "doing");
    public static readonly Id Gathered = Id.Of("base", "gathered");

    /// <summary>An item's durability when new, so condition can be read against it.</summary>
    public static readonly Id NewDurability = Id.Of("base", "new-durability");

    /// <summary>An item's own weight, when it differs from its template's (crafted from heavier parts).</summary>
    public static readonly Id Weight = Id.Of("base", "weight");
}

/// <summary>Items: their definitions, names, weights, behaviours and where they are.</summary>
public sealed class ItemService(GameSession game)
{
    public ItemDefinition? Definition(Entity entity) =>
        entity.Template.IsEmpty ? null : game.Content.Items.GetValueOrDefault(entity.Template);

    public IReadOnlyList<string> Nouns(Entity entity)
    {
        var words = entity.Name.Split(' ');
        var definition = Definition(entity);
        return [.. (definition?.Nouns ?? []).Append(words[^1]).Distinct()];
    }

    public IReadOnlyList<string> Adjectives(Entity entity)
    {
        var words = entity.Name.Split(' ');
        var definition = Definition(entity);
        return [.. (definition?.Adjectives ?? []).Concat(words[..^1]).Distinct()];
    }

    /// <summary>"a brass lamp", "an apple", "some bread", "Aldric".</summary>
    public string Indefinite(Entity entity)
    {
        if (entity.Flag(Props.Proper))
        {
            return entity.Kind == EntityKind.Npc && !game.People.KnowsName(entity) ? game.People.Stranger(entity) : entity.Name;
        }

        var name = ConditionWord(entity) is { } word ? $"{word} {entity.Name}" : entity.Name;
        var article = Definition(entity)?.Article ?? Text.Article(name);
        return $"{article} {name}";
    }

    /// <summary>"a stick", "some straw" for one; "three sticks", "some straw" for more.</summary>
    public static string Counted(ItemDefinition definition, int count)
    {
        if (definition.Article == "some")
        {
            return $"some {definition.Name}";
        }

        return count == 1
            ? $"{definition.Article ?? Text.Article(definition.Name)} {definition.Name}"
            : $"{Text.Number(count)} {Plural(definition)}";
    }

    public static string Plural(ItemDefinition definition) =>
        definition.Plural ?? (definition.Article == "some" ? definition.Name : Text.Plural(definition.Name));

    /// <summary>
    /// Lists items, folding plain identical ones together: "a lamp, three sticks and some straw".
    /// Items with a state of their own (lit, worn, holding things) are listed one by one.
    /// </summary>
    public IReadOnlyList<string> Describe(IEnumerable<Entity> items, Func<Entity, string>? describeOne = null)
    {
        var lines = new List<string>();
        foreach (var group in items.GroupBy(i => IsPlain(i) && Definition(i) is not null ? $"{i.Template}|{i.Name}" : $"#{i.Id.Value}"))
        {
            var first = group.First();
            var count = group.Count();
            lines.Add(count > 1 || (Definition(first)?.Article == "some" && describeOne is null)
                ? Counted(Definition(first)!, count)
                : (describeOne ?? Indefinite)(first));
        }

        return lines;
    }

    private bool IsPlain(Entity item) =>
        !item.Flag(Props.Lit) && !item.Flag(Props.Worn) && !item.Flag(Props.Wielded) && !item.Flag(Props.Proper)
        && !Contents(item).Any() && item.Property(Props.Fuel) is null && item.Property(Props.Uses) is null
        && ConditionWord(item) is null;

    /// <summary>"the brass lamp", "Aldric".</summary>
    public string Definite(Entity entity) =>
        entity.Kind == EntityKind.Npc ? game.People.Called(entity)
        : entity.Flag(Props.Proper) ? entity.Name : $"the {entity.Name}";

    public bool Has(Entity entity, string behaviour) => Definition(entity)?.Behaviours.ContainsKey(behaviour) == true;

    public IReadOnlyDictionary<string, string> Parameters(Entity entity, string behaviour) =>
        Definition(entity)?.Behaviours.GetValueOrDefault(behaviour) ?? [];

    /// <summary>Things directly carried by (or inside) an entity.</summary>
    public IEnumerable<Entity> Contents(Entity holder) => game.World.ContentsOf(holder.Id).OrderBy(e => e.Id.Value);

    /// <summary>Everything carried, including inside open containers that are carried.</summary>
    public IEnumerable<Entity> AllCarried(Entity holder)
    {
        foreach (var item in Contents(holder))
        {
            yield return item;
            if (IsOpenContainer(item))
            {
                foreach (var inner in AllCarried(item))
                {
                    yield return inner;
                }
            }
        }
    }

    public bool IsCarriedBy(Entity item, Entity holder)
    {
        for (var location = item.Location; !location.IsNone; location = game.World[location].Location)
        {
            if (location == holder.Id)
            {
                return true;
            }
        }

        return false;
    }

    public bool IsContainer(Entity item) => Has(item, "container");

    public bool IsOpenContainer(Entity item) =>
        IsContainer(item) && (Parameters(item, "container").GetValueOrDefault("openable") != "true" || item.Flag(Props.Open));

    public double Weight(Entity item) =>
        (double.TryParse(item.Property(Props.Weight), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var own)
            ? own
            : Definition(item)?.Weight ?? 0)
        + Contents(item).Sum(Weight);

    /// <summary>Kilograms carried, coins included.</summary>
    public double Load(Entity holder) =>
        Contents(holder).Sum(Weight)
        + game.Stats.Catalogue.All.Where(s => s.Kind == StatKind.Coin).Sum(s => s.WeightEach * game.Stats.Value(holder.Id, s.Id));

    /// <summary>What you can carry: two and a half kilograms per point of Strength.</summary>
    public double CarryLimit(Entity holder) => 2.5 * game.Stats.Value(holder.Id, CoreStats.Strength);

    /// <summary>Items lying in a place, in a stable order.</summary>
    public IEnumerable<Entity> ItemsIn(Place place) =>
        game.World.Entities
            .Where(e => e.Kind == EntityKind.Item && e.Location.IsNone && e.Position is { } p && game.PlaceOf(p) == place && !Has(e, "door"))
            .OrderBy(e => e.Id.Value);

    public Entity Spawn(Id template, Cause cause, EntityId location = default, BlockPos? position = null)
    {
        var definition = game.Content.Get<ItemDefinition>(template);
        if (definition.Unique && game.World.Entities.FirstOrDefault(e => e.Template == template) is { } existing)
        {
            // A unique thing exists once. Asking for it again gets the one there is.
            return existing;
        }

        var item = game.Ledger.Spawn(EntityKind.Item, definition.Name, location, cause, template);
        if (position is { } p)
        {
            game.Ledger.SetPosition(item.Id, p, cause);
        }

        foreach (var (name, value) in definition.Stats)
        {
            var stat = Id.Qualify(name, "base");
            if (!game.Stats.Catalogue.Contains(stat))
            {
                continue;
            }

            var spread = definition.Vary.GetValueOrDefault(name);
            var made = spread > 0
                ? game.Stats.Catalogue[stat].Clamp(Math.Round(value + Variation.Offset(game.Seed, item.Id.Value, name, spread)))
                : value;
            game.Ledger.SetBase(item.Id, stat, made, cause);
            if (stat == CoreStats.Durability)
            {
                game.Ledger.SetProperty(item.Id, Props.NewDurability, made.ToString(System.Globalization.CultureInfo.InvariantCulture), cause);
            }
        }

        foreach (var (behaviour, parameters) in definition.Behaviours)
        {
            if (behaviour == "light-source" && parameters.TryGetValue("fuel", out var fuel))
            {
                game.Ledger.SetProperty(item.Id, Props.Fuel, fuel, cause);
            }
            else if (parameters.TryGetValue("uses", out var uses))
            {
                game.Ledger.SetProperty(item.Id, Props.Uses, uses, cause);
            }

            if (behaviour is "container" or "door" && parameters.GetValueOrDefault("open") == "true")
            {
                game.Ledger.SetFlag(item.Id, Props.Open, true, cause);
            }

            if (behaviour == "lockable" && parameters.GetValueOrDefault("locked") == "true")
            {
                game.Ledger.SetFlag(item.Id, DoorService.Locked, true, cause);
            }

            if (behaviour == "lockable" && parameters.GetValueOrDefault("owner") is { } owner)
            {
                game.Ledger.SetProperty(item.Id, DoorService.Owner, Id.Qualify(owner, template.Namespace).ToString(), cause);
            }
        }

        return item;
    }

    /// <summary>"a lamp, some bread and a rope".</summary>
    public string List(IEnumerable<Entity> items) => Text.List(Describe(items));

    /// <summary>
    /// Finishes a crafted item: its stats scaled by how well it was made, and its own weight when the
    /// recipe says it inherits from its ingredients.
    /// </summary>
    public void Finish(Entity item, double quality, double? weight, Cause cause)
    {
        if (weight is { } w && w > 0)
        {
            game.Ledger.SetProperty(item.Id, Props.Weight, Math.Round(w, 3).ToString(System.Globalization.CultureInfo.InvariantCulture), cause);
        }

        if (Math.Abs(quality - 1) < 0.001 || Definition(item) is not { } definition)
        {
            return;
        }

        foreach (var name in definition.Stats.Keys)
        {
            var stat = Id.Qualify(name, "base");
            if (!game.Stats.Catalogue.Contains(stat))
            {
                continue;
            }

            var made = game.Stats.Catalogue[stat].Clamp(Math.Round(game.Stats.Value(item.Id, stat) * quality));
            game.Ledger.SetBase(item.Id, stat, made, cause);
            if (stat == CoreStats.Durability)
            {
                game.Ledger.SetProperty(item.Id, Props.NewDurability, made.ToString(System.Globalization.CultureInfo.InvariantCulture), cause);
            }
        }
    }

    /// <summary>True for items that wear out: they have a durability when new.</summary>
    public bool Wears(Entity item) => NewDurability(item) > 0;

    private static double NewDurability(Entity item) =>
        double.TryParse(item.Property(Props.NewDurability), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0;

    /// <summary>Current durability against new, from 1 (as made) to 0 (broken). Items that don't wear are always 1.</summary>
    public double Condition(Entity item)
    {
        var made = NewDurability(item);
        return made <= 0 ? 1 : Math.Clamp(game.Stats.Value(item.Id, CoreStats.Durability) / made, 0, 1);
    }

    public bool IsBroken(Entity item) => Wears(item) && Condition(item) <= 0;

    /// <summary>A word for a worn item ("worn", "ragged", "broken"), or null while it is in good order.</summary>
    public string? ConditionWord(Entity item) => Condition(item) switch
    {
        >= 0.75 => null,
        >= 0.5 => "worn",
        >= 0.25 => "battered",
        > 0 => "nearly broken",
        _ => "broken",
    };

    /// <summary>A sentence about an item's condition for examining it, or null while it is in good order.</summary>
    public string? ConditionSentence(Entity item) => Condition(item) switch
    {
        >= 0.75 => null,
        >= 0.5 => "It shows signs of wear.",
        >= 0.25 => "It is battered and won't last for ever.",
        > 0 => "It is nearly broken.",
        _ => "It is broken.",
    };

    /// <summary>How well a worn item still performs: full at good condition, half when nearly broken.</summary>
    public double Performance(Entity item) => 0.5 + (0.5 * Math.Min(1, Condition(item) / 0.75));

    /// <summary>Wears an item down through use. Returns true if this use broke it.</summary>
    public bool Wear(Entity item, double amount, Cause cause)
    {
        if (!Wears(item) || IsBroken(item) || amount <= 0)
        {
            return false;
        }

        var hardness = game.Stats.Value(item.Id, Id.Of("base", "hardness"));
        var actual = Math.Min(game.Stats.Value(item.Id, CoreStats.Durability), amount / (1 + (hardness / 50)));
        game.Ledger.Adjust(item.Id, CoreStats.Durability, -actual, cause);
        return IsBroken(item);
    }

    /// <summary>Restores durability, never past new. Returns how much was restored.</summary>
    public double Repair(Entity item, double amount, Cause cause)
    {
        var missing = NewDurability(item) - game.Stats.Value(item.Id, CoreStats.Durability);
        var restored = Math.Min(missing, amount);
        if (restored > 0)
        {
            game.Ledger.Adjust(item.Id, CoreStats.Durability, restored, cause);
        }

        return Math.Max(0, restored);
    }

    /// <summary>
    /// Rolls a named effect range for an item in a user's hands: the range, plus or times the user's skill
    /// and attribute bonus, plus any item stat it names, scaled by the item's condition. Null if the item
    /// has no such effect.
    /// </summary>
    public double? Effect(Entity item, Entity user, string name)
    {
        if (Definition(item)?.Effects.GetValueOrDefault(name) is not { } effect)
        {
            return null;
        }

        var roll = effect.Min + (game.Random.NextDouble() * Math.Max(0, effect.Max - effect.Min));
        if (!effect.Stat.IsEmpty && game.Stats.Catalogue.Contains(effect.Stat))
        {
            roll += game.Stats.Value(item.Id, effect.Stat) / 10;
        }

        var improvement = (effect.Skill.IsEmpty ? 0 : game.Skills.Level(user.Id, effect.Skill) / 10.0)
            + (effect.Attribute.IsEmpty || !game.Stats.Catalogue.Contains(effect.Attribute) ? 0 : Math.Max(0, game.Stats.Bonus(user.Id, effect.Attribute)));
        roll = effect.Mode == EffectMode.Multiply
            ? roll * (1 + (improvement * (effect.Per ?? 0.1)))
            : roll + (improvement * (effect.Per ?? 1));
        return roll * Performance(item);
    }

}

/// <summary>
/// Per-instance variation from the seed, the thing's id and the stat, so no two bears or knives are
/// identical but the same game always makes the same ones, without disturbing the game's dice.
/// </summary>
public static class Variation
{
    /// <summary>A whole-number offset in [-spread, +spread].</summary>
    public static double Offset(int seed, long entity, string stat, double spread)
    {
        var hash = 2166136261u;
        void Mix(uint value)
        {
            for (var i = 0; i < 4; i++)
            {
                hash = (hash ^ ((value >> (i * 8)) & 0xff)) * 16777619u;
            }
        }

        Mix((uint)seed);
        Mix((uint)entity);
        Mix((uint)(entity >> 32));
        foreach (var ch in stat)
        {
            Mix(ch);
        }

        var unit = (hash % 10001) / 10000.0;
        return Math.Round(((unit * 2) - 1) * spread);
    }
}

/// <summary>Small helpers for writing English.</summary>
public static class Text
{
    /// <summary>"a", "a and b", "a, b and c".</summary>
    public static string List(IEnumerable<string> items)
    {
        var list = items.ToList();
        return list.Count switch
        {
            0 => string.Empty,
            1 => list[0],
            _ => string.Join(", ", list.Take(list.Count - 1)) + " and " + list[^1],
        };
    }

    /// <summary>"a" or "an" for a word.</summary>
    public static string Article(string word) =>
        word.Length > 0 && "aeiouAEIOU".Contains(word[0], StringComparison.Ordinal) ? "an" : "a";

    /// <summary>One to twelve in words, digits after.</summary>
    public static string Number(int n) => n is >= 0 and <= 12
        ? NumberWords[n]
        : n.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Plural by the usual English rules; "loaf of bread" pluralises "loaf".</summary>
    public static string Plural(string name)
    {
        var of = name.IndexOf(" of ", StringComparison.Ordinal);
        if (of > 0)
        {
            return Plural(name[..of]) + name[of..];
        }

        if (name.EndsWith('y') && name.Length > 1 && !"aeiou".Contains(name[^2], StringComparison.Ordinal))
        {
            return name[..^1] + "ies";
        }

        return name.EndsWith('s') || name.EndsWith('x') || name.EndsWith("ch", StringComparison.Ordinal) || name.EndsWith("sh", StringComparison.Ordinal)
            ? name + "es"
            : name + "s";
    }

    private static readonly string[] NumberWords =
        ["no", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];

    public static string Capitalise(string text) =>
        string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text[1..];

    /// <summary>Capitalises every major word: "the village green" becomes "The Village Green".</summary>
    public static string Title(string text)
    {
        var minor = new HashSet<string> { "a", "an", "the", "of", "in", "on", "at", "by", "and", "to" };
        var words = text.Split(' ');
        return string.Join(' ', words.Select((w, i) => i == 0 || !minor.Contains(w) ? Capitalise(w) : w));
    }

    public static string Sentence(string text)
    {
        var t = Capitalise(text.Trim());
        return t.Length == 0 || ".!?\"'".Contains(t[^1], StringComparison.Ordinal) ? t : t + ".";
    }
}
