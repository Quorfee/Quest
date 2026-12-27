using Quest.Engine.Packs;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Packs;

public class PackCheckerTests
{
    private const string Region = """
        regions:
          - { id: field, name: a field, width: 32, depth: 32, start: "10,10" }
        """;

    private const string Field = """
        places:
          - { id: field, name: the field, bounds: "4,4 - 20,20" }
        """;

    /// <summary>Checks a story of one field, with the files given, on top of the real base pack.</summary>
    private static PackReport Check(string settings, params (string Path, string Text)[] files)
    {
        var all = new Dictionary<string, string>
        {
            ["pack.yaml"] = $"id: tale\nname: Tale\nversion: 1.0.0\ndepends: {{ base: '*' }}\nsettings: {{ title: Tale, region: tale:field{settings} }}",
            ["region.yaml"] = Region,
            ["places.yaml"] = Field,
        };
        foreach (var (path, text) in files)
        {
            all[path] = text;
        }

        return PackChecker.Check([new DirectoryPackSource(Path.Combine(Repo.Packs, "base")), new InMemoryPackSource("tale", all)], "tale");
    }

    public static TheoryData<string, string> Shipped() => new()
    {
        { "packs", "base" }, { "packs", "brackenford" }, { "packs", "isle" }, { "packs", "oath" },
        { "examples", "lighthouse" }, { "examples", "wilder-isle" },
    };

    [Theory]
    [MemberData(nameof(Shipped))]
    public void The_packs_and_examples_we_ship_have_nothing_wrong_with_them(string folder, string id)
    {
        IPackSource[] packs = [.. DirectoryPackSource.FindAll(Repo.Packs), .. DirectoryPackSource.FindAll(Path.Combine(Repo.Root, "examples"))];

        var report = PackChecker.Check(packs, id);

        Assert.Empty(report.Errors);
        Assert.Empty(report.Warnings);
        Assert.Equal(id != "base", report.Played);
        Assert.True(Directory.Exists(Path.Combine(Repo.Root, folder, id)));
    }

    [Fact]
    public void A_small_sound_story_is_started_and_has_no_problems()
    {
        var report = Check(string.Empty);

        Assert.Empty(report.Errors);
        Assert.Empty(report.Warnings);
        Assert.True(report.Played);
        Assert.Equal(["1 place", "1 region"], report.Contents);
    }

    [Theory]
    [InlineData("items: [ { id: hat, name: hat, behaviours: { wearble: {} } } ]", "Did you mean 'wearable'?")]
    [InlineData("items: [ { id: hat, nmae: hat, name: hat } ]", "there is no field 'nmae'. Did you mean 'name'?")]
    [InlineData("items: [ { id: hat } ]", "it needs 'name'")]
    [InlineData("itmes: [ { id: hat, name: hat } ]", "Did you mean 'items'?")]
    [InlineData("recipes: [ { id: hat, makes: club, needs: { base:log: 1 } } ]", "Did you mean 'base:club'?")]
    [InlineData("verbs: [ { id: sing, words: [sing] } ]", "not new actions")]
    [InlineData("quests: [ { id: q, name: Q, stages: [ { id: a, when: [ { has: crown } ] } ] } ]", "'has: crown'")]
    [InlineData("quests: [ { id: q, name: Q, stages: [ { id: a, when: [ { in: fiel } ] } ] } ]", "Did you mean 'tale:field'?")]
    [InlineData("quests: [ { id: q, name: Q, roles: { king: {} }, stages: [ { id: a } ] } ]", "'roles: [king]', and no NPC has it")]
    [InlineData("quests: [ { id: q, name: Q, stages: [ { id: a, ends: true }, { id: a } ] } ]", "more than one stage called 'a'")]
    public void Mistakes_that_would_break_the_pack_are_errors(string yaml, string expected)
    {
        var report = Check(string.Empty, ("extra.yaml", yaml));

        Assert.False(report.Ok);
        Assert.Contains(report.Errors, e => e.Contains(expected, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(", combat: base:chess", "combat 'base:chess' isn't one the engine has")]
    [InlineData(", weather: mist", "write it in full, such as 'base:mist'")]
    [InlineData(", survival: brutl", "Did you mean 'base:brutal'?")]
    [InlineData(", start: feild", "Did you mean 'tale:field'?")]
    [InlineData(", max-score: lots", "isn't a number")]
    public void Settings_that_name_nothing_are_errors(string setting, string expected) =>
        Assert.Contains(Check(setting).Errors, e => e.Contains(expected, StringComparison.Ordinal));

    [Theory]
    [InlineData("items: [ { id: hat, name: hat } ]", "'tale:hat' is never found")]
    [InlineData("creatures: [ { id: newt, name: newt } ]", "'tale:newt' never turns up")]
    [InlineData("places: [ { id: moon, name: the moon } ]", "'tale:moon' is never in the world")]
    [InlineData("places: [ { id: far, name: far, bounds: \"90,90 - 95,95\" } ]", "nowhere to stand")]
    [InlineData("quests: [ { id: q, name: Q, stages: [ { id: a, next: [c] }, { id: b }, { id: c, ends: true } ] } ]", "stage 'b' can never be reached")]
    [InlineData("quests: [ { id: q, name: Q, stages: [ { id: a } ] } ]", "the story never finishes")]
    [InlineData("quests: [ { id: q, name: Q, stages: [ { id: a, when: [ { fact: tide-out } ], ends: true } ] } ]", "which nothing sets")]
    [InlineData("quests: [ { id: q, name: Q, stages: [ { id: a, text: 'See {king}.', ends: true } ] } ]", "'{king}', which isn't one of the quest's roles")]
    [InlineData("verbs: [ { id: snatch, words: [take], handler: take } ]", "'take' means more than one verb")]
    public void Things_that_load_but_look_wrong_are_warnings(string yaml, string expected)
    {
        var report = Check(string.Empty, ("extra.yaml", yaml));

        Assert.Empty(report.Errors);
        Assert.Contains(report.Warnings, w => w.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void An_unknown_setting_is_a_warning_with_the_one_it_may_mean() =>
        Assert.Contains(Check(", max-scroe: 10").Warnings, w => w.Contains("Did you mean 'max-score'?", StringComparison.Ordinal));

    [Fact]
    public void A_readme_in_a_pack_is_not_read_as_content() =>
        Assert.Empty(Check(string.Empty, ("README.md", "# About this pack")).Errors);

    [Fact]
    public void A_players_broken_or_clashing_pack_is_left_out_of_the_installed_ones()
    {
        var mine = Directory.CreateTempSubdirectory("quest-packs").FullName;
        try
        {
            void Write(string folder, string manifest)
            {
                Directory.CreateDirectory(Path.Combine(mine, folder));
                File.WriteAllText(Path.Combine(mine, folder, "pack.yaml"), manifest);
            }

            Write("good", "id: good\nname: Good\nversion: 1.0.0");
            Write("broken", "id: [");
            Write("clash", "id: base\nname: Another base\nversion: 1.0.0");

            var ids = InstalledPacks.Find(Repo.Packs, mine).Select(p => PackLoader.ReadManifest(p)!.Id).ToList();

            Assert.Contains("good", ids);
            Assert.Single(ids, "base");
            Assert.Equal(DirectoryPackSource.FindAll(Repo.Packs).Count + 1, ids.Count);
        }
        finally
        {
            Directory.Delete(mine, recursive: true);
        }
    }
}
