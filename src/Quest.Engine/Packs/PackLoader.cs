using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.World;
using YamlDotNet.Core;

namespace Quest.Engine.Packs;

/// <summary>Every problem found while loading packs, reported together.</summary>
public sealed class PackLoadException(IReadOnlyList<string> errors)
    : Exception("The Quest packs could not be loaded:" + Environment.NewLine + string.Join(Environment.NewLine, errors.Select(e => " - " + e)))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// <summary>
/// Loads Quest packs: reads manifests, works out a load order from dependencies, merges every
/// pack's definitions (add, extend or override, with conflicts reported up front) and types them.
/// </summary>
/// <remarks>
/// Bare ids in a pack belong to that pack (<c>lamp</c> in pack <c>base</c> is <c>base:lamp</c>), and
/// references to another pack's things must be qualified. Handler names (behaviours, verb handlers)
/// are engine-provided in V1, so bare handler names mean <c>base</c>.
/// </remarks>
public static partial class PackLoader
{
    public const string ManifestFile = "pack.yaml";

    /// <summary>Loads the requested packs and everything they depend on from the available sources.</summary>
    public static GameContent Load(IReadOnlyList<IPackSource> available, params IEnumerable<string> requested)
    {
        var errors = new List<string>();
        var manifests = ReadManifests(available, errors);
        Fail(errors);

        var order = ResolveOrder(manifests, requested, errors);
        Fail(errors);

        var entries = Merge(order, manifests, errors);
        Fail(errors);

        var variants = ResolveVariants(entries, errors);
        Fail(errors);

        var content = new GameContent([.. order.Select(id => manifests[id].Manifest)]);
        foreach (var entry in entries.Values)
        {
            var family = variants[(entry.Kind, entry.Id)];
            try
            {
                var definition = (IDefinition)typeof(Yaml).GetMethod(nameof(Yaml.Convert))!
                    .MakeGenericMethod(entry.Kind.Type)
                    .Invoke(null, [family.Data, entry.Id.Namespace])!;
                content.Add(entry.Kind.Type, definition, entry.Provenance, family.Abstract, family.Lineage);
            }
            catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is YamlException or FormatException)
            {
                // Read back from the merged data, so any line number is not one in the author's file.
                errors.Add($"{entry.Kind.Singular} '{entry.Id}' ({entry.File}): {(ex.InnerException is YamlException yaml ? Problem(yaml) : ex.InnerException.Message)}");
            }
        }

