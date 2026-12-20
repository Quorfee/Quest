using System.Globalization;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Time;
using Quest.Engine.World;

namespace Quest.Engine.Runtime;

/// <summary>
/// Relationships and social clusters: households make spouses, siblings, parents and children;
/// neighbours with things in common become friends, and those at odds become rivals or enemies.
/// Bonds are facts between two people and regard is a pairwise ledger stat, so both are saved,
/// explained and undone like everything else. Regard grows from time spent together and from
/// meeting each other's needs, and bonds shape how people react when one of them is wronged.
/// </summary>
public sealed partial class PeopleService
{
    public static readonly Id BondFact = Id.Of("base", "bond");
    internal static readonly Id BondHourFact = Id.Of("base", "bond-hour");

    /// <summary>The kinds of bond, closest first.</summary>
    public static class Bonds
    {
        public const string Spouse = "spouse";
        public const string Parent = "parent";
        public const string Child = "child";
        public const string Sibling = "sibling";
        public const string Friend = "friend";
        public const string Rival = "rival";
        public const string Enemy = "enemy";

        public static readonly string[] Kin = [Spouse, Parent, Child, Sibling];

        /// <summary>The same bond seen from the other side.</summary>
        public static string Reverse(string bond) => bond switch
        {
            Parent => Child,
            Child => Parent,
            _ => bond,
        };

        /// <summary>How much the bond makes one care what happens to the other, -1 to 1.</summary>
        public static double Closeness(string? bond) => bond switch
        {
            Spouse or Parent or Child => 1,
            Sibling => 0.8,
            Friend => 0.5,
            Rival => -0.3,
            Enemy => -0.7,
            _ => 0,
        };
    }

    /// <summary>Regard at or above this between neighbours makes them friends; below the negative, rivals; below <see cref="EnemyAt"/>, enemies.</summary>
    public const double FriendAt = 30;

    public const double RivalAt = -20;

    public const double EnemyAt = -50;

    /// <summary>The bond from one person to another, or null.</summary>
    public string? BondBetween(Entity a, Entity b) => Game.World.Fact(new FactKey(BondFact, a.Id, b.Id));

    /// <summary>Everyone bonded to them, closest first.</summary>
    public IReadOnlyList<(Entity Other, string Bond)> BondsOf(Entity npc) =>
        [.. Game.World.Facts
            .Where(f => f.Key.Fact == BondFact && f.Key.Subject == npc.Id && Game.World.Find(f.Key.Other) is not null)
            .Select(f => (Other: Game.World[f.Key.Other], Bond: f.Value))
            .OrderByDescending(b => Bonds.Closeness(b.Bond))
            .ThenByDescending(b => RegardFor(npc, b.Other))
            .ThenBy(b => b.Other.Id.Value)];

    /// <summary>Makes a bond both ways, with regard to match unless they already feel strongly.</summary>
    public void Bind(Entity a, Entity b, string bond, Cause cause)
    {
        Game.Ledger.SetFact(new FactKey(BondFact, a.Id, b.Id), bond, cause);
        Game.Ledger.SetFact(new FactKey(BondFact, b.Id, a.Id), Bonds.Reverse(bond), cause);
        var warmth = bond switch
        {
            Bonds.Spouse => 70,
            Bonds.Parent or Bonds.Child => 60,
            Bonds.Sibling => 45,
            Bonds.Friend => 40,
            Bonds.Rival => -30,
            Bonds.Enemy => -60,
            _ => 0,
        };
        foreach (var (from, to) in new[] { (a, b), (b, a) })
        {
            if (Math.Abs(RegardFor(from, to)) < Math.Abs(warmth))
            {
                Game.Ledger.SetBase(from.Id, new StatKey(Regard, to.Id), warmth, cause);
            }
        }
    }

    /// <summary>
    /// The person best placed to take up someone's role if they are gone: their kin first, then
    /// friends, then whoever thought most of them. Quests re-cast roles through this.
    /// </summary>
    public Entity? Successor(Entity holder) =>
        BondsOf(holder)
            .Where(b => !b.Other.Flag(Props.Dead) && b.Other.Kind == EntityKind.Npc && Bonds.Closeness(b.Bond) > 0)
            .Select(b => b.Other)
            .FirstOrDefault()
        ?? Game.World.Entities
            .Where(e => e.Kind == EntityKind.Npc && e != holder && !e.Flag(Props.Dead) && RegardFor(e, holder) > 0)
            .OrderByDescending(e => RegardFor(e, holder))
            .ThenBy(e => e.Id.Value)
            .FirstOrDefault();

