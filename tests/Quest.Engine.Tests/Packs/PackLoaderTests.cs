using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Packs;
using Quest.Engine.Stats;

namespace Quest.Engine.Tests.Packs;

public class PackLoaderTests
{
    private static InMemoryPackSource Pack(string id, string manifestExtra = "", params (string Path, string Text)[] files)
    {
        var all = new Dictionary<string, string>
        {
            ["pack.yaml"] = $"id: {id}\nname: {id}\nversion: 1.0.0\n{manifestExtra}",
        };
        foreach (var (path, text) in files)
        {
            all[path] = text;
        }

        return new InMemoryPackSource(id, all);
    }

    private static PackLoadException LoadFails(IReadOnlyList<IPackSource> packs, params string[] requested) =>
        Assert.Throws<PackLoadException>(() => PackLoader.Load(packs, requested));

    private const string Lamp = """
        items:
          - id: lamp
            name: brass lamp
            nouns: [lamp]
            weight: 1.5
            behaviours:
              light-source: { radius: 6 }
        """;

    [Fact]
    public void Loads_typed_definitions_with_bare_ids_in_the_pack_namespace()
    {
        var content = PackLoader.Load([Pack("base", files: ("items.yaml", Lamp))], "base");

        var lamp = content.Get<ItemDefinition>(Id.Parse("base:lamp"));
        Assert.Equal("brass lamp", lamp.Name);
        Assert.Equal(1.5, lamp.Weight);
        Assert.Equal("6", lamp.Behaviours["light-source"]["radius"]);
    }

    [Fact]
    public void Dependencies_load_first_and_settings_from_later_packs_win()
    {
        var content = PackLoader.Load(
            [
                Pack("story", "depends: { base: '>=1.0' }\nsettings: { start: story:green, combat: base:dice-roll }"),
                Pack("base", "settings: { combat: base:none, survival: realistic }"),
            ],
            "story");

        Assert.Equal(["base", "story"], content.Packs.Select(p => p.Id));
        Assert.Equal("base:dice-roll", content.Setting("combat"));
        Assert.Equal("realistic", content.Setting("survival"));
    }

    [Fact]
    public void Missing_and_wrong_version_dependencies_are_reported_together()
    {
        var ex = LoadFails(
            [
                Pack("story", "depends: { base: '2.0', seafaring: '*' }"),
                Pack("base"),
            ],
            "story");

        Assert.Equal(2, ex.Errors.Count);
        Assert.Contains(ex.Errors, e => e.Contains("'seafaring'", StringComparison.Ordinal));
        Assert.Contains(ex.Errors, e => e.Contains("version 1.0.0 is installed", StringComparison.Ordinal));
    }

