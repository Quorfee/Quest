using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Parsing;
using Quest.Engine.State;
using Quest.Engine.World;

namespace Quest.Engine.Runtime.Verbs;

/// <summary>Changing the world: digging, building, felling trees, gathering and making things.</summary>
internal sealed class WorldVerbs : IEngineModule
{
    private static readonly Id Digging = BuiltIns.Base("digging");
    private static readonly Id Building = BuiltIns.Base("building");
    private static readonly Id Woodcraft = BuiltIns.Base("woodcraft");
    private static readonly Id Wood = BuiltIns.Base("wood");
    private static readonly Id Leaves = BuiltIns.Base("leaves");
    private static readonly Id Air = MaterialPalette.Air;

    public void Register(HandlerRegistry registry)
    {
        registry.Register<IVerbHandler>(BuiltIns.Base("dig"), new Verb(Dig));
        registry.Register<IVerbHandler>(BuiltIns.Base("build"), new Verb(Build));
        registry.Register<IVerbHandler>(BuiltIns.Base("chop"), new Verb(Chop));
        registry.Register<IVerbHandler>(BuiltIns.Base("gather"), new Verb(Gather));
        registry.Register<IVerbHandler>(BuiltIns.Base("make"), new Verb(Make));
        registry.Register<IVerbHandler>(BuiltIns.Base("repair"), new Verb(Repair));
        registry.Register<IVerbHandler>(BuiltIns.Base("recipes"), new Verb(Recipes));
    }

    /// <summary>A carried item that is a tool of the given kind ("pick", "axe").</summary>
    internal static Entity? ToolOfKind(ActionContext c, string kind, int minTier = 0) => Crafting.Tool(c.Game, c.Actor, kind, minTier);

    /// <summary>Puts new things in the actor's hands, or at their feet if they can't carry more.</summary>
    internal static List<Entity> Receive(ActionContext c, Id template, int count, string why, out int dropped)
    {
        var game = c.Game;
        var made = new List<Entity>();
        dropped = 0;
        for (var i = 0; i < count; i++)
        {
            var definition = game.Content.Get<ItemDefinition>(template);
            if (!definition.Portable)
            {
                made.Add(game.Items.Spawn(template, c.Cause(why), position: c.Actor.Position));
            }
            else if (game.Items.Load(c.Actor) + definition.Weight > game.Items.CarryLimit(c.Actor))
            {
                made.Add(game.Items.Spawn(template, c.Cause(why), position: c.Actor.Position));
                dropped++;
            }
            else
            {
                made.Add(game.Items.Spawn(template, c.Cause(why), c.Actor.Id));
            }
        }

        return made;
    }