    /// <summary>
    /// Builds the social web of a group of neighbours: households first (spouses, siblings,
    /// parents and children), then friends and rivals from what they have in common.
    /// </summary>
    internal void Cluster(IReadOnlyList<Entity> people, string key, Cause cause)
    {
        var random = Seeded(Game.Seed, "cluster:" + key);

        // Households.
        foreach (var household in people.Where(p => p.Property(HouseholdProp) is not null).GroupBy(p => p.Property(HouseholdProp)!).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            var members = household.OrderByDescending(m => AgeOf(m) ?? 0).ThenBy(m => m.Id.Value).ToList();
            for (var i = 0; i < members.Count; i++)
            {
                for (var j = i + 1; j < members.Count; j++)
                {
                    var (older, younger) = (members[i], members[j]);
                    if (BondBetween(older, younger) is not null)
                    {
                        continue;
                    }

                    var gap = (AgeOf(older) ?? 30) - (AgeOf(younger) ?? 30);
                    var spouses = i == 0 && j == 1 && gap < 15 && BondsOf(older).All(b => b.Bond != Bonds.Spouse) && random.NextDouble() < 0.7;
                    Bind(older, younger, spouses ? Bonds.Spouse : gap >= 18 ? Bonds.Parent : Bonds.Sibling, cause);
                }
            }
        }

        // Neighbours: affinity from shared leanings, trade and culture, and a little chance.
        var pairs = new List<(Entity A, Entity B, double Affinity)>();
        for (var i = 0; i < people.Count; i++)
        {
            for (var j = i + 1; j < people.Count; j++)
            {
                var (a, b) = (people[i], people[j]);
                if (BondBetween(a, b) is not null)
                {
                    continue;
                }

                pairs.Add((a, b, Affinity(a, b) + random.Next(-15, 16)));
            }
        }

        var friends = new Dictionary<Entity, int>();
        var rivals = new Dictionary<Entity, int>();
        foreach (var (a, b, affinity) in pairs.OrderByDescending(p => p.Affinity).ThenBy(p => p.A.Id.Value).ThenBy(p => p.B.Id.Value))
        {
            if (affinity >= FriendAt && friends.GetValueOrDefault(a) < 2 && friends.GetValueOrDefault(b) < 2)
            {
                Bind(a, b, Bonds.Friend, cause);
                friends[a] = friends.GetValueOrDefault(a) + 1;
                friends[b] = friends.GetValueOrDefault(b) + 1;
            }
        }

        foreach (var (a, b, affinity) in pairs.OrderBy(p => p.Affinity).ThenBy(p => p.A.Id.Value).ThenBy(p => p.B.Id.Value))
        {
            if (affinity <= RivalAt && rivals.GetValueOrDefault(a) < 1 && rivals.GetValueOrDefault(b) < 1)
            {
                Bind(a, b, affinity <= EnemyAt ? Bonds.Enemy : Bonds.Rival, cause);
                rivals[a] = rivals.GetValueOrDefault(a) + 1;
                rivals[b] = rivals.GetValueOrDefault(b) + 1;
            }
        }
    }

    /// <summary>How well two people would get on, from their characteristics.</summary>
    public double Affinity(Entity a, Entity b)
    {
        var shared = Leanings(a).Intersect(Leanings(b)).Count();
        var score = (shared - 2) * 10.0;
        if (OccupationOf(a) is { } trade && trade == OccupationOf(b))
        {
            // The same trade makes friends of the generous and rivals of the greedy.
            score += Leans(a, "greedy") && Leans(b, "greedy") ? -25 : 10;
        }

        if (CultureOf(a) is { } culture && culture == CultureOf(b))
        {
            score += 5;
        }

        // Faction and faith: fellows draw together, rivals and the differently devout apart.
        var factions = Game.Factions;
        if (factions.FactionOf(a) is { } fa && factions.FactionOf(b) is { } fb)
        {
            score += fa == fb ? 10 : factions.AtOdds(fa, fb) ? -20 : factions.Allied(fa, fb) ? 5 : 0;
        }

        if (factions.FaithOf(a) is { } ga && factions.FaithOf(b) is { } gb)
        {
            score += ga == gb ? 5 : Leans(a, "pious") || Leans(b, "pious") ? -8 : 0;
        }

        return score;
    }