    [Fact]
    public void Dependency_loops_are_reported()
    {
        var ex = LoadFails([Pack("a", "depends: { b: '*' }"), Pack("b", "depends: { a: '*' }")], "a");
        Assert.Contains("loop", ex.Errors.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public void Defining_an_id_twice_is_a_conflict()
    {
        var ex = LoadFails([Pack("base", files: [("a.yaml", Lamp), ("b.yaml", Lamp)])], "base");
        Assert.Contains("already defined by base/a.yaml", ex.Errors.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_pack_cannot_add_into_another_packs_namespace()
    {
        var ex = LoadFails(
            [Pack("base"), Pack("story", "depends: { base: '*' }", ("i.yaml", "items: [ { id: base:axe, name: axe } ]"))],
            "story");
        Assert.Contains("another pack's namespace", ex.Errors.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public void Extend_merges_maps_appends_lists_and_replaces_scalars()
    {
        var content = PackLoader.Load(
            [
                Pack("base", files: ("items.yaml", Lamp)),
                Pack("story", "depends: { base: '*' }", ("items.yaml", """
                    items:
                      - id: base:lamp
                        mode: extend
                        nouns: [lantern]
                        weight: 2
                        behaviours:
                          light-source: { fuel: 100 }
                    """)),
            ],
            "story");

        var lamp = content.Get<ItemDefinition>(Id.Parse("base:lamp"));
        Assert.Equal(["lamp", "lantern"], lamp.Nouns);
        Assert.Equal(2, lamp.Weight);
        Assert.Equal("6", lamp.Behaviours["light-source"]["radius"]);
        Assert.Equal("100", lamp.Behaviours["light-source"]["fuel"]);
        Assert.Equal(["story"], content.ProvenanceOf<ItemDefinition>(lamp.Id).ExtendedBy);
    }

    [Fact]
    public void Override_replaces_the_whole_definition()
    {
        var content = PackLoader.Load(
            [
                Pack("base", files: ("items.yaml", Lamp)),
                Pack("story", "depends: { base: '*' }", ("items.yaml", "items: [ { id: base:lamp, mode: override, name: storm lantern } ]")),
            ],
            "story");

        var lamp = content.Get<ItemDefinition>(Id.Parse("base:lamp"));
        Assert.Equal("storm lantern", lamp.Name);
        Assert.Empty(lamp.Behaviours);
        Assert.Equal("story", content.ProvenanceOf<ItemDefinition>(lamp.Id).OverriddenBy);
    }

    [Fact]
    public void Two_unrelated_packs_overriding_the_same_thing_conflict_at_load_time()
    {
        const string Override = "items: [ { id: base:lamp, mode: override, name: other lamp } ]";
        var ex = LoadFails(
            [
                Pack("base", files: ("items.yaml", Lamp)),
                Pack("alpha", "depends: { base: '*' }", ("items.yaml", Override)),
                Pack("beta", "depends: { base: '*' }", ("items.yaml", Override)),
            ],
            "alpha",
            "beta");

        Assert.Contains("both override", ex.Errors.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_pack_may_override_an_override_made_by_its_own_dependency()
    {
        const string Override = "items: [ { id: base:lamp, mode: override, name: {0} } ]";
        var content = PackLoader.Load(
            [
                Pack("base", files: ("items.yaml", Lamp)),
                Pack("alpha", "depends: { base: '*' }", ("items.yaml", Override.Replace("{0}", "alpha lamp", StringComparison.Ordinal))),
                Pack("beta", "depends: { alpha: '*' }", ("items.yaml", Override.Replace("{0}", "beta lamp", StringComparison.Ordinal))),
            ],
            "beta");

        Assert.Equal("beta lamp", content.Get<ItemDefinition>(Id.Parse("base:lamp")).Name);
    }

    [Fact]
    public void Extending_something_undefined_is_an_error()
    {
        var ex = LoadFails([Pack("base", files: ("i.yaml", "items: [ { id: ghost, mode: extend, name: x } ]"))], "base");
        Assert.Contains("no loaded pack defines it", ex.Errors.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public void Markdown_files_define_things_with_front_matter_and_prose()
    {
        var content = PackLoader.Load(
            [Pack("base", files: ("items/old-key.md", """
                ---
                kind: item
                name: old key
                adjectives: [iron, old]
                ---
                A heavy iron key, its teeth worn smooth.
                """))],
            "base");

        var key = content.Get<ItemDefinition>(Id.Parse("base:old-key"));
        Assert.Equal("A heavy iron key, its teeth worn smooth.", key.Description);
        Assert.Equal(["iron", "old"], key.Adjectives);
    }

    [Fact]
    public void Bad_values_and_unknown_kinds_name_the_file_and_entry()
    {
        var ex = LoadFails(
            [Pack("base", files: [("a.yaml", "spells: [ { id: x } ]"), ("b.yaml", "stats: [ { id: s, name: S, group: cosmic } ]")])],
            "base");

        Assert.Contains(ex.Errors, e => e.Contains("'spells' is not a kind of content", StringComparison.Ordinal));
    }

    [Fact]
    public void Bad_typed_values_are_reported_per_entry()
    {
        var ex = LoadFails([Pack("base", files: ("b.yaml", "stats: [ { id: s, name: S, group: cosmic } ]"))], "base");
        var error = ex.Errors.Single();
        Assert.Contains("stat 'base:s'", error, StringComparison.Ordinal);
        Assert.Contains("cosmic", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Dangling_references_are_reported()
    {
        var ex = LoadFails(
            [Pack("base", files: ("r.yaml", "recipes: [ { id: torch, makes: torch, needs: { stick: 1 } } ]"))],
            "base");

        Assert.Equal(2, ex.Errors.Count);
        Assert.All(ex.Errors, e => Assert.Contains("which no loaded pack defines", e, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("*", "0.1.0", true)]
    [InlineData(">=1.2", "1.2.0", true)]
    [InlineData(">=1.2", "3.0.0", true)]
    [InlineData(">=1.2", "1.1.9", false)]
    [InlineData("1.2", "1.4.0", true)]
    [InlineData("1.2", "2.0.0", false)]
    public void Version_requirements(string requirement, string version, bool satisfied) =>
        Assert.Equal(satisfied, new VersionRequirement(requirement).IsSatisfiedBy(PackVersion.Parse(version)));

    [Fact]
    public void Markdown_places_use_content_for_the_kind_so_kind_stays_the_places_own()
    {
        const string cave = """
            ---
            content: place
            kind: cave
            name: the dripping cave
            ---
            Water drips from the roof
            and pools on the floor.

            A second paragraph.
            """;
        var content = PackLoader.Load([Pack("base", files: ("places/cave.md", cave))], "base");

        var place = content.Places[Id.Of("base", "cave")];
        Assert.Equal(Quest.Engine.World.PlaceKind.Cave, place.Kind);
        Assert.Equal("Water drips from the roof and pools on the floor.\n\nA second paragraph.", place.Description);
    }

    [Fact]
    public void References_from_places_people_and_quests_are_checked()
    {
        const string bad = """
            places:
              - { id: hut, name: a hut, items: [nothing-here] }
            quests:
              - id: q
                name: A quest
                stages:
                  - { id: one, when: [{ wished: hard }] }
            """;
        var error = LoadFails([Pack("base", files: ("story.yaml", bad))], "base");

        Assert.Contains(error.Errors, e => e.Contains("nothing-here", StringComparison.Ordinal));
        Assert.Contains(error.Errors, e => e.Contains("unknown condition 'wished'", StringComparison.Ordinal));
    }
}

