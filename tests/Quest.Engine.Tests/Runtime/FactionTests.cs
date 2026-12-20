using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class FactionTests
{
    private static readonly Cause Test = Cause.Of("test");
    private static readonly Lazy<GameContent> Isle = new(() => PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "isle"));

    private static GameSession NewIsle(int seed = 1)
    {
        var game = new GameSession(Isle.Value, seed);
        game.Begin();
        return game;
    }

    private static List<Entity> Folk(GameSession game) =>
        [.. game.World.Entities.Where(e => e.Kind == EntityKind.Npc).OrderBy(e => e.Id.Value)];

    private static FactionDefinition Faction(GameSession game, string name) => game.Content.Factions[Id.Of("isle", name)];

    private static Entity Member(GameSession game, string faction) =>
        Folk(game).FirstOrDefault(n => game.Factions.FactionOf(n)?.Id.Name == faction)
        ?? Assign(game, Folk(game)[0], faction);

    private static Entity Assign(GameSession game, Entity npc, string faction)
    {
        game.Ledger.SetProperty(npc.Id, Factions.FactionProp, Id.Of("isle", faction).ToString(), Test);
        return npc;
    }

    [Fact]
    public void Islanders_get_factions_and_faiths_from_their_culture_and_trade()
    {
        var game = NewIsle();
        var folk = Folk(game);

        Assert.Contains(folk, n => game.Factions.FaithOf(n) is not null);
        Assert.Contains(folk, n => game.Factions.FactionOf(n) is null);
        Assert.All(folk.Where(n => game.People.OccupationOf(n)?.Id.Name == "guard"), g => Assert.Equal("crown", game.Factions.FactionOf(g)?.Id.Name));
        Assert.All(folk.Where(n => game.People.OccupationOf(n)?.Id.Name == "merchant"), m => Assert.Equal("guild", game.Factions.FactionOf(m)?.Id.Name));
    }

    [Fact]
    public void The_same_seed_makes_the_same_loyalties()
    {
        var one = Folk(NewIsle(seed: 4)).Select(n => (n.Property(Factions.FactionProp), n.Property(Factions.FaithProp)));
        var two = Folk(NewIsle(seed: 4)).Select(n => (n.Property(Factions.FactionProp), n.Property(Factions.FaithProp)));

        Assert.Equal(one, two);
    }

    [Fact]
    public void Harming_a_member_turns_their_faction_and_allies_against_you_and_pleases_rivals()
    {
        var game = NewIsle();
        var warden = Member(game, "crown");

        game.Factions.Witnessed("attack", warden, [warden], Test);

        Assert.Equal(-8, game.Factions.Standing(Faction(game, "crown")));
        Assert.Equal(5 - 4, game.Factions.Standing(Faction(game, "guild")));
        Assert.Equal(-5 + 4, game.Factions.Standing(Faction(game, "clans")));
    }

    [Fact]
    public void An_unseen_deed_changes_nothing()
    {
        var game = NewIsle();
        var warden = Member(game, "crown");

        game.Factions.Witnessed("attack", warden, [], Test);

        Assert.Equal(0, game.Factions.Standing(Faction(game, "crown")));
        Assert.DoesNotContain(game.World.Entities, e => e.Kind == EntityKind.Group);
    }

    [Fact]
    public void Standing_colours_how_warmly_every_member_treats_you()
    {
        var game = NewIsle();
        var warden = Member(game, "crown");
        var before = game.People.RegardFor(warden, game.Player);

        game.Factions.Shift(Faction(game, "crown"), 40, Test, spread: false);

        Assert.Equal(Math.Min(100, before + (40 * Factions.FactionWeight)), game.People.RegardFor(warden, game.Player), 3);
    }

    [Fact]
    public void The_faithful_hold_forbidden_deeds_against_you()
    {
        var game = NewIsle();
        var witness = Folk(game)[0];
        game.Ledger.SetProperty(witness.Id, Factions.FaithProp, "isle:tide", Test);
        var tide = game.Content.Faiths[Id.Of("isle", "tide")];

        game.Factions.Witnessed("insult", witness, [witness], Test);

        Assert.Equal(Factions.Sacrilege, game.Factions.Standing(tide));
    }

    [Fact]
    public void Reputation_says_where_you_stand()
    {
        var game = NewIsle();
        Assert.Contains("No faction or faith", game.Submit("reputation").Text, StringComparison.Ordinal);

        game.Factions.Shift(Faction(game, "clans"), -40, Test, spread: false);

        Assert.Contains("To the Hill Clans you are disliked.", game.Submit("reputation").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Praying_at_a_priests_house_blesses_you_once_a_day()
    {
        var game = NewIsle();
        var priest = Folk(game).FirstOrDefault(n => game.People.OccupationOf(n)?.Id.Name == "priest" && game.Factions.FaithOf(n) is not null);
        if (priest is null)
        {
            priest = Folk(game).First(n => game.People.HomeOf(n) is not null);
            game.Ledger.SetProperty(priest.Id, PeopleService.OccupationProp, "base:priest", Test);
            game.Ledger.SetProperty(priest.Id, Factions.FaithProp, "isle:hearth", Test);
        }

        game.Ledger.SetPosition(game.Player.Id, game.People.HomeOf(priest)!.Value, Test);
        var faith = game.Factions.FaithOf(priest)!;
        Assert.Equal(faith, game.Factions.ShrineHere());

        Assert.Contains("You kneel and pray", game.Submit("pray").Text, StringComparison.Ordinal);
        Assert.Equal(3, game.Factions.Standing(faith));
        Assert.Contains("had today's blessing", game.Submit("pray").Text, StringComparison.Ordinal);
        Assert.Equal(3, game.Factions.Standing(faith));
    }

    [Fact]
    public void Away_from_shrines_and_holy_sites_nothing_answers()
    {
        var game = NewIsle();
        var island = game.Overland.Island!;
        var faiths = game.Content.Faiths.Values.SelectMany(f => f.Holy).ToHashSet();
        var plain = island.Plan.Settlements.FirstOrDefault(s => !faiths.Contains(s.Reason.ToString().ToLowerInvariant()) && !faiths.Contains(s.Kind.ToString().ToLowerInvariant()));
        Assert.NotNull(plain);
        game.Ledger.SetPosition(game.Player.Id, island.StartIn(plain), Test);

        Assert.Contains("this is no shrine", game.Submit("pray").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Members_talk_about_their_own_faction_and_their_rivals()
    {
        var game = NewIsle();
        var warden = Member(game, "crown");
        var knowledge = game.Conversation.KnowledgeOf(warden);

        Assert.Contains(knowledge, k => k.Topic == "faction-crown" && k.Says.StartsWith("I'm one of the Crown's Wardens", StringComparison.Ordinal));
        Assert.Contains(knowledge, k => k.Topic == "faction-clans" && k.Says.Contains("Don't talk to me", StringComparison.Ordinal));
        Assert.Contains(knowledge, k => k.Topic == "faction-guild" && k.Says.Contains("good people", StringComparison.Ordinal));
    }

    [Fact]
    public void A_story_without_factions_is_untouched()
    {
        var game = Sample.NewGame();
        game.Begin();

        Assert.All(Folk(game), n => Assert.Null(n.Property(Factions.FactionProp)));
        Assert.Contains("nobody in particular", game.Submit("pray").Text, StringComparison.Ordinal);
    }
}
