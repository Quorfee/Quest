using System.Globalization;
using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Time;

namespace Quest.Engine.Runtime;

/// <summary>
/// Factions, faiths and reputation. NPCs belong to a faction and follow a faith, drawn from their
/// culture and occupation unless the pack says. Each faction and faith is a group entity, and its
/// standing with the player is that group's pairwise Respect towards them. Standing colours how
/// warmly every member treats you, and it moves with what members see you do: harm one and the
/// whole faction hears of it, their allies with them, their rivals quietly pleased. Faiths hold
/// against you what they forbid, and bless you when you pray at a shrine or holy site.
/// </summary>
public sealed class Factions(GameSession game)
{
    internal static readonly Id FactionProp = Id.Of("base", "faction");
    internal static readonly Id FaithProp = Id.Of("base", "faith");
    internal static readonly Id GroupProp = Id.Of("base", "group");
    internal static readonly Id PrayedProp = Id.Of("base", "prayed");

    /// <summary>How much a faction's standing colours a member's regard for the player.</summary>
    public const double FactionWeight = 0.5;

    /// <summary>How much a faith's standing colours a follower's regard for the player.</summary>
    public const double FaithWeight = 0.3;

    /// <summary>How each kind of witnessed deed against a member moves their faction's standing.</summary>
    public static readonly IReadOnlyDictionary<string, double> Deeds = new Dictionary<string, double>(StringComparer.Ordinal)
    {
        ["attack"] = -8,
        ["death"] = -30,
        ["kindness"] = 3,
        ["insult"] = -3,
    };

    /// <summary>How far a forbidden deed seen by the faithful sets their faith against you.</summary>
    public const double Sacrilege = -10;

    public FactionDefinition? FactionOf(Entity npc) =>
        npc.Property(FactionProp) is { } id ? game.Content.Factions.GetValueOrDefault(Id.Parse(id)) : null;

    public FaithDefinition? FaithOf(Entity npc) =>
        npc.Property(FaithProp) is { } id ? game.Content.Faiths.GetValueOrDefault(Id.Parse(id)) : null;

    public IEnumerable<Entity> Members(FactionDefinition faction) =>
        game.World.Entities.Where(e => e.Kind == EntityKind.Npc && !e.Flag(Props.Dead) && e.Property(FactionProp) == faction.Id.ToString());

    /// <summary>Gives a new NPC a faction and a faith: authored, then by occupation, then drawn from their culture.</summary>
    internal void Assign(Entity npc, NpcDefinition definition, CultureDefinition culture, OccupationDefinition occupation, Random dice, Cause cause)
    {
        var faction = !definition.Faction.IsEmpty ? game.Content.Factions.GetValueOrDefault(definition.Faction)
            : game.Content.Factions.Values.OrderBy(f => f.Id).FirstOrDefault(f => f.Occupations.Any(o => Id.Qualify(o, f.Id.Namespace) == occupation.Id))
            ?? Draw(culture.Factions, culture.Id.Namespace, game.Content.Factions, dice);
        if (faction is not null)
        {
            game.Ledger.SetProperty(npc.Id, FactionProp, faction.Id.ToString(), cause);
        }

        // A faction that keeps a faith brings most of its people to it.
        var faith = !definition.Faith.IsEmpty ? game.Content.Faiths.GetValueOrDefault(definition.Faith)
            : faction is { Faith.IsEmpty: false } && dice.NextDouble() < 0.8 ? game.Content.Faiths.GetValueOrDefault(faction.Faith)
            : Draw(culture.Faiths, culture.Id.Namespace, game.Content.Faiths, dice);
        if (faith is not null)
        {
            game.Ledger.SetProperty(npc.Id, FaithProp, faith.Id.ToString(), cause);
        }
    }

    private static T? Draw<T>(IReadOnlyDictionary<string, double> weights, string pack, IReadOnlyDictionary<Id, T> all, Random dice)
        where T : class
    {
        if (weights.Count == 0)
        {
            return null;
        }

        var ordered = weights.Where(w => w.Value > 0).OrderBy(w => w.Key, StringComparer.Ordinal).ToList();
        var roll = dice.NextDouble() * ordered.Sum(w => w.Value);
        foreach (var (key, weight) in ordered)
        {
            roll -= weight;
            if (roll < 0)
            {
                return key == "none" ? null : all.GetValueOrDefault(Id.Qualify(key, pack));
            }
        }

        return null;
    }