    /// <summary>
    /// Once an hour of game time, people sharing a place warm (or cool) to each other by their
    /// affinity, and anyone eating or drinking where someone works warms to them for it.
    /// </summary>
    internal void Mingle(Cause cause)
    {
        var hour = (Game.Clock.Now.TotalSeconds / GameTime.SecondsPerHour).ToString(CultureInfo.InvariantCulture);
        var key = new FactKey(BondHourFact, EntityId.None);
        if (Game.World.Fact(key) == hour)
        {
            return;
        }

        Game.Ledger.SetFact(key, hour, cause);
        var awake = Game.World.Entities
            .Where(e => e.Kind == EntityKind.Npc && !e.Flag(Props.Dead) && !e.Flag(Asleep) && e.Position is not null)
            .GroupBy(e => Game.PlaceOf(e))
            .Where(g => g.Key is not null && g.Count() > 1);
        foreach (var group in awake)
        {
            var here = group.OrderBy(e => e.Id.Value).Take(10).ToList();
            foreach (var a in here)
            {
                foreach (var b in here.Where(b => b != a))
                {
                    var served = a.Property(ActivityProp) is { } doing && (doing.StartsWith("eat@", StringComparison.Ordinal) || doing.StartsWith("drink@", StringComparison.Ordinal))
                        && b.Property(ActivityProp)?.EndsWith("@work", StringComparison.Ordinal) == true;
                    var change = (Affinity(a, b) / 20.0) + (served ? 1 : 0);
                    if (Math.Abs(change) >= 0.25)
                    {
                        Game.Ledger.Adjust(a.Id, new StatKey(Regard, b.Id), Math.Round(change, 2), cause);
                    }

                    UpdateBond(a, b, cause);
                }
            }
        }
    }

    /// <summary>Neighbours become friends or rivals when their regard crosses the line; kin stay kin.</summary>
    private void UpdateBond(Entity a, Entity b, Cause cause)
    {
        var bond = BondBetween(a, b);
        if (bond is not null && Bonds.Kin.Contains(bond))
        {
            return;
        }

        var regard = Math.Min(RegardFor(a, b), RegardFor(b, a));
        var worst = Math.Max(RegardFor(a, b), RegardFor(b, a));
        var next = regard >= FriendAt ? Bonds.Friend : worst <= EnemyAt ? Bonds.Enemy : worst <= RivalAt ? Bonds.Rival : bond;
        if (next != bond && next is not null)
        {
            Game.Ledger.SetFact(new FactKey(BondFact, a.Id, b.Id), next, cause);
            Game.Ledger.SetFact(new FactKey(BondFact, b.Id, a.Id), next, cause);
        }
    }

    /// <summary>
    /// Someone has been wronged by the player: they think less of the player, and so does everyone
    /// who cares about them, while their enemies don't mind at all. Kin who see it turn on the player.
    /// Returns the people who turned hostile.
    /// </summary>
    public IReadOnlyList<Entity> Wronged(Entity victim, double severity, Cause cause)
    {
        var player = Game.Player;
        Game.Ledger.Adjust(victim.Id, new StatKey(Regard, player.Id), -severity, cause);
        var hostile = new List<Entity>();
        var place = Game.PlaceOf(victim);
        foreach (var (other, bond) in BondsOf(victim).Where(b => b.Other.Kind == EntityKind.Npc && !b.Other.Flag(Props.Dead)))
        {
            var closeness = Bonds.Closeness(bond);
            Game.Ledger.Adjust(other.Id, new StatKey(Regard, player.Id), Math.Round(-severity * closeness, 1), cause);
            if (Bonds.Kin.Contains(bond) && Game.PlaceOf(other) == place && !other.Flag(Props.Hostile) && !other.Flag(Asleep))
            {
                Game.Ledger.SetFlag(other.Id, Props.Hostile, true, cause);
                hostile.Add(other);
            }
        }

        return hostile;
    }

    /// <summary>"my brother", "my friend": how they speak of someone they are bonded to.</summary>
    public string? CallsThem(Entity npc, Entity other)
    {
        var bond = BondBetween(npc, other);
        var pronoun = other.Property(PronounProp);
        var word = bond switch
        {
            Bonds.Spouse => pronoun switch { "he" => "husband", "she" => "wife", _ => "spouse" },
            Bonds.Parent => pronoun switch { "he" => "son", "she" => "daughter", _ => "child" },
            Bonds.Child => pronoun switch { "he" => "father", "she" => "mother", _ => "parent" },
            Bonds.Sibling => pronoun switch { "he" => "brother", "she" => "sister", _ => "sibling" },
            Bonds.Friend => "friend",
            Bonds.Rival => "rival",
            Bonds.Enemy => "enemy",
            _ => null,
        };
        return word is null ? null : $"my {word}";
    }
}
