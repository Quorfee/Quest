using Quest.Engine.Runtime;

namespace Quest.Cli;

/// <summary>
/// Writes game output to a terminal in a 1980s style: wrapped text, place names in capitals and
/// bold, a little colour for errors and notices. Plain mode drops every escape code.
/// </summary>
internal sealed class Renderer(TextWriter output, bool plain, Func<int> width)
{
    private const string Reset = "\u001b[0m";

    public void Write(GameOutput result)
    {
        foreach (var block in result.Blocks.Where(b => b.Text.Length > 0))
        {
            Write(block);
        }
    }

    public void Write(OutputBlock block)
    {
        var text = block.Kind switch
        {
            OutputKind.Title => block.Text.ToUpperInvariant(),
            _ => block.Text,
        };
        var style = plain ? string.Empty : Style(block.Kind);
        output.WriteLine();
        foreach (var line in TextWrapper.Wrap(text, width() - 1))
        {
            output.WriteLine(style.Length > 0 && line.Length > 0 ? style + line + Reset : line);
        }
    }

    public void Prompt() => output.Write(plain ? "\n> " : "\n\u001b[1m>\u001b[0m ");

    private static string Style(OutputKind kind) => kind switch
    {
        OutputKind.Title => "\u001b[1;33m",
        OutputKind.Heading => "\u001b[1;36m",
        OutputKind.Error => "\u001b[31m",
        OutputKind.Question => "\u001b[33m",
        OutputKind.Notice => "\u001b[2;3m",
        OutputKind.Score => "\u001b[32m",
        _ => string.Empty,
    };
}
