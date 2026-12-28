using System.Globalization;
using Quest.Engine.Core;

namespace Quest.Engine.Packs;

/// <summary>
/// Template groups and variants: a definition can say <c>like: bear</c> to start from another
/// definition of the same kind, and <c>abstract: true</c> to be a group that is never spawned or
/// made directly. Variants are resolved on the merged raw data, after every pack has added,
/// extended and overridden, so a later pack's change to <c>base:bear</c> reaches every bear.
/// </summary>
/// <remarks>
/// Inheritance rules, field by field:
/// <list type="bullet">
/// <item>Maps (stats, behaviours and their parameters) merge key by key.</item>
/// <item>A key set to <c>~</c> (null) removes what the parent had, e.g. <c>behaviours: { edible: ~ }</c>.</item>
/// <item>Lists and plain values replace the parent's. <c>+nouns: [loaf]</c> adds to the parent's list
/// instead, and <c>-habitat: [moor]</c> takes things out of it.</item>
/// <item>Where the parent has a number, <c>+2</c> adds to it (<c>+-2</c> takes away) and <c>x1.2</c>
/// scales it. A plain number, negative or not, replaces it, and <c>=+2</c> sets it outright.</item>
/// </list>
/// </remarks>
public static partial class PackLoader
{
    private const string LikeKey = "like";
    private const string AbstractKey = "abstract";

    private sealed record Family(Dictionary<object, object?> Data, bool Abstract, IReadOnlyList<Id> Lineage)
    {
        /// <summary>A group given a name from its id, which its variants should not inherit.</summary>
        public bool NamedFromId { get; set; }
    }

    private static Dictionary<(ContentKind Kind, Id Id), Family> ResolveVariants(
        Dictionary<(ContentKind Kind, Id Id), RawEntry> entries,
        List<string> errors)
    {
        var resolved = new Dictionary<(ContentKind, Id), Family>();
        var visiting = new List<Id>();

        Family? Resolve(RawEntry entry)
        {
            if (resolved.TryGetValue((entry.Kind, entry.Id), out var done))
            {
                return done;
            }

            if (visiting.Contains(entry.Id))
            {
                var loop = visiting.Skip(visiting.IndexOf(entry.Id)).Append(entry.Id);
                errors.Add($"{entry.File}: {entry.Kind.Singular} '{entry.Id}' is like itself through {string.Join(" > ", loop)}.");
                return null;
            }

            var data = entry.Data;
            var isAbstract = data.GetValueOrDefault(AbstractKey)?.ToString() is { } flag
                && bool.TryParse(flag, out var parsed) && parsed;
            Family family;
            if (data.GetValueOrDefault(LikeKey)?.ToString() is not { Length: > 0 } like)
            {
                var own = new Dictionary<object, object?>();
                Inherit(own, Strip(Clone(data)), entry, errors);
                family = new Family(own, isAbstract, []);
            }
            else
            {
                Id parentId;
                try
                {
                    parentId = Id.Qualify(like, entry.Id.Namespace);
                }
                catch (FormatException ex)
                {
                    errors.Add($"{entry.File}: {ex.Message}");
                    return null;
                }

                if (!entries.TryGetValue((entry.Kind, parentId), out var parentEntry))
                {
                    errors.Add($"{entry.File}: {entry.Kind.Singular} '{entry.Id}' is like '{parentId}', which no loaded pack defines.");
                    return null;
                }

                visiting.Add(entry.Id);
                var parent = Resolve(parentEntry);
                visiting.RemoveAt(visiting.Count - 1);
                if (parent is null)
                {
                    return null;
                }

                var merged = Clone(parent.Data);
                if (parentId.Namespace != entry.Id.Namespace)
                {
                    Namespacing.Qualify(merged, entry.Kind.Type, parentId.Namespace);
                }

                if (parent.NamedFromId)
                {
                    merged.Remove("name");
                }

                Inherit(merged, Strip(Clone(data)), entry, errors);
                family = new Family(merged, isAbstract, [parentId, .. parent.Lineage]);
            }

            if (family.Abstract && !family.Data.ContainsKey("name") && entry.Kind.Type.GetProperty("Name") is not null)
            {
                family.Data["name"] = entry.Id.Name.Replace('-', ' ');
                family.NamedFromId = true;
            }

            family.Data["id"] = entry.Id.ToString();
            resolved[(entry.Kind, entry.Id)] = family;
            return family;
        }

        foreach (var entry in entries.Values)
        {
            Resolve(entry);
        }

        return resolved;
    }

    private static Dictionary<object, object?> Strip(Dictionary<object, object?> data)
    {
        data.Remove(LikeKey);
        data.Remove(AbstractKey);
        return data;
    }

    /// <summary>Applies a variant's own fields over its parent's resolved fields.</summary>
    private static void Inherit(Dictionary<object, object?> target, Dictionary<object, object?> variant, RawEntry entry, List<string> errors)
    {
        foreach (var (key, value) in variant)
        {
            if (value is null)
            {
                target.Remove(key);
                continue;
            }

            if (key is string name && name.Length > 1 && name[0] is '+' or '-')
            {
                var field = name[1..];
                var items = value as List<object?> ?? [value];
                var list = target.GetValueOrDefault(field) as List<object?> ?? [];
                if (name[0] == '+')
                {
                    list.AddRange(items.Where(item => !list.Contains(item)));
                }
                else
                {
                    list.RemoveAll(items.Contains);
                }

                target[field] = list;
                continue;
            }

            switch (target.GetValueOrDefault(key), value)
            {
                case (Dictionary<object, object?> a, Dictionary<object, object?> b):
                    Inherit(a, b, entry, errors);
                    break;
                case (string a, string b) when Relative(a, b, out var result, out var problem):
                    if (problem is not null)
                    {
                        errors.Add($"{entry.File}: {entry.Kind.Singular} '{entry.Id}' field '{key}': {problem}");
                    }

                    target[key] = result;
                    break;
                case (_, string b) when b.StartsWith('='):
                    target[key] = b[1..];
                    break;
                default:
                    target[key] = value;
                    break;
            }
        }
    }

    /// <summary>Works out <c>+2</c>, <c>-2</c> and <c>x1.2</c> against a parent number.</summary>
    private static bool Relative(string parent, string change, out string result, out string? problem)
    {
        result = change;
        problem = null;
        if (!double.TryParse(parent, NumberStyles.Float, CultureInfo.InvariantCulture, out var basis))
        {
            return false;
        }

        if (change.StartsWith('='))
        {
            result = change[1..];
            return true;
        }

        var scale = change.StartsWith('x') || change.StartsWith('×');
        if (!scale && !change.StartsWith('+'))
        {
            return false;
        }

        var number = change[1..];
        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount))
        {
            problem = $"'{change}' is not a number to adjust {parent} by.";
            return true;
        }

        var value = scale ? basis * amount : basis + amount;
        result = Math.Round(value, 6).ToString(CultureInfo.InvariantCulture);
        return true;
    }

    private static Dictionary<object, object?> Clone(Dictionary<object, object?> data) =>
        data.ToDictionary(kv => kv.Key, kv => CloneValue(kv.Value));

    private static object? CloneValue(object? value) => value switch
    {
        Dictionary<object, object?> map => Clone(map),
        List<object?> list => list.Select(CloneValue).ToList(),
        _ => value,
    };
}
