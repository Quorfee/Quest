using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Packs;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Packs;

public class BasePackTests
{
    private static readonly GameContent Content = PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "base");

    [Fact]
    public void Defines_every_stat_the_engine_relies_on() =>
        Assert.All(CoreStats.All, id => Assert.True(Content.Stats.ContainsKey(id), $"base pack lacks {id}"));

    [Fact]
    public void Defines_the_being_stats_from_the_plan_in_five_groups_plus_item_stats()
    {
        var beings = Content.Stats.Values.Where(s => s.Group != StatGroup.Item).ToList();
        Assert.Equal(29, beings.Count);
        Assert.Equal(5, beings.Select(s => s.Group).Distinct().Count());
        Assert.Equal(4, Content.Stats.Values.Count(s => s.Group == StatGroup.Item && s.Kind == StatKind.Quality));
        Assert.Equal(5, Content.Stats.Values.Count(s => s.Kind == StatKind.Relationship));
    }

    [Fact]
    public void Offers_the_core_behaviours_on_everyday_items()
    {
        var behaviours = Content.Items.Values.SelectMany(i => i.Behaviours.Keys).ToHashSet();
        Assert.Superset(new HashSet<string> { "edible", "wearable", "container", "light-source", "weapon", "tool" }, behaviours);
    }

    [Fact]
    public void Verb_words_are_unique_across_verbs()
    {
        var duplicates = Content.Verbs.Values
            .SelectMany(v => v.Words.Select(w => (Word: w, Verb: v.Id)))
            .GroupBy(x => x.Word)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(x => x.Verb))}");
        Assert.Empty(duplicates);
    }

    [Fact]
    public void Dig_yields_are_real_items()
    {
        var stone = Content.Get<MaterialDefinition>(Id.Parse("base:stone"));
        Assert.Equal("pick", stone.Tool);
        Assert.True(Content.Items.ContainsKey(stone.Yields));
    }

    [Fact]
    public void Carries_the_default_rule_handlers()
    {
        Assert.Equal("base:dice-roll", Content.Setting("combat"));
        Assert.Equal("base:on-demand", Content.Setting("save-policy"));
    }
}