    private static void Dig(ActionContext c)
    {
        var game = c.Game;
        if (c.Frame.Direction is not { } direction || c.Actor.Position is not { } standing)
        {
            c.Fail("Which way do you want to dig? (dig north, dig down...)");
            return;
        }

        var plan = WorldEditing.PlanDig(game.Blocks, standing, direction);
        if (plan is null)
        {
            c.Fail(direction is Direction.Up or Direction.Down or Direction.In or Direction.Out
                ? "There's nothing you can dig there."
                : $"There's nothing to dig into to the {direction.Name()}.");
            return;
        }

        var materials = plan.Blocks.Select(game.Blocks.MaterialAt).ToList();
        var material = materials[0];
        if (material.Tool is { } needed && ToolOfKind(c, needed) is null)
        {
            c.Fail($"You can't dig through {material.Name} with your bare hands. You'd need {Text.Article(needed)} {needed}.");
            return;
        }

        if (material.Tool is { } better && ToolOfKind(c, better, material.ToolTier) is null)
        {
            c.Fail($"Your {better} just skids off the {material.Name}. You'd need a better one.");
            return;
        }

        var shovel = (material.Tool is { } kind ? ToolOfKind(c, kind, material.ToolTier) : null) ?? ToolOfKind(c, "shovel") ?? ToolOfKind(c, "pick");
        var skill = game.Skills.Level(c.Actor.Id, Digging);
        var minutes = materials.Sum(m => m.Hardness) * 5 * (shovel is null && material.Tool is null ? 2 : 1)
            / (1 + (skill / 50.0)) / (shovel is null ? 1 : game.Items.Performance(shovel));
        var cause = c.Cause($"you dig {direction.Name()}");
        var broke = shovel is not null && game.Items.Wear(shovel, materials.Sum(m => m.Hardness), cause);
        if (plan.StandAt != standing)
        {
            c.Ledger.SetPosition(c.Actor.Id, plan.StandAt, cause);
        }

        foreach (var block in plan.Blocks)
        {
            c.Ledger.SetBlock(block, Air, cause);
        }

        var yields = materials.Where(m => !m.Yields.IsEmpty).GroupBy(m => m.Yields).ToList();
        var dropped = 0;
        foreach (var group in yields)
        {
            Receive(c, group.Key, group.Count(), "spoil from digging", out var d);
            dropped += d;
        }

        game.Skills.Practise(c.Actor.Id, Digging, material.Hardness / 3, cause);
        c.Elapsed = TimeSpan.FromMinutes(Math.Max(1, minutes));
        var got = yields.Count == 0 ? string.Empty : $" You keep {Text.List(yields.Select(g => ItemService.Counted(game.Content.Get<ItemDefinition>(g.Key), g.Count())))}";
        var spill = dropped > 0 ? ", though some of it has to stay on the ground." : yields.Count == 0 ? string.Empty : ".";
        if (broke)
        {
            c.Say($"{Text.Capitalise(game.Items.Definite(shovel!))} breaks as you work.");
        }

        switch (direction)
        {
            case Direction.Down:
                var landing = WorldEditing.Settle(game.Blocks, standing);
                c.Ledger.SetPosition(c.Actor.Id, landing, cause);
                c.Say($"You dig down through the {material.Name} and drop into the hole.{got}{spill}");
                break;
            case Direction.Up:
                c.Say($"You hack at the {material.Name} overhead until it comes away.{got}{spill}");
                break;
            default:
                c.Say($"You dig into the {material.Name} to the {direction.Name()}, clearing a passage you can walk into.{got}{spill}");
                break;
        }
    }

    private static void Build(ActionContext c)
    {
        var game = c.Game;
        if (c.Frame.Direction is not { } direction || c.Actor.Position is not { } standing)
        {
            c.Fail("Which way do you want to build? (build a wall east...)");
            return;
        }

        var blocks = game.Items.AllCarried(c.Actor).Where(i => game.Items.Has(i, "block")).ToList();
        if (blocks.Count == 0)
        {
            c.Fail("You have nothing to build with. Stone, earth, logs or planks would do.");
            return;
        }

        var words = new[] { c.Frame.DirectObject, c.Frame.Instrument }
            .Where(p => p is not null)
            .SelectMany(p => p!.Items.SelectMany(i => i.Adjectives.Append(i.Head)))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var kinds = blocks.GroupBy(i => i.Template).ToList();
        var chosen = kinds.Where(k => game.Items.Nouns(k.First()).Any(words.Contains) || words.Contains(k.First().Name)).ToList();
        if (chosen.Count == 0)
        {
            if (kinds.Count > 1)
            {
                c.Fail($"What do you want to build with: {Text.List(kinds.Select(k => game.Items.Definite(k.First())))}?");
                return;
            }

            chosen = kinds;
        }

        var supply = chosen[0].ToList();
        var plan = WorldEditing.PlanWall(game.Blocks, standing, direction);
        if (plan is null)
        {
            c.Fail($"There's no room to build anything to the {direction.Name()}.");
            return;
        }

        var item = supply[0];
        if (supply.Count < plan.Cells.Count)
        {
            var definition = game.Items.Definition(item)!;
            var needed = definition.Article == "some"
                ? $"{Text.Number(plan.Cells.Count)} loads of {definition.Name}"
                : ItemService.Counted(definition, plan.Cells.Count);
            c.Fail($"That would take {needed}, and you only have {Text.Number(supply.Count)}.");
            return;
        }

        var material = Id.Qualify(game.Items.Parameters(item, "block")["material"], "base");
        var cause = c.Cause($"you build a wall {direction.Name()}");
        if (plan.StandAt != standing)
        {
            c.Ledger.SetPosition(c.Actor.Id, plan.StandAt, cause);
        }

        foreach (var (cell, used) in plan.Cells.Zip(supply))
        {
            c.Ledger.SetBlock(cell, material, cause);
            c.Ledger.Despawn(used.Id, cause);
        }

        var skill = game.Skills.Level(c.Actor.Id, Building);
        game.Skills.Practise(c.Actor.Id, Building, cause: cause);
        c.Elapsed = TimeSpan.FromMinutes(Math.Max(2, plan.Cells.Count * 6 / (1 + (skill / 50.0))));
        var name = game.Blocks.Palette[material].Name;
        c.Say(plan.Cells.Count <= 2
            ? $"You fill the gap to the {direction.Name()} with {name}."
            : $"You raise a low wall of {name} to the {direction.Name()}.");
    }