    /// <summary>The entity standing for a faction or faith, made the first time it is needed.</summary>
    public Entity Group(IDefinition group, string name, double standing)
    {
        var key = group.Id.ToString();
        if (game.World.Entities.FirstOrDefault(e => e.Kind == EntityKind.Group && e.Property(GroupProp) == key) is { } existing)
        {
            return existing;
        }

        var cause = Cause.Of($"{name} takes note of you");
        var entity = game.Ledger.Spawn(EntityKind.Group, name, EntityId.None, cause);
        game.Ledger.SetProperty(entity.Id, GroupProp, key, cause);
        game.Ledger.SetBase(entity.Id, new StatKey(CoreStats.Respect, game.Player.Id), standing, cause);
        return entity;
    }

    private Entity? Existing(Id id) =>
        game.World.Entities.FirstOrDefault(e => e.Kind == EntityKind.Group && e.Property(GroupProp) == id.ToString());

    /// <summary>How a faction regards the player, -100 to 100.</summary>
    public double Standing(FactionDefinition faction) =>
        Existing(faction.Id) is { } entity ? game.Stats.Value(entity.Id, new StatKey(CoreStats.Respect, game.Player.Id)) : faction.Standing;

    /// <summary>How a faith regards the player, -100 to 100.</summary>
    public double Standing(FaithDefinition faith) =>
        Existing(faith.Id) is { } entity ? game.Stats.Value(entity.Id, new StatKey(CoreStats.Respect, game.Player.Id)) : 0;

    /// <summary>Moves a faction's standing, and its allies' and rivals' with it.</summary>
    public void Shift(FactionDefinition faction, double delta, Cause cause, bool spread = true)
    {
        var entity = Group(faction, faction.Name, faction.Standing);
        game.Ledger.Adjust(entity.Id, new StatKey(CoreStats.Respect, game.Player.Id), delta, cause);
        if (!spread)
        {
            return;
        }

        foreach (var ally in Related(faction, faction.Allies))
        {
            Shift(ally, delta / 2, cause, spread: false);
        }

        foreach (var rival in Related(faction, faction.Rivals))
        {
            Shift(rival, -delta / 2, cause, spread: false);
        }
    }

    public void Shift(FaithDefinition faith, double delta, Cause cause)
    {
        var entity = Group(faith, faith.Name, 0);
        game.Ledger.Adjust(entity.Id, new StatKey(CoreStats.Respect, game.Player.Id), delta, cause);
    }

    private IEnumerable<FactionDefinition> Related(FactionDefinition faction, IEnumerable<string> ids) =>
        ids.Select(id => game.Content.Factions.GetValueOrDefault(Id.Qualify(id, faction.Id.Namespace))).OfType<FactionDefinition>();

    /// <summary>Whether two factions are at odds, either way round.</summary>
    public bool AtOdds(FactionDefinition a, FactionDefinition b) =>
        Related(a, a.Rivals).Contains(b) || Related(b, b.Rivals).Contains(a);

    public bool Allied(FactionDefinition a, FactionDefinition b) =>
        Related(a, a.Allies).Contains(b) || Related(b, b.Allies).Contains(a);

    /// <summary>What a member's faction and faith add to their regard for the player.</summary>
    public double Colour(Entity npc)
    {
        var colour = 0.0;
        if (FactionOf(npc) is { } faction)
        {
            colour += Standing(faction) * FactionWeight;
        }

        if (FaithOf(npc) is { } faith)
        {
            colour += Standing(faith) * FaithWeight;
        }

        return colour;
    }

    /// <summary>A deed was seen: the victim's faction, and any faith that forbids it, take note.</summary>
    internal void Witnessed(string kind, Entity subject, IReadOnlyList<Entity> witnesses, Cause cause)
    {
        if (witnesses.Count == 0)
        {
            return;
        }

        if (subject.Kind == EntityKind.Npc && FactionOf(subject) is { } faction && Deeds.TryGetValue(kind, out var delta))
        {
            Shift(faction, delta, cause);
        }

        foreach (var faith in witnesses.Select(FaithOf).OfType<FaithDefinition>().Distinct().Where(f => f.Forbids.Contains(kind)))
        {
            Shift(faith, kind == "death" ? Sacrilege * 2 : Sacrilege, cause);
        }
    }

    /// <summary>"revered", "liked", "distrusted"...</summary>
    public static string Word(double standing) => standing switch
    {
        >= 60 => "revered",
        >= 25 => "well liked",
        >= 10 => "welcome",
        > -10 => "a stranger",
        > -25 => "distrusted",
        > -60 => "disliked",
        _ => "hated",
    };

