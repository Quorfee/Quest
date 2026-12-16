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
            return entity.Name;
        }

        var article = Definition(entity)?.Article ?? Text.Article(entity.Name);
        return $"{article} {entity.Name}";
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
        && !Contents(item).Any() && item.Property(Props.Fuel) is null && item.Property(Props.Uses) is null;

    /// <summary>"the brass lamp", "Aldric".</summary>
    public string Definite(Entity entity) => entity.Flag(Props.Proper) ? entity.Name : $"the {entity.Name}";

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
        (Definition(item)?.Weight ?? 0) + Contents(item).Sum(Weight);

    /// <summary>Kilograms carried, coins included.</summary>
    public double Load(Entity holder) =>
        Contents(holder).Sum(Weight)
        + game.Stats.Catalogue.All.Where(s => s.Kind == StatKind.Coin).Sum(s => s.WeightEach * game.Stats.Value(holder.Id, s.Id));

    /// <summary>What you can carry: two and a half kilograms per point of Strength.</summary>
    public double CarryLimit(Entity holder) => 2.5 * game.Stats.Value(holder.Id, CoreStats.Strength);

    /// <summary>Items lying in a place, in a stable order.</summary>
    public IEnumerable<Entity> ItemsIn(Place place) =>
        game.World.Entities
            .Where(e => e.Kind == EntityKind.Item && e.Location.IsNone && e.Position is { } p && game.PlaceOf(p) == place)
            .OrderBy(e => e.Id.Value);

    public Entity Spawn(Id template, Cause cause, EntityId location = default, BlockPos? position = null)
    {
        var definition = game.Content.Get<ItemDefinition>(template);
        var item = game.Ledger.Spawn(EntityKind.Item, definition.Name, location, cause, template);
        if (position is { } p)
        {
            game.Ledger.SetPosition(item.Id, p, cause);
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

            if (behaviour == "container" && parameters.GetValueOrDefault("open") == "true")
            {
                game.Ledger.SetFlag(item.Id, Props.Open, true, cause);
            }
        }

        return item;
    }

    /// <summary>"a lamp, some bread and a rope".</summary>
    public string List(IEnumerable<Entity> items) => Text.List(Describe(items));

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
