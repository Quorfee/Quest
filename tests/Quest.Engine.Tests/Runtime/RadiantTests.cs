using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class RadiantTests
{
    private static readonly Cause Test = Cause.Of("test");
    private static readonly Lazy<GameContent> Isle = new(() => PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "isle"));

    private static GameSession NewIsle()
    {
        var game = new GameSession(Isle.Value, 1);
        game.Begin();
        return game;
    }

    private static List<Entity> Folk(GameSession game) =>
        [.. game.World.Entities.Where(e => e.Kind == EntityKind.Npc).OrderBy(e => e.Id.Value)];

    /// <summary>Someone who'll ask the given kind of errand today, made a farmer or smith if need be.</summary>
    private static (Entity Giver, Job Job) Giver(GameSession game, string kind)
    {
        var occupation = kind == "hunt" ? "base:farmer" : "base:smith";
        var giver = Folk(game).First();
        game.Ledger.SetProperty(giver.Id, PeopleService.OccupationProp, occupation, Test);
        for (var day = 0; day < 20; day++)
        {
            if (game.Radiant.OfferFor(giver) is { } job && job.Template.Kind == kind)
            {
                return (giver, job);
            }

            game.Clock.Advance(TimeSpan.FromDays(1));
        }

        throw new InvalidOperationException("No errand offered in twenty days.");
    }

    private static string Say(GameSession game, Entity npc, string command)
    {
        game.Ledger.SetPosition(game.Player.Id, npc.Position!.Value, Test);
        game.Ledger.SetFlag(npc.Id, PeopleService.Asleep, false, Test);
        return game.Submit(command).Text;
    }

    private static string GiveTarget(GameSession game, Entity giver, Job job)
    {
        var item = game.Items.Spawn(job.Target, Test, game.Player.Id);
        return Say(game, giver, $"give {game.Items.Nouns(item)[0]} to {giver.Name.ToLowerInvariant()}");
    }

    [Fact]
    public void Islanders_with_trouble_ask_for_help_and_the_journal_keeps_it()
    {
        var game = NewIsle();
        var (giver, job) = Giver(game, "fetch");

        var text = Say(game, giver, $"ask {giver.Name.ToLowerInvariant()} about errands");

        Assert.Contains("Bring me", text, StringComparison.Ordinal);
        Assert.Contains("Your JOURNAL", text, StringComparison.Ordinal);
        Assert.Equal(job.Target, game.Radiant.JobFrom(giver)!.Target);
        Assert.Contains($"An errand for {giver.Name}: Bring", game.Submit("journal").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Bringing_what_they_asked_for_pays_the_reward_and_wins_regard()
    {
        var game = NewIsle();
        var (giver, job) = Giver(game, "fetch");
        Say(game, giver, $"ask {giver.Name.ToLowerInvariant()} about errands");
        var purse = game.Purse.Total(game.Player);
        var regard = game.People.RegardFor(giver, game.Player);

        string text = string.Empty;
        for (var i = 0; i < job.Count; i++)
        {
            text = GiveTarget(game, giver, job);
            if (i < job.Count - 1)
            {
                Assert.Contains("to go", text, StringComparison.Ordinal);
            }
        }

        Assert.Contains("Just what I needed", text, StringComparison.Ordinal);
        Assert.Equal(purse + job.Reward, game.Purse.Total(game.Player));
        Assert.True(game.People.RegardFor(giver, game.Player) >= regard + Radiant.Gratitude);
        Assert.Null(game.Radiant.JobFrom(giver));
        Assert.Null(game.Radiant.OfferFor(giver));
    }

    [Fact]
    public void A_finished_hunt_is_paid_when_you_are_back_with_them()
    {
        var game = NewIsle();
        var (giver, job) = Giver(game, "hunt");
        Assert.Contains("Deal with them", Say(game, giver, $"ask {giver.Name.ToLowerInvariant()} about errands"), StringComparison.Ordinal);
        var purse = game.Purse.Total(game.Player);

        var output = new GameOutput();
        for (var i = 0; i < job.Count; i++)
        {
            var creature = game.People.SpawnCreature(job.Target, game.Player.Position!.Value, Test);
            game.Radiant.Killed(creature, output, Test);
        }

        Assert.True(game.Radiant.JobFrom(giver)!.Done);
        Assert.Contains("Go back to", game.Submit("journal").Text, StringComparison.Ordinal);

        var text = Say(game, giver, "wait");

        Assert.Contains("That's a weight off", text, StringComparison.Ordinal);
        Assert.Equal(purse + job.Reward, game.Purse.Total(game.Player));
    }

    [Fact]
    public void Asking_again_is_a_reminder_not_a_new_errand()
    {
        var game = NewIsle();
        var (giver, _) = Giver(game, "fetch");
        Say(game, giver, $"ask {giver.Name.ToLowerInvariant()} about errands");

        Assert.Contains("Still waiting on", Say(game, giver, $"ask {giver.Name.ToLowerInvariant()} about errands"), StringComparison.Ordinal);
        Assert.Single(game.Radiant.Jobs());
    }

    [Fact]
    public void Rewards_follow_the_goods_value_and_the_creatures_toughness()
    {
        var game = NewIsle();
        var supplies = game.Content.Radiant[Id.Of("base", "short-of-supplies")];
        var pests = game.Content.Radiant[Id.Of("base", "pest-at-the-stock")];

        Assert.Equal(Math.Round(4 * 3 * 1.5), game.Radiant.RewardFor(supplies, Id.Of("base", "iron-ore"), 3));
        Assert.Equal(Math.Round((8 + 3) / 2.0 * 2 * 1), game.Radiant.RewardFor(pests, Id.Of("base", "fox"), 2));
        Assert.Equal(3, game.Radiant.RewardFor(pests, Id.Of("base", "crow"), 1));
    }

    [Fact]
    public void The_talk_menu_offers_to_help()
    {
        var game = NewIsle();
        var (giver, _) = Giver(game, "fetch");

        Assert.Contains(game.Talk.Options(giver), o => o.Intent == "errand");
    }

    [Fact]
    public void Story_folk_whose_trades_no_template_names_ask_no_errands()
    {
        var game = Sample.NewGame();
        game.Begin();

        Assert.All(Folk(game), n => Assert.Null(game.Radiant.OfferFor(n)));
    }
}
