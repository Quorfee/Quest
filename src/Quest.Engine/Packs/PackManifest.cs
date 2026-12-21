using System.Globalization;

namespace Quest.Engine.Packs;

/// <summary>A three-part pack version, compared numerically.</summary>
public readonly record struct PackVersion(int Major, int Minor, int Patch) : IComparable<PackVersion>
{
    public static PackVersion Parse(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var parts = text.Trim().Split('.');
        if (parts.Length is < 1 or > 3 || !parts.All(p => int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out _)))
        {
            throw new FormatException($"'{text}' is not a version (expected major.minor.patch).");
        }

        int Part(int i) => i < parts.Length ? int.Parse(parts[i], CultureInfo.InvariantCulture) : 0;
        return new(Part(0), Part(1), Part(2));
    }

    public int CompareTo(PackVersion other) =>
        (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));

    public override string ToString() => $"{Major}.{Minor}.{Patch}";

    public static bool operator <(PackVersion left, PackVersion right) => left.CompareTo(right) < 0;

    public static bool operator >(PackVersion left, PackVersion right) => left.CompareTo(right) > 0;

    public static bool operator <=(PackVersion left, PackVersion right) => left.CompareTo(right) <= 0;

    public static bool operator >=(PackVersion left, PackVersion right) => left.CompareTo(right) >= 0;
}

/// <summary>
/// A dependency's version rule: <c>*</c> (any), <c>&gt;=1.2</c> (at least), or <c>1.2</c>
/// (at least 1.2 with the same major version).
/// </summary>
public sealed record VersionRequirement(string Text)
{
    public bool IsSatisfiedBy(PackVersion version)
    {
        var text = Text.Trim();
        if (text is "" or "*")
        {
            return true;
        }

        if (text.StartsWith(">=", StringComparison.Ordinal))
        {
            return version >= PackVersion.Parse(text[2..]);
        }

        var wanted = PackVersion.Parse(text);
        return version.Major == wanted.Major && version >= wanted;
    }

    public override string ToString() => Text;
}

/// <summary>The <c>pack.yaml</c> file at the root of every pack.</summary>
public sealed record PackManifest
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public required PackVersion Version { get; init; }

    public string? Description { get; init; }

    /// <summary>Pack id to version requirement.</summary>
    public IReadOnlyDictionary<string, VersionRequirement> Depends { get; init; } = new Dictionary<string, VersionRequirement>();

    /// <summary>Story settings (start place, combat and save handlers, title). Later packs win.</summary>
    public IReadOnlyDictionary<string, string> Settings { get; init; } = new Dictionary<string, string>();

    /// <summary>The folder the pack was loaded from, when it came from disk: where its pictures and sounds are.</summary>
    public string? Folder { get; init; }

    public override string ToString() => $"{Id} {Version}";
}
