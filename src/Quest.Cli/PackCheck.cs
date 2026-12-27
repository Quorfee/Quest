using Quest.Engine.Packs;

namespace Quest.Cli;

/// <summary>The pack validator: <c>quest --check my-pack</c>.</summary>
internal static class PackCheck
{
    /// <summary>Checks a pack and writes what it found. Returns 0 if the pack works, 1 if it doesn't, 2 if there's no such pack.</summary>
    public static int Run(IReadOnlyList<IPackSource> installed, string pack, TextWriter output)
    {
        var id = pack;
        if (File.Exists(Path.Combine(pack, PackLoader.ManifestFile)))
        {
            var source = new DirectoryPackSource(pack);
            if (PackLoader.ReadManifest(source) is { } manifest)
            {
                // The folder named is the one to check, even when a copy is installed.
                id = manifest.Id;
                installed = [.. installed.Where(p => PackLoader.ReadManifest(p)?.Id != id), source];
            }
            else
            {
                // Loading says what is wrong with the manifest.
                installed = [source];
            }
        }
        else if (installed.All(p => PackLoader.ReadManifest(p)?.Id != pack))
        {
            output.WriteLine(Directory.Exists(pack)
                ? $"There's no {PackLoader.ManifestFile} in {Path.GetFullPath(pack)}."
                : $"There's no folder or installed pack called '{pack}'.");
            return 2;
        }

        var report = PackChecker.Check(installed, id);
        output.WriteLine(report.Contents.Count > 0 ? $"{report.Pack}: {string.Join(", ", report.Contents)}" : report.Pack);
        Write(output, "Errors", report.Errors);
        Write(output, "Warnings", report.Warnings);
        output.WriteLine();
        output.WriteLine((report.Ok, report.Warnings.Count, report.Played) switch
        {
            (false, _, _) => "The pack won't work until the errors are put right.",
            (true, 0, true) => "No problems found. The story starts and plays.",
            (true, 0, false) => "No problems found.",
            (true, _, true) => "The story starts and plays, but look at the warnings.",
            (true, _, false) => "The pack loads, but look at the warnings.",
        });
        return report.Ok ? 0 : 1;
    }

    private static void Write(TextWriter output, string title, IReadOnlyList<string> lines)
    {
        if (lines.Count == 0)
        {
            return;
        }

        output.WriteLine();
        output.WriteLine($"{title}:");
        foreach (var line in lines)
        {
            output.WriteLine($" - {line}");
        }
    }
}