    private static void Chop(ActionContext c)
    {
        var game = c.Game;
        if (c.Actor.Position is not { } standing)
        {
            c.Fail("There's nothing here to chop.");
            return;
        }

        if (ToolOfKind(c, "axe") is not { } axe)
        {
            c.Fail("You'd need an axe for that.");
            return;
        }

        var trunk = NearestTrunk(game.Blocks, standing, reach: 2) ?? NearestTrunk(game.Blocks, standing, reach: 12);
        if (trunk is null)
        {
            c.Fail("There's no tree near enough to fell.");
            return;
        }

        // Walk over to a tree you can see a little way off.
        if (Math.Abs(trunk.Value.X - standing.X) > 2 || Math.Abs(trunk.Value.Y - standing.Y) > 2)
        {
            var beside = game.PlaceOf(standing)?.Cells
                .Where(p => Math.Abs(p.X - trunk.Value.X) <= 1 && Math.Abs(p.Y - trunk.Value.Y) <= 1 && Math.Abs(p.Z - trunk.Value.Z) <= 1)
                .OrderBy(p => p.DistanceTo(standing))
                .Cast<BlockPos?>()
                .FirstOrDefault();
            if (beside is null)
            {
                c.Fail("There's no tree near enough to fell.");
                return;
            }

            standing = beside.Value;
            c.Ledger.SetPosition(c.Actor.Id, standing, c.Cause("you walk to a tree"));
        }

        var cause = c.Cause("you fell a tree");
        var logs = 0;
        var top = trunk.Value;
        for (var p = trunk.Value; game.Blocks.MaterialAt(p).Id == Wood; p = p.Above)
        {
            c.Ledger.SetBlock(p, Air, cause);
            logs++;
            top = p;
        }

        var sticks = 0;
        for (var dx = -2; dx <= 2; dx++)
        {
            for (var dy = -2; dy <= 2; dy++)
            {
                for (var dz = -1; dz <= 3; dz++)
                {
                    var leaf = top.Offset(dx, dy, dz);
                    if (game.Blocks.Bounds.Contains(leaf) && game.Blocks.MaterialAt(leaf).Id == Leaves)
                    {
                        c.Ledger.SetBlock(leaf, Air, cause);
                        sticks++;
                    }
                }
            }
        }

        Receive(c, BuiltIns.Base("log"), logs, "a felled tree", out var dropped);
        var stickCount = Math.Min(4, Math.Max(1, sticks / 6));
        game.Items.Spawn(BuiltIns.Base("stick"), cause, position: standing);
        for (var i = 1; i < stickCount; i++)
        {
            game.Items.Spawn(BuiltIns.Base("stick"), cause, position: standing);
        }

        var skill = game.Skills.Level(c.Actor.Id, Woodcraft);
        game.Skills.Practise(c.Actor.Id, Woodcraft, 2, cause);
        c.Elapsed = TimeSpan.FromMinutes(Math.Max(10, logs * 10 / (1 + (skill / 50.0)) / game.Items.Performance(axe)));
        if (game.Items.Wear(axe, logs, cause))
        {
            c.Say($"{Text.Capitalise(game.Items.Definite(axe))} breaks on the last cut.");
        }

        var kept = logs - dropped;
        var carry = kept == logs
            ? $"You trim it into {Count(logs, "log")} and keep them."
            : kept == 0
                ? $"You trim it into {Count(logs, "log")}, but you can't carry any more, so they stay on the ground."
                : $"You trim it into {Count(logs, "log")} and carry {Count(kept, "log")}; the rest stay on the ground.";
        c.Say($"You set to work with {game.Items.Definite(axe)}. The tree creaks, leans and comes down with a crash. {carry} Some sticks are scattered about.");
    }

