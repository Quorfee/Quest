using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class RelationshipTests
{
    private static readonly Lazy<GameContent> Isle = new(() => PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "isle"));
    private static readonly Cause Test = Cause.Of("test");
    private static readonly string[] Kin = PeopleService.Bonds.Kin;

    private static Entity Named(GameSession game, string name) => game.World.Entities.Single(e => e.Name == name);

    [Fact]
    public void Authored_bonds_hold_both_ways_and_colour_what_people_say()
    {
        var game = Sample.NewGame();
        game.Begin();
        var oswy = Named(game, "Oswy");
        var brannagh = Named(game, "Brannagh");

        Assert.Equal(PeopleService.Bonds.Sibling, game.People.BondBetween(oswy, brannagh));
        Assert.Equal(PeopleService.Bonds.Sibling, game.People.BondBetween(brannagh, oswy));
        Assert.True(game.People.RegardFor(oswy, brannagh) >= 45);
        Assert.Contains("She's my sister, the innkeeper", game.Conversation.Find(oswy, "brannagh")!.Says, StringComparison.Ordinal);
    }

    [Fact]
    public void Households_are_families()
    {
        var game = new GameSession(Isle.Value, 1);
        game.Begin();
        var households = game.World.Entities
            .Where(e => e.Kind == EntityKind.Npc && e.Property(PeopleService.HouseholdProp) is not null)
            .GroupBy(e => e.Property(PeopleService.HouseholdProp))
            .Where(g => g.Count() > 1)
            .ToList();

        Assert.NotEmpty(households);
        foreach (var household in households)
        {
            var members = household.ToList();
            foreach (var a in members)
            {
                foreach (var b in members.Where(b => b != a))
                {
                    var bond = game.People.BondBetween(a, b);
                    Assert.Contains(bond, Kin);
                    var gap = game.People.AgeOf(a)!.Value - game.People.AgeOf(b)!.Value;
                    if (bond == PeopleService.Bonds.Parent)
                    {
                        Assert.True(gap >= 18);
                    }
                    else if (bond == PeopleService.Bonds.Spouse)
                    {
                        Assert.True(Math.Abs(gap) < 15);
                    }
                }
            }
        }
    }

    [Fact]
    public void Neighbours_make_a_few_friends_and_rivals()
    {
        var game = new GameSession(Isle.Value, 1);
        game.Begin();
        var folk = game.World.Entities.Where(e => e.Kind == EntityKind.Npc).ToList();
        var bonds = folk.Select(f => game.People.BondsOf(f)).ToList();

        Assert.Contains(bonds, b => b.Any(x => x.Bond == PeopleService.Bonds.Friend));
        Assert.All(bonds, b =>
        {
            Assert.True(b.Count(x => x.Bond == PeopleService.Bonds.Friend) <= 2);
            Assert.True(b.Count(x => x.Bond is PeopleService.Bonds.Rival or PeopleService.Bonds.Enemy) <= 1);
        });
    }

    [Fact]
    public void Attacking_someone_turns_their_kin_against_you()
    {
        var game = Sample.NewGame();
        game.Begin();
        var oswy = Named(game, "Oswy");
        var brannagh = Named(game, "Brannagh");
        game.Play("e", "n");
        game.Ledger.SetPosition(oswy.Id, game.Player.Position, Test);
        var before = game.People.RegardFor(brannagh, game.Player);

        var text = game.Submit("hit oswy").Text;

        Assert.Contains("Brannagh rounds on you", text, StringComparison.Ordinal);
        Assert.True(brannagh.Flag(Props.Hostile));
        Assert.True(game.People.RegardFor(brannagh, game.Player) < before);
        Assert.True(game.People.RegardFor(oswy, game.Player) < 0);
    }

    [Fact]
    public void Time_together_draws_like_minds_closer()
    {
        var game = Sample.NewGame();
        game.Begin();
        var oswy = Named(game, "Oswy");
        var tamsin = Named(game, "Tamsin");
        game.Ledger.SetProperty(tamsin.Id, Id.Of("base", "leanings"), oswy.Property(Id.Of("base", "leanings")), Test);
        game.Ledger.SetPosition(tamsin.Id, oswy.Position, Test);
        game.Ledger.SetProperty(tamsin.Id, PeopleService.WorkProp, oswy.Property(PeopleService.WorkProp), Test);
        var before = game.People.RegardFor(tamsin, oswy);

        for (var i = 0; i < 4; i++)
        {
            game.Ledger.Advance(TimeSpan.FromHours(1), Test);
            game.Submit("wait");
        }

        Assert.True(game.People.RegardFor(tamsin, oswy) > before);
    }

    [Fact]
    public void Kin_step_into_the_shoes_of_the_dead()
    {
        var game = Sample.NewGame();
        game.Begin();
        var brannagh = Named(game, "Brannagh");

        Assert.Equal(Named(game, "Oswy"), game.People.Successor(brannagh));
    }

    [Fact]
    public void Regard_is_a_pairwise_stat_in_the_ledger()
    {
        var game = Sample.NewGame();
        var oswy = Named(game, "Oswy");
        var brannagh = Named(game, "Brannagh");

        Assert.Equal(45, game.Stats.Value(oswy.Id, new StatKey(PeopleService.Regard, brannagh.Id)));
        Assert.True(game.Ledger.Stats[PeopleService.Regard].IsPairwise);
    }
}