        Fail(errors);
        Validate(content, errors);
        Fail(errors);
        return content;
    }

    /// <summary>Reads one pack's manifest, or null if it can't be read. For listing what is installed.</summary>
    public static PackManifest? ReadManifest(IPackSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        try
        {
            return Yaml.Read<PackManifest>(source.Read(ManifestFile), "base");
        }
        catch (Exception ex) when (ex is YamlException or FormatException or IOException or KeyNotFoundException)
        {
            return null;
        }
    }

    private static Dictionary<string, LoadedPack> ReadManifests(IReadOnlyList<IPackSource> sources, List<string> errors)
    {
        var packs = new Dictionary<string, LoadedPack>(StringComparer.Ordinal);
        foreach (var source in sources)
        {
            PackManifest manifest;
            try
            {
                manifest = Yaml.Read<PackManifest>(source.Read(ManifestFile), "base") with { Folder = (source as DirectoryPackSource)?.Location };
            }
            catch (Exception ex) when (ex is YamlException or FormatException or IOException or KeyNotFoundException)
            {
                errors.Add($"{source.Location}/{ManifestFile}: {Describe(ex)}");
                continue;
            }

            if (!Id.IsValidPart(manifest.Id))
            {
                errors.Add($"{source.Location}: pack id '{manifest.Id}' must be lower-case letters, digits and hyphens.");
            }
            else if (!packs.TryAdd(manifest.Id, new LoadedPack(manifest, source)))
            {
                errors.Add($"Pack '{manifest.Id}' is found twice: {packs[manifest.Id].Source.Location} and {source.Location}.");
            }
        }

        return packs;
    }

    private static List<string> ResolveOrder(Dictionary<string, LoadedPack> packs, IEnumerable<string> requested, List<string> errors)
    {
        // Gather the dependency closure, checking each requirement as we go.
        var needed = new SortedSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>();
        foreach (var id in requested)
        {
            if (!packs.ContainsKey(id))
            {
                errors.Add($"Pack '{id}' was asked for but is not installed.");
                continue;
            }

            pending.Push(id);
        }

        while (pending.TryPop(out var id))
        {
            if (!needed.Add(id))
            {
                continue;
            }

            foreach (var (dependency, requirement) in packs[id].Manifest.Depends)
            {
                if (!packs.TryGetValue(dependency, out var found))
                {
                    errors.Add($"Pack '{id}' needs pack '{dependency}' ({requirement}), which is not installed.");
                }
                else if (!requirement.IsSatisfiedBy(found.Manifest.Version))
                {
                    errors.Add($"Pack '{id}' needs '{dependency}' {requirement}, but version {found.Manifest.Version} is installed.");
                }
                else
                {
                    pending.Push(dependency);
                }
            }
        }

        // Kahn's algorithm, taking ready packs in name order so the load order is stable.
        var remaining = needed.ToDictionary(
            id => id,
            id => packs[id].Manifest.Depends.Keys.Count(needed.Contains),
            StringComparer.Ordinal);
        var order = new List<string>();
        var ready = new SortedSet<string>(remaining.Where(kv => kv.Value == 0).Select(kv => kv.Key), StringComparer.Ordinal);
        while (ready.Count > 0)
        {
            var next = ready.Min!;
            ready.Remove(next);
            order.Add(next);
            foreach (var dependent in needed.Where(d => packs[d].Manifest.Depends.ContainsKey(next)))
            {
                if (--remaining[dependent] == 0)
                {
                    ready.Add(dependent);
                }
            }
        }

        if (order.Count < needed.Count)
        {
            errors.Add($"Packs depend on each other in a loop: {string.Join(", ", needed.Except(order))}.");
        }

        return order;
    }

    private static Dictionary<(ContentKind Kind, Id Id), RawEntry> Merge(
        List<string> order,
        Dictionary<string, LoadedPack> packs,
        List<string> errors)
    {
        var entries = new Dictionary<(ContentKind, Id), RawEntry>();
        foreach (var packId in order)
        {
            var pack = packs[packId];
            var ancestors = Ancestors(packId, packs);
            foreach (var path in pack.Source.Files())
            {
                // A README is for people, not the game.
                if (path is ManifestFile or "README.md")
                {
                    continue;
                }

                foreach (var (kind, data) in ReadFile(pack.Source, path, errors))
                {
                    MergeEntry(entries, kind, data, packId, $"{packId}/{path}", ancestors, errors);
                }
            }
        }

        return entries;
    }

    private static List<(ContentKind Kind, Dictionary<object, object?> Data)> ReadFile(IPackSource source, string path, List<string> errors)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        var where = $"{source.Location}/{path}";
        var found = new List<(ContentKind Kind, Dictionary<object, object?> Data)>();
        try
        {
            if (extension is ".yaml" or ".yml")
            {
                if (Yaml.ReadUntyped(source.Read(path)) is not Dictionary<object, object?> root)
                {
                    errors.Add($"{where}: expected kinds at the top level (items:, verbs:, ...).");
                    return found;
                }

                foreach (var (key, value) in root)
                {
                    if (ContentKinds.Find(key.ToString()!) is not { } kind)
                    {
                        errors.Add($"{where}: '{key}' is not a kind of content.{Suggestion.For(key.ToString()!, ContentKinds.All.Select(k => k.Key))} Known kinds: {string.Join(", ", ContentKinds.All.Select(k => k.Key))}.");
                    }
                    else if (value is not List<object?> list || list.Any(e => e is not Dictionary<object, object?>))
                    {
                        errors.Add($"{where}: '{key}' should be a list of entries.");
                    }
                    else
                    {
                        found.AddRange(list.Cast<Dictionary<object, object?>>().Select(e => (kind, e)));
                    }
                }
            }
            else if (extension == ".md")
            {
                if (FrontMatter.Split(source.Read(path)) is not var (yaml, body)
                    || Yaml.ReadUntyped(yaml) is not Dictionary<object, object?> data)
                {
                    errors.Add($"{where}: a Markdown definition needs YAML front matter between '---' lines.");
                    return found;
                }

                // 'content:' names the kind of content. 'kind:' does too when it names one, which reads
                // well for most files; places use 'content: place' so 'kind: room' stays theirs.
                var key = data.ContainsKey("content") ? "content" : "kind";
                var kindName = data.GetValueOrDefault(key)?.ToString();
                if (kindName is null || ContentKinds.Find(kindName) is not { } kind)
                {
                    errors.Add($"{where}: front matter needs 'content:' (or 'kind:') naming a kind of content.");
                    return found;
                }

                data.Remove(key);
                if (body.Length > 0)
                {
                    data["description"] = Reflow(body);
                }

                data.TryAdd("id", Path.GetFileNameWithoutExtension(path));
                found.Add((kind, data));
            }
        }
        catch (YamlException ex)
        {
            errors.Add($"{where}: {Describe(ex)}");
        }

        return found;
    }

    private static void MergeEntry(
        Dictionary<(ContentKind, Id), RawEntry> entries,
        ContentKind kind,
        Dictionary<object, object?> data,
        string packId,
        string file,
        HashSet<string> ancestors,
        List<string> errors)
    {
        var rawId = data.GetValueOrDefault("id")?.ToString();
        if (string.IsNullOrWhiteSpace(rawId))
        {
            errors.Add($"{file}: a {kind.Singular} has no id.");
            return;
        }

        Id id;
        try
        {
            id = Id.Qualify(rawId, packId);
        }
        catch (FormatException ex)
        {
            errors.Add($"{file}: {ex.Message}");
            return;
        }

        var mode = data.GetValueOrDefault("mode")?.ToString() ?? "add";
        data.Remove("mode");
        data["id"] = id.ToString();
        entries.TryGetValue((kind, id), out var existing);
        if (id.Namespace != packId)
        {
            // Its bare names are this pack's, whichever pack's definition they go into.
            Namespacing.Qualify(data, kind.Type, packId);
        }

        switch (mode)
        {
            case "add" when existing is not null:
                errors.Add($"{file}: {kind.Singular} '{id}' is already defined by {existing.File}. Use 'mode: extend' or 'mode: override'.");
                break;
            case "add" when id.Namespace != packId:
                errors.Add($"{file}: pack '{packId}' cannot add '{id}' to another pack's namespace; give it a bare id.");
                break;
            case "add":
                entries[(kind, id)] = new RawEntry(kind, id, data, packId, file);
                break;
            case "extend" or "override" when existing is null:
                errors.Add($"{file}: cannot {mode} {kind.Singular} '{id}' because no loaded pack defines it.");
                break;
            case "extend":
                DeepMerge(existing!.Data, data);
                existing.ExtendedBy.Add(packId);
                break;
            case "override" when existing!.OverriddenBy is { } other && !ancestors.Contains(other):
                errors.Add($"{file}: pack '{packId}' and pack '{other}' both override {kind.Singular} '{id}', and neither depends on the other.");
                break;
            case "override":
                entries[(kind, id)] = existing with { Data = data, OverriddenBy = packId, File = file };
                break;
            default:
                errors.Add($"{file}: unknown mode '{mode}' on {kind.Singular} '{id}' (use add, extend or override).");
                break;
        }
    }

    /// <summary>Maps merge key by key, lists append new items, scalars are replaced.</summary>
    private static void DeepMerge(Dictionary<object, object?> target, Dictionary<object, object?> source)
    {
        foreach (var (key, value) in source)
        {
            if (key is "id")
            {
                continue;
            }

            switch (target.GetValueOrDefault(key), value)
            {
                case (Dictionary<object, object?> a, Dictionary<object, object?> b):
                    DeepMerge(a, b);
                    break;
                case (List<object?> a, List<object?> b):
                    a.AddRange(b.Where(item => !a.Contains(item)));
                    break;
                default:
                    target[key] = value;
                    break;
            }
        }
    }

    private static HashSet<string> Ancestors(string packId, Dictionary<string, LoadedPack> packs)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>(packs[packId].Manifest.Depends.Keys);
        while (pending.TryPop(out var id))
        {
            if (seen.Add(id) && packs.TryGetValue(id, out var pack))
            {
                foreach (var dependency in pack.Manifest.Depends.Keys)
                {
                    pending.Push(dependency);
                }
            }
        }

        return seen;
    }

    private static void Validate(GameContent content, List<string> errors)
    {
        void Check<T>(Id reference, string owner, bool groupAllowed = false)
            where T : class, IDefinition
        {
            if (reference.IsEmpty || content.Of<T>().ContainsKey(reference))
            {
                return;
            }

            if (!content.Groups<T>().ContainsKey(reference))
            {
                errors.Add($"{owner} refers to {ContentKinds.For<T>().Singular} '{reference}', which no loaded pack defines.{Suggestion.For(reference, content.Of<T>().Keys.Concat(content.Groups<T>().Keys))}");
            }
            else if (!groupAllowed)
            {
                errors.Add($"{owner} refers to {ContentKinds.For<T>().Singular} '{reference}', which is an abstract group; name one of its variants.");
            }
            else if (!content.Members<T>(reference).Any())
            {
                errors.Add($"{owner} refers to group '{reference}', which has no variants to use.");
            }
        }

        var perks = new Dictionary<Id, Id>();
        foreach (var skill in content.Skills.Values)
        {
            foreach (var stat in skill.GoverningStats)
            {
                Check<Stats.StatDefinition>(stat, $"Skill '{skill.Id}'");
            }

            foreach (var perk in skill.Perks)
            {
                if (!perks.TryAdd(perk.Id, skill.Id))
                {
                    errors.Add($"Perk '{perk.Id}' in skill '{skill.Id}' is already a perk of skill '{perks[perk.Id]}'.");
                }

                foreach (var stat in perk.Stats.Keys.Concat(perk.Needs.Keys))
                {
                    Check<Stats.StatDefinition>(Id.Qualify(stat, "base"), $"Perk '{perk.Id}'");
                }
            }
        }

        foreach (var perk in content.Skills.Values.SelectMany(s => s.Perks))
        {
            foreach (var required in perk.Requires.Where(r => !perks.ContainsKey(r)))
            {
                errors.Add($"Perk '{perk.Id}' requires perk '{required}', which no loaded skill has.");
            }
        }

        foreach (var material in content.Materials.Values)
        {
            Check<ItemDefinition>(material.Yields, $"Material '{material.Id}'");
        }

        foreach (var item in content.Items.Values)
        {
            foreach (var stat in item.Stats.Keys.Concat(item.Vary.Keys).Distinct())
            {
                Check<Stats.StatDefinition>(Id.Qualify(stat, "base"), $"Item '{item.Id}'");
            }

            foreach (var (name, effect) in item.Effects)
            {
                Check<Skills.SkillDefinition>(effect.Skill, $"Item '{item.Id}' effect '{name}'");
                Check<Stats.StatDefinition>(effect.Attribute, $"Item '{item.Id}' effect '{name}'");
                Check<Stats.StatDefinition>(effect.Stat, $"Item '{item.Id}' effect '{name}'");
            }
        }

        foreach (var recipe in content.Recipes.Values)
        {
            Check<ItemDefinition>(recipe.Makes, $"Recipe '{recipe.Id}'");
            if (content.Items.GetValueOrDefault(recipe.Makes) is { Unique: true })
            {
                errors.Add($"Recipe '{recipe.Id}' makes '{recipe.Makes}', which is unique and can't be made.");
            }

            Check<Skills.SkillDefinition>(recipe.Skill, $"Recipe '{recipe.Id}'");
            foreach (var ingredient in recipe.Needs.Keys)
            {
                Check<ItemDefinition>(Id.Qualify(ingredient, recipe.Id.Namespace), $"Recipe '{recipe.Id}'", groupAllowed: true);
            }
        }

        foreach (var place in content.Places.Values)
        {
            Check<PlaceDefinition>(place.Parent, $"Place '{place.Id}'");
            foreach (var item in place.Items)
            {
                Check<ItemDefinition>(item, $"Place '{place.Id}'");
            }

            foreach (var resource in place.Resources.Keys)
            {
                Check<ItemDefinition>(Id.Qualify(resource, place.Id.Namespace), $"Place '{place.Id}'");
            }

            foreach (var encounter in place.Encounters)
            {
                Check<CreatureDefinition>(encounter.Creature, $"Place '{place.Id}'");
            }
        }

        foreach (var travel in content.TravelEvents.Values)
        {
            Check<CreatureDefinition>(travel.Creature, $"Travel event '{travel.Id}'");
            foreach (var weather in travel.Weather)
            {
                Check<WeatherDefinition>(weather, $"Travel event '{travel.Id}'");
            }
        }

        foreach (var occupation in content.Occupations.Values)
        {
            if (!Runtime.PeopleService.WorkSites.Contains(occupation.Works))
            {
                errors.Add($"Occupation '{occupation.Id}' works '{occupation.Works}'. Use {string.Join(", ", Runtime.PeopleService.WorkSites)}.");
            }

            foreach (var item in occupation.Items)
            {
                Check<ItemDefinition>(item, $"Occupation '{occupation.Id}'");
            }

            foreach (var item in occupation.Sells.Keys)
            {
                Check<ItemDefinition>(Id.Qualify(item, occupation.Id.Namespace), $"Occupation '{occupation.Id}' sells");
            }

            foreach (var item in occupation.Buys.Where(b => b != "any"))
            {
                Check<ItemDefinition>(Id.Qualify(item, occupation.Id.Namespace), $"Occupation '{occupation.Id}' buys", groupAllowed: true);
            }
        }

        foreach (var npc in content.Npcs.Values)
        {
            var owner = $"NPC '{npc.Id}'";
            Check<SpeciesDefinition>(npc.Species, owner);
            Check<CultureDefinition>(npc.Culture, owner);
            Check<OccupationDefinition>(npc.Occupation, owner);
            Check<PlaceDefinition>(npc.Place, owner);
            Check<PlaceDefinition>(npc.Home, owner);
            if (npc.Place.IsEmpty && npc.LivesIn is null)
            {
                errors.Add($"{owner} needs a place, or on an island lives-in (start, a settlement kind such as town, or a reason such as harbour).");
            }
            else if (npc.LivesIn is { } livesIn && livesIn != "start"
                && !Enum.GetNames<SettlementKind>().Concat(Enum.GetNames<SiteReason>()).Contains(livesIn, StringComparer.OrdinalIgnoreCase))
            {
                errors.Add($"{owner} lives in '{livesIn}'. Use start, {string.Join(", ", Enum.GetNames<SettlementKind>().Select(n => n.ToLowerInvariant()))}, or {string.Join(", ", Enum.GetNames<SiteReason>().Select(n => n.ToLowerInvariant()))}.");
            }

            Check<WorldEventDefinition>(npc.Event, owner);
            Check<FactionDefinition>(npc.Faction, owner);
            Check<FaithDefinition>(npc.Faith, owner);
            foreach (var item in npc.Items)
            {
                Check<ItemDefinition>(item, owner);
            }
        }

        foreach (var radiant in content.Radiant.Values)
        {
            var owner = $"Radiant quest '{radiant.Id}'";
            if (radiant.Kind is not ("fetch" or "hunt"))
            {
                errors.Add($"{owner} has kind '{radiant.Kind}'. Known: fetch, hunt.");
            }

            foreach (var giver in radiant.Givers)
            {
                Check<OccupationDefinition>(Id.Qualify(giver, radiant.Id.Namespace), owner);
            }

            foreach (var want in radiant.Wants.Where(w => w != "trade"))
            {
                if (radiant.Kind == "hunt")
                {
                    Check<CreatureDefinition>(Id.Qualify(want, radiant.Id.Namespace), owner);
                }
                else
                {
                    Check<ItemDefinition>(Id.Qualify(want, radiant.Id.Namespace), owner, groupAllowed: true);
                }
            }
        }

        foreach (var faction in content.Factions.Values)
        {
            var owner = $"Faction '{faction.Id}'";
            Check<FaithDefinition>(faction.Faith, owner);
            foreach (var other in faction.Allies.Concat(faction.Rivals))
            {
                Check<FactionDefinition>(Id.Qualify(other, faction.Id.Namespace), owner);
            }

            foreach (var occupation in faction.Occupations)
            {
                Check<OccupationDefinition>(Id.Qualify(occupation, faction.Id.Namespace), owner);
            }
        }

        foreach (var culture in content.Cultures.Values)
        {
            foreach (var faith in culture.Faiths.Keys.Where(k => k != "none"))
            {
                Check<FaithDefinition>(Id.Qualify(faith, culture.Id.Namespace), $"Culture '{culture.Id}'");
            }

            foreach (var faction in culture.Factions.Keys.Where(k => k != "none"))
            {
                Check<FactionDefinition>(Id.Qualify(faction, culture.Id.Namespace), $"Culture '{culture.Id}'");
            }
        }

        foreach (var residents in content.Residents.Values)
        {
            var owner = $"Residents '{residents.Id}'";
            var pack = residents.Id.Namespace;
            foreach (var species in residents.Species.Keys)
            {
                Check<SpeciesDefinition>(Id.Qualify(species, pack), owner);
            }

            foreach (var culture in residents.Cultures.Keys)
            {
                Check<CultureDefinition>(Id.Qualify(culture, pack), owner);
            }

            foreach (var occupation in residents.Fixed.Keys.Concat(residents.Others.Keys))
            {
                Check<OccupationDefinition>(Id.Qualify(occupation, pack), owner);
            }
        }

        foreach (var worldEvent in content.Events.Values)
        {
            foreach (var culture in worldEvent.Cultures)
            {
                Check<CultureDefinition>(culture, $"Event '{worldEvent.Id}'");
            }
        }

        foreach (var creature in content.Creatures.Values)
        {
            foreach (var place in creature.Places)
            {
                Check<PlaceDefinition>(place, $"Creature '{creature.Id}'");
            }

            Check<ItemDefinition>(creature.Den, $"Creature '{creature.Id}' den");
            if (!creature.Den.IsEmpty && content.Items.GetValueOrDefault(creature.Den) is { } den && !den.Behaviours.ContainsKey("container"))
            {
                errors.Add($"Creature '{creature.Id}' has den '{creature.Den}', which isn't a container.");
            }

            if (creature.Active is not ("any" or "day" or "night"))
            {
                errors.Add($"Creature '{creature.Id}' is active '{creature.Active}'. Use any, day or night.");
            }

            foreach (var item in creature.Loot.Concat(creature.DenLoot))
            {
                Check<ItemDefinition>(item, $"Creature '{creature.Id}'");
            }
        }

        foreach (var quest in content.Quests.Values)
        {
            foreach (var stage in quest.Stages)
            {
                foreach (var condition in stage.When.SelectMany(w => w.Keys).Where(k => !QuestConditions.Contains(k)))
                {
                    errors.Add($"Quest '{quest.Id}' stage '{stage.Id}' uses unknown condition '{condition}'. Known: {string.Join(", ", QuestConditions)}.");
                }

                foreach (var (kind, role) in stage.When.SelectMany(w => w).Where(c => RoleConditions.Contains(c.Key) && !quest.Roles.ContainsKey(c.Value)))
                {
                    errors.Add($"Quest '{quest.Id}' stage '{stage.Id}' condition '{kind}' names role '{role}', which the quest doesn't define.");
                }

                foreach (var next in stage.Next.Where(n => quest.Stages.All(st => st.Id != n)))
                {
                    errors.Add($"Quest '{quest.Id}' stage '{stage.Id}' leads to stage '{next}', which the quest doesn't have.");
                }

                foreach (var item in stage.Gives)
                {
                    Check<ItemDefinition>(item, $"Quest '{quest.Id}' stage '{stage.Id}' gives");
                }

                foreach (var (item, role) in stage.Plants)
                {
                    Check<ItemDefinition>(Id.Qualify(item, quest.Id.Namespace), $"Quest '{quest.Id}' stage '{stage.Id}' plants");
                    if (!quest.Roles.ContainsKey(role))
                    {
                        errors.Add($"Quest '{quest.Id}' stage '{stage.Id}' plants '{item}' on role '{role}', which the quest doesn't define.");
                    }
                }

                foreach (var standing in stage.Standing.Keys.Where(k => !quest.Roles.ContainsKey(k)))
                {
                    var id = Id.Qualify(standing, quest.Id.Namespace);
                    if (!content.Factions.ContainsKey(id) && !content.Faiths.ContainsKey(id))
                    {
                        errors.Add($"Quest '{quest.Id}' stage '{stage.Id}' changes standing with '{standing}', which is no faction or faith.");
                    }
                }

                foreach (var after in stage.When.SelectMany(w => w).Where(c => c.Key == "after"))
                {
                    try
                    {
                        _ = Runtime.QuestSystem.Span(after.Value);
                    }
                    catch (FormatException e)
                    {
                        errors.Add($"Quest '{quest.Id}' stage '{stage.Id}' condition after: {e.Message}");
                    }
                }

                foreach (var fallback in stage.Fallbacks)
                {
                    try
                    {
                        _ = Runtime.QuestSystem.Span(fallback.After);
                    }
                    catch (FormatException e)
                    {
                        errors.Add($"Quest '{quest.Id}' stage '{stage.Id}' fallback: {e.Message}");
                    }
                }
            }

            foreach (var (name, role) in quest.Roles)
            {
                foreach (var step in role.Recast.Where(r => !RecastSteps.Contains(r)))
                {
                    errors.Add($"Quest '{quest.Id}' role '{name}' recasts by '{step}'. Known: {string.Join(", ", RecastSteps)}.");
                }
            }
        }
    }

    private static readonly string[] RoleConditions = ["gave-to", "near", "alive", "dead", "recast"];

    private static readonly string[] RecastSteps = ["kin", "friend", "heard", "faction", "occupation", "fond", "anyone"];

    private static readonly string[] QuestConditions = ["fact", "not-fact", "has", "in", "at", "gave", "gave-to", "near", "alive", "dead", "recast", "stage", "not-stage", "after"];

    /// <summary>Joins wrapped lines into paragraphs, keeping blank lines as paragraph breaks.</summary>
    internal static string Reflow(string text) =>
        string.Join("\n\n", text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => string.Join(' ', p.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))));

    private static void Fail(List<string> errors)
    {
        if (errors.Count > 0)
        {
            throw new PackLoadException(errors);
        }
    }

    private static string Describe(Exception ex) => ex switch
    {
        YamlException yaml => $"line {yaml.Start.Line}: {Problem(yaml)}",
        _ => ex.Message,
    };

    private static string Problem(YamlException ex)
    {
        var message = ex.InnerException?.Message ?? ex.Message;
        return Suggestion.FieldProblem(message) ?? Suggestion.FieldProblem(ex.Message) ?? message;
    }

    private sealed record LoadedPack(PackManifest Manifest, IPackSource Source);

    private sealed record RawEntry(ContentKind Kind, Id Id, Dictionary<object, object?> Data, string DefinedBy, string File)
    {
        public List<string> ExtendedBy { get; init; } = [];

        public string? OverriddenBy { get; init; }

        public Provenance Provenance => new(DefinedBy, File, ExtendedBy, OverriddenBy);
    }
}
