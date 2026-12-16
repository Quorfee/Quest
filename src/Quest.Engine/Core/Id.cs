using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Quest.Engine.Core;

/// <summary>
/// A namespaced identifier such as <c>base:iron-axe</c>. The namespace is the id of the
/// Quest pack that defined the thing, so two packs never clash by accident.
/// </summary>
public readonly partial record struct Id : IComparable<Id>
{
    private Id(string ns, string name)
    {
        Namespace = ns;
        Name = name;
    }

    public string Namespace { get; }

    public string Name { get; }

    public bool IsEmpty => Namespace is null;

    /// <summary>Creates an id from its parts, validating both.</summary>
    public static Id Of(string ns, string name)
    {
        if (!IsValidPart(ns))
        {
            throw new FormatException($"'{ns}' is not a valid id namespace. Use lower-case letters, digits and hyphens.");
        }

        if (!IsValidPart(name))
        {
            throw new FormatException($"'{name}' is not a valid id name. Use lower-case letters, digits and hyphens.");
        }

        return new Id(ns, name);
    }

    /// <summary>Parses a fully qualified id, <c>namespace:name</c>.</summary>
    public static Id Parse(string text) =>
        TryParse(text, out var id) ? id : throw new FormatException($"'{text}' is not a namespaced id (expected 'pack:name').");

    public static bool TryParse([NotNullWhen(true)] string? text, out Id id)
    {
        id = default;
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0 || colon != text.LastIndexOf(':'))
        {
            return false;
        }

        var ns = text[..colon];
        var name = text[(colon + 1)..];
        if (!IsValidPart(ns) || !IsValidPart(name))
        {
            return false;
        }

        id = new Id(ns, name);
        return true;
    }

    /// <summary>
    /// Parses <paramref name="text"/>, putting it in <paramref name="defaultNamespace"/> when it has no namespace.
    /// </summary>
    public static Id Qualify(string text, string defaultNamespace)
    {
        ArgumentException.ThrowIfNullOrEmpty(text);
        return text.Contains(':', StringComparison.Ordinal) ? Parse(text) : Of(defaultNamespace, text);
    }

    public static bool IsValidPart([NotNullWhen(true)] string? part) => part is not null && PartPattern().IsMatch(part);

    public int CompareTo(Id other)
    {
        var byNamespace = string.CompareOrdinal(Namespace, other.Namespace);
        return byNamespace != 0 ? byNamespace : string.CompareOrdinal(Name, other.Name);
    }

    public override string ToString() => IsEmpty ? string.Empty : $"{Namespace}:{Name}";

    public static bool operator <(Id left, Id right) => left.CompareTo(right) < 0;

    public static bool operator >(Id left, Id right) => left.CompareTo(right) > 0;

    public static bool operator <=(Id left, Id right) => left.CompareTo(right) <= 0;

    public static bool operator >=(Id left, Id right) => left.CompareTo(right) >= 0;

    [GeneratedRegex("^[a-z0-9][a-z0-9-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex PartPattern();
}
