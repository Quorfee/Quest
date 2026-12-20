using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;

namespace Quest.Engine.Runtime;

/// <summary>Crafting rules shared by the verbs: known recipes, tools and their tiers, workstations, quality.</summary>
public static class Crafting
{
    public static readonly Id Skill = Id.Of("base", "crafting");

    /// <summary>Recipes this actor knows: every open recipe, and hidden ones they have learned.</summary>
    public static IEnumerable<RecipeDefinition> Known(GameSession game, Entity actor) =>
        game.Content.Recipes.Values.Where(r => !r.Hidden || Learned(game, actor, r)).OrderBy(r => r.Id);

    public static bool Learned(GameSession game, Entity actor, RecipeDefinition recipe) =>
        !recipe.LearnedBy.IsEmpty && game.World.HasFact(new FactKey(recipe.LearnedBy, actor.Id));

    /// <summary>A tool's tier: <c>tool: { kinds: axe, tier: 2 }</c>. Tools without one count as tier 1.</summary>
    public static int TierOf(GameSession game, Entity tool) =>
        int.TryParse(game.Items.Parameters(tool, "tool").GetValueOrDefault("tier"), out var tier) ? tier : 1;

    /// <summary>The best unbroken carried tool of a kind at or above a tier.</summary>
    public static Entity? Tool(GameSession game, Entity actor, string kind, int minTier = 0) =>
        game.Items.AllCarried(actor)
            .Where(i => !game.Items.IsBroken(i)
                && game.Items.Parameters(i, "tool").GetValueOrDefault("kinds", string.Empty)
                    .Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Contains(kind)
                && TierOf(game, i) >= minTier)
            .OrderByDescending(i => TierOf(game, i))
            .ThenByDescending(game.Items.Condition)
            .FirstOrDefault();

    /// <summary>True if a workstation of this kind is at hand: an item here or carried, a place tag, or a feature.</summary>
    public static bool StationAt(GameSession game, Entity actor, string station)
    {
        bool IsStation(Entity item) =>
            game.Items.Parameters(item, "workstation").GetValueOrDefault("kinds", string.Empty)
                .Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Contains(station)
            || game.Items.Nouns(item).Contains(station);

        if (game.Items.AllCarried(actor).Any(IsStation))
        {
            return true;
        }

        if (game.PlaceOf(actor) is not { } place)
        {
            return false;
        }

        return game.Items.ItemsIn(place).Any(IsStation)
            || place.Area?.Tags.Contains(station) == true
            || game.FeaturesOf(place).Any(f => f.Nouns.Contains(station) || f.Name.Split(' ').Contains(station));
    }

    /// <summary>What's missing to make a recipe here: ingredients, a good enough tool, a workstation.</summary>
    public static List<string> Missing(GameSession game, Entity actor, RecipeDefinition recipe, List<Entity> carried)
    {
        var missing = new List<string>();
        foreach (var (name, count) in recipe.Needs)
        {
            var template = Id.Qualify(name, recipe.Id.Namespace);
            var have = carried.Count(i => game.Content.IsA<ItemDefinition>(i.Template, template));
            if (have < count)
            {
                var item = game.Content.Find<ItemDefinition>(template);
                var label = item?.Name ?? name;
                missing.Add(item is null ? $"{count - have} {label}" : ItemService.Counted(item, count - have));
            }
        }

        if (recipe.Tool is { } tool && Tool(game, actor, tool, recipe.ToolTier) is null)
        {
            missing.Add(recipe.ToolTier > 1 && Tool(game, actor, tool) is not null
                ? $"a better {tool}"
                : $"{Text.Article(tool)} {tool}");
        }

        if (recipe.Station is { } station && !StationAt(game, actor, station))
        {
            missing.Add($"{Text.Article(station)} {station} to work at");
        }

        return missing;
    }

    /// <summary>How well something comes out: 0.8 for a beginner at the recipe, up to 1.2 for a master.</summary>
    public static double Quality(int level, int minSkill) =>
        0.8 + (0.4 * Math.Clamp((level - minSkill) / 40.0, 0, 1));
}
