using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Packs;

namespace Quest.Engine.Tests.Packs;

public class VariantTests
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

    private const string Bears = """
        creatures:
          - id: beast
            abstract: true
            stats: { health: 20 }
            hostile: true
          - id: bear
            like: beast
            abstract: true
            nouns: [bear]
            stats: { strength: 16, stamina: 14, health: 40 }
            attack: 1d8
          - id: brown-bear
            like: bear
            name: brown bear
            +adjectives: [brown]
            stats: { strength: +2 }
          - id: grizzly-bear
            like: bear
            name: grizzly bear
            stats: { strength: +4, health: x1.5 }
          - id: cave-bear
            like: brown-bear
            name: cave bear
            stats: { stamina: 20 }
            hostile: false
        """;

    private static GameContent LoadBears() => PackLoader.Load([Pack("base", files: ("creatures.yaml", Bears))], "base");

    private static Id B(string name) => Id.Of("base", name);

    [Fact]
    public void Variants_inherit_every_field_and_adjust_stats_relatively()
    {
        var content = LoadBears();

        var brown = content.Get<CreatureDefinition>(B("brown-bear"));
        Assert.Equal(18, brown.Stats["strength"]);
        Assert.Equal(14, brown.Stats["stamina"]);
        Assert.Equal("1d8", brown.Attack);
        Assert.Equal(["bear"], brown.Nouns);
        Assert.Equal(["brown"], brown.Adjectives);

        var grizzly = content.Get<CreatureDefinition>(B("grizzly-bear"));
        Assert.Equal(20, grizzly.Stats["strength"]);
        Assert.Equal(60, grizzly.Stats["health"]);
    }

    [Fact]
    public void Chains_go_several_levels_deep_and_record_their_lineage()
    {
        var content = LoadBears();

        var cave = content.Get<CreatureDefinition>(B("cave-bear"));
        Assert.Equal(18, cave.Stats["strength"]);
        Assert.Equal(20, cave.Stats["stamina"]);
        Assert.False(cave.Hostile);
        Assert.Equal([B("brown-bear"), B("bear"), B("beast")], content.Lineage<CreatureDefinition>(B("cave-bear")));
        Assert.True(content.IsA<CreatureDefinition>(B("cave-bear"), B("beast")));
        Assert.False(content.IsA<CreatureDefinition>(B("grizzly-bear"), B("brown-bear")));
    }

    [Fact]
    public void Abstract_groups_are_kept_apart_and_queried_by_membership()
    {
        var content = LoadBears();

        Assert.DoesNotContain(B("bear"), content.Creatures.Keys);
        Assert.Contains(B("bear"), content.Groups<CreatureDefinition>().Keys);
        Assert.Equal("bear", content.Find<CreatureDefinition>(B("bear"))!.Name);
        Assert.Equal(
            ["brown-bear", "cave-bear", "grizzly-bear"],
            content.Members<CreatureDefinition>(B("bear")).Select(c => c.Id.Name));
    }

    [Fact]
    public void Null_removes_inherited_entries_and_minus_lists_take_items_out()
    {
        var content = PackLoader.Load(
            [Pack("base", files: ("items.yaml", """
                items:
                  - id: food
                    abstract: true
                    nouns: [food, grub]
                    behaviours:
                      edible: { hunger: -10 }
                      gatherable: { tags: orchard }
                  - id: wax-apple
                    like: food
                    name: wax apple
                    -nouns: [grub]
                    behaviours:
                      edible: ~
                      gatherable: { count: 2 }
                """))],
            "base");

        var apple = content.Get<ItemDefinition>(B("wax-apple"));
        Assert.Equal(["food"], apple.Nouns);
        Assert.False(apple.Behaviours.ContainsKey("edible"));
        Assert.Equal("orchard", apple.Behaviours["gatherable"]["tags"]);
        Assert.Equal("2", apple.Behaviours["gatherable"]["count"]);
    }

    [Fact]
    public void Plain_negative_numbers_replace_and_plus_minus_takes_away()
    {
        var content = PackLoader.Load(
            [Pack("base", files: ("items.yaml", """
                items:
                  - { id: food, abstract: true, weight: 1, behaviours: { edible: { hunger: -10 } } }
                  - { id: feast, like: food, name: feast, behaviours: { edible: { hunger: -50 } } }
                  - { id: crumb, like: food, name: crumb, weight: +-0.9 }
                """))],
            "base");

        Assert.Equal("-50", content.Get<ItemDefinition>(B("feast")).Behaviours["edible"]["hunger"]);
        Assert.Equal(0.1, content.Get<ItemDefinition>(B("crumb")).Weight, 6);
    }

    [Fact]
    public void Variants_work_across_packs_and_see_later_extensions_of_their_group()
    {
        var content = PackLoader.Load(
            [
                Pack("base", files: ("creatures.yaml", Bears)),
                Pack("sea", "depends: { base: '>=1.0' }", ("creatures.yaml", """
                    creatures:
                      - id: sea-bear
                        like: base:bear
                        name: sea bear
                        stats: { strength: +1 }
                      - id: base:bear
                        mode: extend
                        stats: { strength: 10 }
                    """)),
            ],
            "sea");

        Assert.Equal(11, content.Get<CreatureDefinition>(Id.Of("sea", "sea-bear")).Stats["strength"]);
        Assert.Equal(12, content.Get<CreatureDefinition>(B("brown-bear")).Stats["strength"]);
        Assert.True(content.IsA<CreatureDefinition>(Id.Of("sea", "sea-bear"), B("beast")));
    }

    [Fact]
    public void Loops_and_missing_parents_are_clear_load_errors()
    {
        var error = Assert.Throws<PackLoadException>(() => PackLoader.Load(
            [Pack("base", files: ("creatures.yaml", """
                creatures:
                  - { id: a, name: a, like: b }
                  - { id: b, name: b, like: a }
                  - { id: c, name: c, like: nobody }
                """))],
            "base"));

        Assert.Contains(error.Errors, e => e.Contains("is like itself", StringComparison.Ordinal));
        Assert.Contains(error.Errors, e => e.Contains("is like 'base:nobody', which no loaded pack defines", StringComparison.Ordinal));
    }

    [Fact]
    public void Abstract_groups_cannot_be_placed_but_recipes_may_ask_for_any_member()
    {
        var error = Assert.Throws<PackLoadException>(() => PackLoader.Load(
            [Pack("base", files: ("things.yaml", """
                items:
                  - { id: axe, abstract: true }
                  - { id: hand-axe, like: axe, name: hand axe }
                  - { id: plank, name: plank }
                recipes:
                  - { id: planks, makes: plank, needs: { axe: 1 } }
                  - { id: bad, makes: axe }
                """))],
            "base"));

        Assert.Single(error.Errors);
        Assert.Contains("'base:axe', which is an abstract group", error.Errors[0], StringComparison.Ordinal);
    }

    [Fact]
    public void What_a_variant_inherits_from_another_pack_still_means_that_packs_things()
    {
        var packs = Island();

        var hound = packs.Get<CreatureDefinition>(Id.Parse("story:hound"));

        Assert.Equal([Id.Parse("base:bone"), Id.Parse("story:collar")], hound.Loot);
        Assert.Equal(Id.Parse("base:den"), hound.Den);
    }

    [Fact]
    public void Bare_names_in_an_extension_are_the_extending_packs()
    {
        var baker = Island().Get<OccupationDefinition>(Id.Parse("base:baker"));

        Assert.Equal(["any"], baker.Buys);
        Assert.Equal(["bone", "story:collar"], baker.Sells.Keys);
        Assert.Contains(Id.Parse("story:collar"), baker.Items);
    }

    private static GameContent Island()
    {
        static InMemoryPackSource Pack(string id, string depends, string yaml) => new(id, new Dictionary<string, string>
        {
            ["pack.yaml"] = $"id: {id}\nname: {id}\nversion: 1.0.0\n{depends}",
            ["all.yaml"] = yaml,
        });

        return PackLoader.Load(
            [
                Pack("base", string.Empty, """
                    items:
                      - { id: bone, name: bone }
                      - { id: den, name: den, behaviours: { container: {} } }
                    creatures:
                      - { id: wolf, name: wolf, den: den, loot: [bone] }
                    occupations:
                      - { id: baker, name: baker, sells: { bone: 1 } }
                    """),
                Pack("story", "depends: { base: '*' }", """
                    items:
                      - { id: collar, name: collar }
                    creatures:
                      - { id: hound, like: base:wolf, name: hound, +loot: [collar] }
                    occupations:
                      - { id: base:baker, mode: extend, sells: { collar: 1 }, buys: [any], items: [collar] }
                    """),
            ],
            "story");
    }
}