    /// <summary>The factions and faiths the player has had dealings with, and how they stand.</summary>
    public string Reputation()
    {
        var lines = new List<string>();
        foreach (var group in game.World.Entities.Where(e => e.Kind == EntityKind.Group).OrderBy(e => e.Id.Value))
        {
            var standing = game.Stats.Value(group.Id, new StatKey(CoreStats.Respect, game.Player.Id));
            lines.Add($"To {group.Name} you are {Word(standing)}.");
        }

        return lines.Count == 0 ? "No faction or faith has taken much notice of you yet." : string.Join(' ', lines);
    }

    /// <summary>The faith whose shrine or holy site the player is at, if any.</summary>
    public FaithDefinition? ShrineHere()
    {
        if (game.Content.Faiths.Count == 0)
        {
            return null;
        }

        var place = game.CurrentPlace;
        var tags = place?.Area?.Tags ?? [];

        // A place tagged shrine:<faith>, or a holy site by place id, settlement kind or reason.
        var here = new HashSet<string>(tags, StringComparer.Ordinal);
        if (place?.Area is { } area)
        {
            here.Add(area.Id.ToString());
            here.Add(area.Id.Name);
        }

        if (game.Player.Position is { } at && game.Overland.SettlementAt(at) is { } town)
        {
            here.Add(town.Kind.ToString().ToLowerInvariant());
            here.Add(town.Reason.ToString().ToLowerInvariant());
        }

        // A shrine first: a place tagged shrine:<faith>, or a priest's own house.
        var faiths = game.Content.Faiths.Values.OrderBy(f => f.Id).ToList();
        if (faiths.FirstOrDefault(f => here.Contains($"shrine:{f.Id.Name}") || here.Contains($"shrine:{f.Id}")) is { } shrine)
        {
            return shrine;
        }

        if (game.Player.Position is { } p && place?.IsCovered == true)
        {
            var priest = game.World.Entities.FirstOrDefault(e => e.Kind == EntityKind.Npc && !e.Flag(Props.Dead)
                && game.People.OccupationOf(e)?.Id.Name == "priest" && FaithOf(e) is not null
                && game.People.HomeOf(e) is { } home && Math.Abs(home.X - p.X) <= 4 && Math.Abs(home.Y - p.Y) <= 4 && Math.Abs(home.Z - p.Z) <= 2);
            if (priest is not null)
            {
                return FaithOf(priest);
            }
        }

        // Then a holy site: by place id, or a settlement's kind or reason.
        if (faiths.FirstOrDefault(f => f.Holy.Any(h => here.Contains(h) || here.Contains(Id.Qualify(h, f.Id.Namespace).ToString()))) is { } holy)
        {
            return holy;
        }

        // Any place tagged shrine is a shrine to the first faith, in a pack with just one.
        return tags.Contains("shrine") && game.Content.Faiths.Count == 1 ? game.Content.Faiths.Values.First() : null;
    }

    /// <summary>Praying: at a shrine or holy site, once a day, the faith blesses you and thinks better of you.</summary>
    public void Pray(ActionContext c)
    {
        if (ShrineHere() is not { } faith)
        {
            c.Say(game.Content.Faiths.Count == 0
                ? "You say a few quiet words to nobody in particular. You feel no different."
                : "You murmur a prayer, but this is no shrine, and nothing answers.");
            return;
        }

        var today = game.Clock.Now.Day.ToString(CultureInfo.InvariantCulture);
        var god = faith.God ?? faith.Name;
        if (c.Actor.Property(PrayedProp) == today)
        {
            c.Say($"You pray to {god} again. The quiet is pleasant, but you've had today's blessing.");
            return;
        }

        var cause = c.Cause($"you pray to {god}");
        c.Ledger.SetProperty(c.Actor.Id, PrayedProp, today, cause);
        if (Standing(faith) <= -25)
        {
            c.Say($"You kneel and pray to {god}, but the silence feels cold. Whatever you've done, it isn't forgotten.");
            Shift(faith, 2, cause);
            return;
        }

        foreach (var (stat, amount) in faith.Blessing.OrderBy(b => b.Key, StringComparer.Ordinal))
        {
            var id = Id.Qualify(stat, "base");
            if (game.Stats.Catalogue.Contains(id))
            {
                // Meters (warmth, hunger) are topped up for good; attributes are lifted for a day.
                var lasting = game.Stats.Catalogue[id].Kind == StatKind.Attribute ? Duration.For(game.Clock.Now, TimeSpan.FromDays(1)) : (Duration?)null;
                c.Ledger.Adjust(c.Actor.Id, id, amount, cause, lasting);
            }
        }

        Shift(faith, 3, cause);
        c.Say($"You kneel and pray to {god}. A calm settles over you{(faith.Blessing.Count > 0 ? ", and you feel the better for it" : string.Empty)}.");
    }
}