    private static void Gather(ActionContext c)
    {
        var game = c.Game;
        if (c.Actor.Position is not { } standing || game.CurrentPlace is not { } place)
        {
            c.Fail("There's nothing here to gather.");
            return;
        }

        // Things anywhere has (sticks under trees) plus what this place's author said grows here.
        var resources = place.Area is { } area && game.Content.Places.GetValueOrDefault(area.Id) is { } definition
            ? definition.Resources.ToDictionary(r => Id.Qualify(r.Key, definition.Id.Namespace), r => r.Value)
            : [];
        var gatherable = game.Content.Items.Values
            .Where(i => i.Behaviours.ContainsKey("gatherable") || resources.ContainsKey(i.Id))
            .ToList();
        var words = c.Frame.DirectObject?.Items.SelectMany(i => i.Adjectives.Append(i.Head)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var wanted = words is null
            ? gatherable
            : [.. gatherable.Where(i => i.Nouns.Append(i.Name).Append(i.Name.Split(' ')[^1]).Any(words.Contains))];
        if (wanted.Count == 0)
        {
            c.Fail("That isn't something you can gather.");
            return;
        }

        var placeEntity = game.PlaceEntity(place)!;
        var day = game.Clock.Now.Day.ToString(CultureInfo.InvariantCulture);
        var found = new List<(ItemDefinition Item, int Count)>();
        foreach (var item in wanted)
        {
            var parameters = item.Behaviours.GetValueOrDefault("gatherable") ?? [];
            int perDay;
            if (resources.TryGetValue(item.Id, out var authored))
            {
                perDay = authored;
            }
            else if (Available(game, place, standing, parameters))
            {
                perDay = int.Parse(parameters.GetValueOrDefault("per-day", "6"), CultureInfo.InvariantCulture);
            }
            else
            {
                continue;
            }

            // Some things only grow in their season ('seasons: summer autumn').
            if (parameters.GetValueOrDefault("seasons") is { } seasons && game.Content.Calendars.Count > 0
                && !seasons.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Contains(game.Calendar.DateOf(game.Clock.Now).Season.Name))
            {
                continue;
            }

            var key = Id.Of("base", $"gathered-{item.Id.Namespace}-{item.Id.Name}");
            var record = placeEntity.Property(key)?.Split('/');
            var taken = record is [var d, var n] && d == day ? int.Parse(n, CultureInfo.InvariantCulture) : 0;
            var count = Math.Min(perDay - taken, int.Parse(parameters.GetValueOrDefault("count", "2"), CultureInfo.InvariantCulture)
                + (int)game.Perks.Bonus(c.Actor.Id, "gather-yield"));

            // Finite yields: a place gives 'total' in all before it is spent, regrowing after 'regrow-days' if set.
            var totalKey = Id.Of("base", $"spent-{item.Id.Namespace}-{item.Id.Name}");
            var total = int.TryParse(parameters.GetValueOrDefault("total"), out var t) ? t : 0;
            var lifetime = 0;
            if (total > 0)
            {
                var spent = placeEntity.Property(totalKey)?.Split('/');
                lifetime = spent is [var sofar, ..] ? int.Parse(sofar, CultureInfo.InvariantCulture) : 0;
                if (lifetime >= total && spent is [_, var since]
                    && int.TryParse(parameters.GetValueOrDefault("regrow-days"), out var regrow)
                    && game.Clock.Now.Day - int.Parse(since, CultureInfo.InvariantCulture) >= regrow)
                {
                    lifetime = 0;
                }

                count = Math.Min(count, total - lifetime);
            }

            if (count <= 0)
            {
                continue;
            }

            c.Ledger.SetProperty(placeEntity.Id, key, $"{day}/{taken + count}", c.Cause("gathering"));
            if (total > 0)
            {
                lifetime += count;
                c.Ledger.SetProperty(placeEntity.Id, totalKey, lifetime >= total ? $"{lifetime}/{day}" : $"{lifetime}", c.Cause("gathering"));
            }
            found.Add((item, count));
        }

        if (found.Count == 0)
        {
            c.Fail(words is null
                ? "You search about but find nothing worth gathering here."
                : $"You search about but find no {c.Frame.DirectObject!.Text} here. Perhaps somewhere else, or another day.");
            return;
        }

        var dropped = 0;
        foreach (var (item, count) in found)
        {
            Receive(c, item.Id, count, "gathering", out var d);
            dropped += d;
        }

        game.Skills.Practise(c.Actor.Id, Woodcraft, cause: c.Cause("gathering"));
        c.Elapsed = TimeSpan.FromMinutes(10);
        var list = Text.List(found.Select(f => ItemService.Counted(f.Item, f.Count)));
        c.Say(dropped > 0 ? $"You gather {list}, but can't carry it all." : $"You gather {list}.");
    }

    /// <summary>Mends a worn item with what its <c>repairable</c> behaviour asks for.</summary>
    private static void Repair(ActionContext c)
    {
        var game = c.Game;
        if (c.Frame.DirectObject is not { } phrase)
        {
            c.Fail("What do you want to repair?");
            return;
        }

        if (c.Resolve(phrase) is not { } targets)
        {
            return;
        }

        if (targets.Select(c.EntityOf).FirstOrDefault(e => e is { Kind: EntityKind.Item }) is not { } item)
        {
            c.Fail("That isn't something you can mend.");
            return;
        }

        var name = game.Items.Definite(item);
        if (!game.Items.IsCarriedBy(item, c.Actor))
        {
            c.Fail($"You'd need to be holding {name} first.");
            return;
        }

        if (!game.Items.Wears(item) || game.Items.Condition(item) >= 1)
        {
            c.Fail($"{Text.Capitalise(name)} doesn't need mending.");
            return;
        }

        var parameters = game.Items.Parameters(item, "repairable");
        if (parameters.Count == 0)
        {
            c.Fail($"You don't know how to mend {name}.");
            return;
        }

        var carried = game.Items.AllCarried(c.Actor).Where(i => i.Id != item.Id).ToList();
        Entity? used = null;
        if (parameters.GetValueOrDefault("needs") is { } needs)
        {
            var template = Id.Qualify(needs, item.Template.Namespace);
            used = carried.FirstOrDefault(i => game.Content.IsA<ItemDefinition>(i.Template, template));
            if (used is null)
            {
                var label = game.Content.Find<ItemDefinition>(template) is { } needed ? ItemService.Counted(needed, 1) : needs;
                c.Fail($"To mend {name} you'd need {label}.");
                return;
            }
        }

        if (parameters.GetValueOrDefault("tool") is { } tool && ToolOfKind(c, tool) is null)
        {
            c.Fail($"To mend {name} you'd need {Text.Article(tool)} {tool}.");
            return;
        }

        var cause = c.Cause($"you mend {name}");
        if (used is not null)
        {
            c.Ledger.Despawn(used.Id, cause);
        }

        // Repairs use the skill the item names ('skill: smithing' for metal), crafting otherwise.
        var skill = parameters.GetValueOrDefault("skill") is { } named && game.Content.Skills.ContainsKey(Id.Qualify(named, "base"))
            ? Id.Qualify(named, "base")
            : Crafting.Skill;
        var level = game.Skills.Level(c.Actor.Id, skill);
        var restores = double.TryParse(parameters.GetValueOrDefault("restores"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var r) ? r : 50;
        game.Items.Repair(item, restores * (1 + (level / 50.0) + game.Perks.Bonus(c.Actor.Id, "repair")), cause);
        game.Skills.Practise(c.Actor.Id, skill, cause: cause);
        c.Elapsed = TimeSpan.FromMinutes(15);
        c.Say(game.Items.Condition(item) >= 1
            ? $"You mend {name}. It's as good as new."
            : $"You mend {name} as best you can. {game.Items.ConditionSentence(item) ?? "It will serve."}");
    }

    private static void Make(ActionContext c)
    {
        var game = c.Game;
        if (c.Frame.DirectObject is not { } phrase)
        {
            c.Fail("What do you want to make?");
            return;
        }

        var words = phrase.Items.SelectMany(i => i.Adjectives.Append(i.Head)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var recipes = Crafting.Known(game, c.Actor)
            .Where(r => words.Contains(r.Id.Name) || (game.Content.Items.GetValueOrDefault(r.Makes) is { } made
                && made.Nouns.Append(made.Name.Split(' ')[^1]).Any(words.Contains)))
            .ToList();
        if (recipes.Count == 0)
        {
            c.Fail($"You don't know how to make {phrase.Text}.");
            return;
        }

        // Prefer a recipe you have everything for.
        var carried = game.Items.AllCarried(c.Actor).ToList();
        var recipe = recipes.FirstOrDefault(r => Crafting.Missing(game, c.Actor, r, carried).Count == 0) ?? recipes[0];
        var skill = recipe.Skill.IsEmpty ? Crafting.Skill : recipe.Skill;
        var level = game.Skills.Level(c.Actor.Id, skill);
        if (level < recipe.MinSkill)
        {
            c.Fail($"That's beyond you for now. You'd need more practice at {game.Content.Skills.GetValueOrDefault(skill)?.Name ?? skill.Name}.");
            return;
        }

        var missing = Crafting.Missing(game, c.Actor, recipe, carried);
        if (missing.Count > 0)
        {
            c.Fail($"To make that you'd need {Text.List(missing)}.");
            return;
        }

        var cause = c.Cause($"you make {phrase.Text}");
        var used = new List<Entity>();
        foreach (var (name, count) in recipe.Needs)
        {
            var template = Id.Qualify(name, recipe.Id.Namespace);
            used.AddRange(carried.Where(i => game.Content.IsA<ItemDefinition>(i.Template, template)).Take(count));
        }

        // What the ingredients bring to the product, read before they are used up.
        var weight = used.Sum(game.Items.Weight) * recipe.WeightFactor / recipe.Count;
        var condition = used.Count == 0 ? 1 : used.Average(game.Items.Condition);
        foreach (var item in used)
        {
            c.Ledger.Despawn(item.Id, cause);
        }

        var product = game.Content.Get<ItemDefinition>(recipe.Makes);
        var made = Receive(c, recipe.Makes, recipe.Count, "something you made", out var dropped);
        var quality = Crafting.Quality(level, recipe.MinSkill) * (recipe.Inherit ? 0.5 + (0.5 * condition) : 1);
        foreach (var item in made)
        {
            game.Items.Finish(item, quality, recipe.Inherit ? weight : null, cause);
        }

        if (recipe.Tool is { } tool && ToolOfKind(c, tool, recipe.ToolTier) is { } usedTool && game.Items.Wear(usedTool, 1, cause))
        {
            c.Say($"{Text.Capitalise(game.Items.Definite(usedTool))} breaks.");
        }

        game.Skills.Practise(c.Actor.Id, skill, cause: cause);
        c.Elapsed = TimeSpan.FromMinutes(Math.Max(1, recipe.Minutes / (1 + (level / 50.0))));
        var what = ItemService.Counted(product, recipe.Count);
        var how = product.Stats.Count == 0 ? string.Empty
            : quality switch { >= 1.1 => " It's fine work.", < 0.85 => " It's rough, but it'll do.", _ => string.Empty };
        c.Say(dropped > 0 ? $"You make {what}, and set it down as you can't carry any more.{how}" : $"You make {what}.{how}");
    }

    /// <summary>Lists what you know how to make, and whether you could make it here and now.</summary>
    private static void Recipes(ActionContext c)
    {
        var game = c.Game;
        var carried = game.Items.AllCarried(c.Actor).ToList();
        var lines = Crafting.Known(game, c.Actor)
            .Where(r => game.Content.Items.ContainsKey(r.Makes))
            .OrderBy(r => game.Content.Items[r.Makes].Name, StringComparer.Ordinal)
            .Select(r =>
            {
                var name = game.Content.Items[r.Makes].Name;
                var missing = Crafting.Missing(game, c.Actor, r, carried);
                var level = game.Skills.Level(c.Actor.Id, r.Skill.IsEmpty ? Crafting.Skill : r.Skill);
                return level < r.MinSkill ? $"{name} (needs more skill)"
                    : missing.Count == 0 ? $"{name} (ready)"
                    : $"{name} (needs {Text.List(missing)})";
            })
            .ToList();
        c.Say(lines.Count == 0 ? "You don't know how to make anything yet." : "You know how to make: " + string.Join("; ", lines) + ".");
    }

    private static bool Available(GameSession game, Place place, BlockPos standing, IReadOnlyDictionary<string, string> parameters)
    {
        if (parameters.GetValueOrDefault("tags") is { } tags
            && tags.Split(' ', ',', StringSplitOptions.RemoveEmptyEntries).Any(t => place.Area?.Tags.Contains(t) == true))
        {
            return true;
        }

        if (parameters.GetValueOrDefault("near") is not { } near)
        {
            return false;
        }

        var materials = near.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries).Select(m => Id.Qualify(m, "base")).ToHashSet();
        for (var dx = -4; dx <= 4; dx++)
        {
            for (var dy = -4; dy <= 4; dy++)
            {
                for (var dz = -2; dz <= 4; dz++)
                {
                    var p = standing.Offset(dx, dy, dz);
                    if (game.Blocks.Bounds.Contains(p) && materials.Contains(game.Blocks.MaterialAt(p).Id))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private static BlockPos? NearestTrunk(VoxelWorld world, BlockPos standing, int reach)
    {
        BlockPos? best = null;
        var bestDistance = int.MaxValue;
        for (var dx = -reach; dx <= reach; dx++)
        {
            for (var dy = -reach; dy <= reach; dy++)
            {
                for (var dz = -1; dz <= 1; dz++)
                {
                    var p = standing.Offset(dx, dy, dz);
                    if (!world.Bounds.Contains(p) || world.MaterialAt(p).Id != Wood || world.MaterialAt(p.Below).Id == Wood || !HasCrown(world, p))
                    {
                        continue;
                    }

                    var distance = (dx * dx) + (dy * dy) + (dz * dz);
                    if (distance < bestDistance)
                    {
                        best = p;
                        bestDistance = distance;
                    }
                }
            }
        }

        return best;
    }

    /// <summary>A trunk has leaves at its top; a timber wall doesn't.</summary>
    private static bool HasCrown(VoxelWorld world, BlockPos trunk)
    {
        var top = trunk;
        while (world.MaterialAt(top.Above).Id == Wood)
        {
            top = top.Above;
        }

        return new[] { top.Above, top.Offset(1, 0, 0), top.Offset(-1, 0, 0), top.Offset(0, 1, 0), top.Offset(0, -1, 0) }
            .Any(p => world.Bounds.Contains(p) && world.MaterialAt(p).Id == Leaves);
    }

    private static string Count(int n, string noun) => n == 1 ? $"one {noun}" : $"{Text.Number(n)} {noun}s";
}
