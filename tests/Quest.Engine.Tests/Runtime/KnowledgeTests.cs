using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

public class KnowledgeTests
{
    private static readonly Cause Test = Cause.Of("test");

    private static GameSession NewGame(int seed = 1)
    {
        var game = Sample.NewGame(seed);
        game.Begin();
        return game;
    }

    private static Entity Give(GameSession game, string item) =>
        game.Items.Spawn(Id.Of("base", item), Test, game.Player.Id);

    private static Dictionary<Id, Id> Deal(GameSession game) =>
        game.Knowledge.Herbs.ToDictionary(h => h.Id, h => game.Knowledge.VirtueOf(h.Id)!.Id);

    [Fact]
    public void Every_plant_gets_a_virtue_and_a_new_seed_deals_them_afresh()
    {
        var one = Deal(NewGame(1));
        var again = Deal(NewGame(1));
        var other = Enumerable.Range(2, 5).Select(s => Deal(NewGame(s))).ToList();

        Assert.Equal(12, one.Count);
        Assert.Equal(one, again);
        Assert.Contains(other, d => !d.SequenceEqual(one));
    }

    [Fact]
    public void Plants_of_one_family_mostly_share_a_virtue()
    {
        var shared = 0;
        var pairs = 0;
        for (var seed = 1; seed <= 30; seed++)
        {
            var game = Sample.NewGame(seed);
            var deal = Deal(game);
            foreach (var family in game.Knowledge.Herbs.GroupBy(Knowledge.FamilyOf).Where(g => g.Count() > 1))
            {
                var members = family.ToList();
                pairs++;
                shared += deal[members[0].Id] == deal[members[1].Id] ? 1 : 0;
            }
        }

        Assert.True(shared > pairs / 3, $"{shared} of {pairs} family pairs shared a virtue.");
    }

    [Fact]
    public void Tasting_a_plant_tries_its_virtue_and_teaches_it()
    {
        var game = NewGame();
        var herb = game.Knowledge.Herbs.First(h => !game.Knowledge.VirtueOf(h.Id)!.Harmful);
        game.Items.Spawn(herb.Id, Test, game.Player.Id);
        Assert.Contains("What virtue it has, you don't know.", game.Submit($"examine {herb.Nouns[0]}").Text, StringComparison.Ordinal);

        var text = game.Submit($"eat {herb.Nouns[0]}").Text;

        var virtue = game.Knowledge.VirtueOf(herb.Id)!;
        Assert.Contains(virtue.Effect, text, StringComparison.Ordinal);
        Assert.Equal(virtue, game.Knowledge.Believed(game.Player, herb.Id));
        Assert.Contains($"{herb.Name} {virtue.Effect}", game.Submit("journal").Text, StringComparison.Ordinal);
        Assert.True(game.Player.Skills.ContainsKey(Id.Of("base", "herbalism")));
    }

    [Fact]
    public void Brewing_over_a_fire_makes_a_stronger_draught()
    {
        var game = NewGame();
        var herb = game.Knowledge.Herbs.First(h => game.Knowledge.VirtueOf(h.Id)!.Id.Name == "healing" || h == game.Knowledge.Herbs.Last());
        game.Items.Spawn(herb.Id, Test, game.Player.Id);
        Assert.Contains("You'd need a fire", game.Submit($"brew {herb.Nouns[0]}").Text, StringComparison.Ordinal);

        game.Items.Spawn(Id.Of("base", "campfire"), Test, position: game.Player.Position);
        Assert.Contains("strain it into a draught", game.Submit($"brew {herb.Nouns[0]}").Text, StringComparison.Ordinal);
        var text = game.Submit("drink draught").Text;

        Assert.Contains(game.Knowledge.VirtueOf(herb.Id)!.Feel, text, StringComparison.Ordinal);
    }

    [Fact]
    public void Reading_teaches_a_few_things_once_and_a_book_can_be_wrong()
    {
        var game = NewGame();
        Give(game, "herbal");

        var text = game.Submit("read herbal").Text;

        Assert.Contains("make notes", text, StringComparison.Ordinal);
        var known = game.Knowledge.Herbs.Count(h => game.Knowledge.Believed(game.Player, h.Id) is not null);
        Assert.Equal(3, known);
        Assert.Contains("nothing more to teach", game.Submit("read herbal").Text, StringComparison.Ordinal);

        // An unreliable almanac read many times over (by many readers) gets some wrong.
        var wrong = 0;
        for (var seed = 1; seed <= 10; seed++)
        {
            var reader = NewGame(seed);
            Give(reader, "almanac");
            reader.Submit("read almanac");
            wrong += reader.Knowledge.Herbs.Count(h => reader.Knowledge.Believed(reader.Player, h.Id) is { } b && b != reader.Knowledge.VirtueOf(h.Id));
        }

        Assert.True(wrong > 0);
    }

    [Fact]
    public void The_language_of_magic_has_a_distinct_word_for_every_concept_from_the_seed()
    {
        var game = NewGame();
        var words = game.Content.SpellConcepts.Keys.Select(game.Knowledge.WordFor).ToList();

        Assert.Equal(words.Count, words.Distinct().Count());
        Assert.All(words, w => Assert.InRange(w.Length, 2, 9));
        Assert.Equal(game.Content.SpellConcepts[Id.Of("base", "heat")], game.Knowledge.Meaning(game.Knowledge.WordFor(Id.Of("base", "heat"))));
        var other = Sample.NewGame(9);
        Assert.Contains(game.Content.SpellConcepts.Keys, k => game.Knowledge.WordFor(k) != other.Knowledge.WordFor(k));
    }

    [Fact]
    public void A_grimoire_teaches_words_of_power()
    {
        var game = NewGame();
        Give(game, "grimoire");

        game.Submit("read grimoire");

        Assert.Contains("Words of power:", game.Submit("knowledge").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_teacher_shares_what_they_know_for_a_fee()
    {
        var game = NewGame();
        var teacher = game.World.Entities.First(e => e.Kind == EntityKind.Npc);
        game.Ledger.SetPosition(teacher.Id, game.Player.Position, Test);
        game.Ledger.SetFlag(teacher.Id, PeopleService.Asleep, false, Test);
        game.Ledger.SetProperty(teacher.Id, PeopleService.OccupationProp, "base:herbalist", Test);
        game.Ledger.GainXp(teacher.Id, Id.Of("base", "herbalism"), 500, Test);
        Assert.Contains("You haven't got it", game.Submit($"study with {teacher.Name.ToLowerInvariant()}").Text, StringComparison.Ordinal);

        game.Purse.Give(game.Player, 30, Test);
        var text = game.Submit($"study with {teacher.Name.ToLowerInvariant()}").Text;

        Assert.Contains("You learn this:", text, StringComparison.Ordinal);
        Assert.Equal(10, game.Purse.Total(game.Player));
        Assert.Single(game.Knowledge.Herbs, h => game.Knowledge.Believed(game.Player, h.Id) is not null);
    }
}
