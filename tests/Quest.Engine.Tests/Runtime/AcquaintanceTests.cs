using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;
using Quest.Engine.World;

namespace Quest.Engine.Tests.Runtime;

public class AcquaintanceTests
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

    private static Entity Named(GameSession game, string name) => game.World.Entities.Single(e => e.Name == name);

    /// <summary>The smithy, with its terse sort of smith.</summary>
    private static (GameSession Game, Entity Tamsin) InTheSmithy(string leaning = "terse")
    {
        var game = Sample.NewGame();
        game.Begin();
        var tamsin = Named(game, "Tamsin");
        game.Ledger.SetProperty(tamsin.Id, PeopleService.LeaningsProp, $"brave,generous,sceptical,{leaning}", Test);
        game.Ledger.SetBase(tamsin.Id, new StatKey(PeopleService.Regard, game.Player.Id), 0, Test);
        return (game, tamsin);
    }

    [Fact]
    public void A_stranger_is_described_at_first_sight_and_not_named()
    {
        var (game, _) = InTheSmithy();

        var first = game.Submit("n").Text;

        Assert.Contains("A smith is here, ", first, StringComparison.Ordinal);
        Assert.Contains(": a stocky smith with a leather apron", first, StringComparison.Ordinal);
        Assert.DoesNotContain("Tamsin", first, StringComparison.Ordinal);
        Assert.DoesNotContain(game.Chips.Things(), c => c.Label == "Tamsin");
    }

    [Fact]
    public void Coming_back_is_brief_and_look_describes_them_again()
    {
        var (game, _) = InTheSmithy();
        game.Play("n", "s");

        var back = game.Submit("n").Text;

        Assert.Contains("The smith is here", back, StringComparison.Ordinal);
        Assert.DoesNotContain("leather apron", back, StringComparison.Ordinal);
        Assert.Contains("leather apron", game.Submit("look").Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ask the smith about their name")]
    [InlineData("ask the smith their name")]
    [InlineData("ask the smith's name")]
    [InlineData("ask smith for their name")]
    [InlineData("what's your name?")]
    [InlineData("who are you")]
    public void Asking_gets_a_name(string asking)
    {
        var (game, tamsin) = InTheSmithy();
        game.Submit("n");

        var text = game.Submit(asking).Text;

        Assert.StartsWith("The smith says, “", text, StringComparison.Ordinal);
        Assert.Contains("Tamsin", text, StringComparison.Ordinal);
        Assert.Contains("They told you their name is Tamsin.", game.Submit("examine smith").Text, StringComparison.Ordinal);
        Assert.Equal("Tamsin", game.People.Called(tamsin));
    }

    [Fact]
    public void Those_who_dislike_you_keep_their_name_to_themselves()
    {
        var (game, tamsin) = InTheSmithy();
        game.Submit("n");
        game.Ledger.SetBase(tamsin.Id, new StatKey(PeopleService.Regard, game.Player.Id), -60, Test);

        Assert.DoesNotContain("Tamsin", game.Submit("ask smith about their name").Text, StringComparison.Ordinal);
        Assert.False(game.People.KnowsName(tamsin));
    }

    [Fact]
    public void The_chatty_give_their_name_and_the_terse_wait_to_be_asked()
    {
        var (terse, _) = InTheSmithy();
        terse.Submit("n");
        var greeting = terse.Submit("talk").Text;
        Assert.DoesNotContain("Tamsin", greeting, StringComparison.Ordinal);
        Assert.Contains(terse.Talk.Options(Named(terse, "Tamsin")), o => o is { Intent: "name", Command: "ask the smith about their name" });

        var (chatty, tamsin) = InTheSmithy("chatty");
        chatty.Submit("n");
        chatty.Submit("talk");
        Assert.Equal(PeopleService.Learned.Introduced, chatty.People.HowKnown(tamsin));
        Assert.Contains("They introduced themselves as Tamsin.", chatty.Submit("examine smith").Text, StringComparison.Ordinal);
        Assert.DoesNotContain(chatty.Talk.Options(tamsin), o => o.Intent == "name");
    }

    [Fact]
    public void The_gregarious_introduce_themselves_sooner_or_later()
    {
        var (game, tamsin) = InTheSmithy("chatty");
        game.Submit("n");

        var said = Enumerable.Range(0, 40).Select(_ => game.Submit("look").Text).FirstOrDefault(t => t.Contains('“', StringComparison.Ordinal));

        Assert.NotNull(said);
        Assert.Contains("Tamsin", said, StringComparison.Ordinal);
        Assert.Equal(PeopleService.Learned.Introduced, game.People.HowKnown(tamsin));
    }

    [Fact]
    public void A_name_can_be_overheard()
    {
        var (game, tamsin) = InTheSmithy();
        game.Submit("n");
        var oswy = Named(game, "Oswy");
        for (var i = 0; i < 80 && !game.People.KnowsName(tamsin); i++)
        {
            game.Ledger.SetPosition(oswy.Id, tamsin.Position, Test);
            game.Submit("look");
        }

        Assert.Equal(PeopleService.Learned.Heard, game.People.HowKnown(tamsin));
        Assert.Contains("You have heard them called Tamsin.", game.Submit("examine tamsin").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Asking_one_person_about_another_gives_the_others_name()
    {
        var (game, _) = InTheSmithy();
        game.Submit("n");
        var brannagh = Named(game, "Brannagh");

        game.Submit("ask smith about the innkeeper");

        Assert.Equal(PeopleService.Learned.Heard, game.People.HowKnown(brannagh));
    }

    [Fact]
    public void Calling_someone_by_their_name_makes_it_known_and_undo_forgets_it()
    {
        var (game, tamsin) = InTheSmithy();
        game.Submit("n");

        Assert.StartsWith("Tamsin says", game.Submit("ask tamsin about the wolf").Text, StringComparison.Ordinal);
        game.Submit("undo");

        Assert.False(game.People.KnowsName(tamsin));
    }

    [Fact]
    public void Two_of_a_trade_are_told_apart_by_their_looks()
    {
        var game = NewIsle();
        var pair = Folk(game).GroupBy(f => game.People.WorkOf(f)).First(g => g.Count() > 1 && g.Select(game.People.Label).Distinct().Count() > 1
            && g.Select(f => f.Property(PeopleService.TitleProp)).Distinct().Count() == 1).Take(2).ToList();
        game.Ledger.SetPosition(game.Player.Id, pair[0].Position, Test);
        var title = pair[0].Property(PeopleService.TitleProp);

        Assert.StartsWith($"Which {title} do you mean, the ", game.Submit($"examine {title}").Text, StringComparison.Ordinal);
        var portrait = game.Submit($"examine the {game.People.Label(pair[1])}").Text;

        Assert.Contains($"{pair[1].Property(PeopleService.LooksProp)!.Split('|')[0]} {title} with ", portrait, StringComparison.Ordinal);
    }

    [Fact]
    public void Townsfolk_work_where_their_trade_belongs()
    {
        foreach (var seed in new[] { 1, 7 })
        {
            var game = NewIsle(seed);
            var town = game.Overland.SettlementAt(game.Player.Position!.Value)!;
            var start = game.Overland.Island!.StartIn(town);
            foreach (var npc in Folk(game))
            {
                var occupation = game.People.OccupationOf(npc)!;
                var work = game.People.WorkOf(npc)!.Value;
                switch (occupation.Works)
                {
                    case "indoors":
                        Assert.Equal(game.People.HomeOf(npc), work);
                        Assert.Equal(occupation.Premises!.Name, game.PlaceOf(work)!.Name);
                        break;
                    case "market":
                        Assert.Equal(start, work);
                        break;
                    case "fields":
                        Assert.Null(game.Overland.SettlementAt(work));
                        break;
                }

                // The first sight of the town finds them where they should be at that hour.
                if (npc.Property(PeopleService.ActivityProp)!.EndsWith("@work", StringComparison.Ordinal))
                {
                    Assert.Equal(work, npc.Position);
                }
            }

            Assert.All(Folk(game).Where(f => f.Position == start), f => Assert.Equal("market", game.People.OccupationOf(f)!.Works));
        }
    }

    [Fact]
    public void Premises_are_described_as_what_they_are()
    {
        var game = NewIsle();
        var keeper = Folk(game).First(f => game.People.OccupationOf(f)!.Id.Name == "innkeeper");
        game.Ledger.SetPosition(game.Player.Id, game.People.HomeOf(keeper), Test);

        var text = game.Submit("look").Text;

        Assert.Contains("An Inn", text, StringComparison.Ordinal);
        Assert.Contains("benches and barrels", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_game_from_before_looks_is_brought_up_to_date()
    {
        var game = NewIsle();
        var folk = Folk(game);
        var met = folk[0];
        foreach (var npc in folk)
        {
            game.Ledger.SetProperty(npc.Id, PeopleService.LooksProp, null, Test);
            game.Ledger.SetProperty(npc.Id, PeopleService.EpithetProp, null, Test);
            game.Ledger.SetProperty(npc.Id, PeopleService.WorkProp, PeopleService.FormatPos(game.Player.Position!.Value), Test);
        }

        game.Gossip.Met(met, Test);
        game.People.Relearn();

        Assert.True(game.People.KnowsName(met));
        Assert.All(folk, f => Assert.NotNull(f.Property(PeopleService.LooksProp)));
        Assert.All(folk.Where(f => game.People.OccupationOf(f)!.Works == "indoors"), f => Assert.Equal(game.People.HomeOf(f), game.People.WorkOf(f)));
    }

    [Fact]
    public void Packs_are_checked_for_where_an_occupation_works()
    {
        var pack = new InMemoryPackSource("bad", new Dictionary<string, string>
        {
            ["pack.yaml"] = "id: bad\nname: bad\nversion: 1.0.0\ndepends: { base: \">=1.0.0\" }\n",
            ["people.yaml"] = "occupations: [{ id: pilot, name: pilot, works: skywards }]",
        });
        var error = Assert.Throws<PackLoadException>(() => PackLoader.Load([.. DirectoryPackSource.FindAll(Repo.Packs), pack], "bad"));

        Assert.Contains("skywards", error.Message, StringComparison.Ordinal);
    }
}
