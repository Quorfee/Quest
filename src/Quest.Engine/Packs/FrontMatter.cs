namespace Quest.Engine.Packs;

/// <summary>Splits a Markdown file into its YAML front matter and its prose body.</summary>
internal static class FrontMatter
{
    public static (string Yaml, string Body)? Split(string text)
    {
        var normalised = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        if (!normalised.StartsWith("---\n", StringComparison.Ordinal))
        {
            return null;
        }

        var end = normalised.IndexOf("\n---", 3, StringComparison.Ordinal);
        if (end < 0)
        {
            return null;
        }

        var yaml = normalised[4..(end + 1)];
        var bodyStart = normalised.IndexOf('\n', end + 1);
        var body = bodyStart < 0 ? string.Empty : normalised[(bodyStart + 1)..];
        return (yaml, body.Trim());
    }
}
