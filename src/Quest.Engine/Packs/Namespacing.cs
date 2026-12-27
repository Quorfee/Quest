using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using Quest.Engine.Core;

namespace Quest.Engine.Packs;

/// <summary>
/// Marks a field of names (a list, or a map's keys) as ids of other definitions, where bare names belong
/// to the pack that writes them. Fields typed <see cref="Id"/> need no marking.
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class PackIdsAttribute(params string[] except) : Attribute
{
    /// <summary>Words with a meaning of their own, such as "any", which aren't ids.</summary>
    public IReadOnlyList<string> Except { get; } = except;
}

/// <summary>
/// Writes out bare ids in full in raw pack data, so that what one pack wrote still means the same
/// thing once it is merged into another pack's definition, or inherited by one.
/// </summary>
internal static partial class Namespacing
{
    /// <summary>Behaviour parameters that name definitions.</summary>
    private static readonly HashSet<(string Behaviour, string Parameter)> BehaviourIds =
        [("lockable", "key"), ("lockable", "owner"), ("repairable", "needs"), ("herb", "virtue")];

    public static void Qualify(Dictionary<object, object?> data, Type type, string pack)
    {
        var fields = type.GetProperties().Where(p => p.CanWrite && p.Name != "Id").ToDictionary(p => Hyphenated(p.Name), StringComparer.Ordinal);
        foreach (var key in data.Keys.ToList())
        {
            // "+loot" and "-loot" add to and take from the field.
            if (key is not string name || !fields.TryGetValue(name.TrimStart('+', '-'), out var field) || data[key] is not { } value)
            {
                continue;
            }

            if (field.GetCustomAttribute<PackIdsAttribute>() is { } marked)
            {
                data[key] = value switch
                {
                    Dictionary<object, object?> map => map.ToDictionary(kv => (object)Full(kv.Key, pack, marked.Except)!, kv => kv.Value),
                    List<object?> list => list.Select(item => Full(item, pack, marked.Except)).ToList(),
                    _ => Full(value, pack, marked.Except),
                };
            }
            else if (name.TrimStart('+', '-') == "behaviours" && value is Dictionary<object, object?> behaviours)
            {
                foreach (var (behaviour, parameters) in behaviours)
                {
                    foreach (var parameter in (parameters as Dictionary<object, object?>)?.Keys.ToList() ?? [])
                    {
                        if (BehaviourIds.Contains(($"{behaviour}", $"{parameter}")))
                        {
                            ((Dictionary<object, object?>)parameters!)[parameter] = Full(((Dictionary<object, object?>)parameters)[parameter], pack, []);
                        }
                    }
                }
            }
            else
            {
                data[key] = Within(value, field.PropertyType, pack);
            }
        }
    }

    private static object? Within(object? value, Type type, string pack)
    {
        if (type == typeof(Id))
        {
            return Full(value, pack, []);
        }

        switch (value)
        {
            case List<object?> list when type.IsGenericType:
                return list.Select(item => Within(item, type.GetGenericArguments()[^1], pack)).ToList();
            case Dictionary<object, object?> map when typeof(IEnumerable).IsAssignableFrom(type) && type.IsGenericType:
                return map.ToDictionary(kv => kv.Key, kv => Within(kv.Value, type.GetGenericArguments()[^1], pack));
            case Dictionary<object, object?> nested when type.Namespace?.StartsWith("Quest.", StringComparison.Ordinal) == true:
                Qualify(nested, type, pack);
                return nested;
            default:
                return value;
        }
    }

    private static object? Full(object? value, string pack, IReadOnlyList<string> except) =>
        value is string text && Id.IsValidPart(text.Trim()) && !except.Contains(text) ? $"{pack}:{text.Trim()}" : value;

    internal static string Hyphenated(string name) => WordStart().Replace(name, "-$0").ToLowerInvariant();

    [GeneratedRegex("(?<=.)[A-Z]")]
    private static partial Regex WordStart();
}
