using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Packs;
using Quest.Engine.Runtime;
using Quest.Engine.State;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Runtime;

/// <summary>Quest 1's main story on the generated island, played branch by branch.</summary>
public class BrokenOathTests
{
    private static readonly Cause Test = Cause.Of("test");
    private static readonly Lazy<GameContent> Oath = new(() => PackLoader.Load(DirectoryPackSource.FindAll(Repo.Packs), "oath"));
    private static readonly Id Crown = Id.Of("isle", "crown");

    private static QuestDefinition Story => Oath.Value.Quests[Id.Of("oath", "broken-oath")];

    private static GameSession NewGame(int seed = 1)
    {
        var game = new GameSession(Oath.Value, seed);
        game.Begin();
        return game;
    }

    private static Entity Person(GameSession game, string name) =>
        game.World.Entities.Single(e => e.Kind == EntityKind.Npc && game.People.DefinitionOf(e)?.Id.Namespace == "oath" && e.Name.StartsWith(name, StringComparison.Ordinal));

    private static Entity Role(GameSession game, string role) => QuestSystem.Holder(game, Story, role)!;

    private static string? Stage(GameSession game) => QuestSystem.StageOf(game, Story);

    /// <summary>Walks the player straight to someone, wherever on the island they are.</summary>
    private static void GoTo(GameSession game, Entity who)
    {
        game.Ledger.SetPosition(game.Player.Id, who.Position, Test);
        game.Follow(force: true);
        game.Arrive();
    }

    private static int Bounty(GameSession game) => game.Stealth.BountyOf(game.Player);

    private static double Standing(GameSession game, Id faction) => game.Factions.Standing(game.Content.Factions[faction]);

    /// <summary>The evidence trail up to the elder's reading in hand.</summary>
    private static void Decipher(GameSession game)
    {
        var witness = Person(game, "Morwen");
        GoTo(game, witness);
        game.Submit("ask morwen about night");
        Assert.Equal("heard", Stage(game));
        var town = game.Overland.SettlementAt(game.People.HomeOf(Role(game, "contact"))!.Value)!;
        Assert.Contains(town, game.Overland.Known(game.Player));

        var letter = game.Items.AllCarried(Role(game, "contact")).Single(i => i.Template == Id.Of("oath", "cipher-letter"));
        game.Ledger.Move(letter.Id, game.Player.Id, Test);
        game.Submit("wait");
        Assert.Equal("proof", Stage(game));

        GoTo(game, Role(game, "elder"));
        var text = game.Submit($"give letter to {Role(game, "elder").Name.Split(' ')[0]}").Text;
        Assert.True(Stage(game) == "deciphered", text);
        Assert.Contains(Role(game, "traitor").Name, text, StringComparison.Ordinal);
        Assert.Contains(game.Items.AllCarried(game.Player), i => i.Template == Id.Of("oath", "elder-reading"));
    }

    [Fact]
    public void The_household_shares_the_keep_where_the_story_begins_and_the_rest_live_out_across_the_island()
    {
        var game = NewGame();
        var start = game.Overland.SettlementAt(game.Layout.Start);
        var keep = game.People.HomeOf(Person(game, "Eadric"));
        foreach (var name in new[] { "Gwenith", "Talan", "Edda", "Brannoc", "Morwen" })
        {
            Assert.Equal(keep, game.People.HomeOf(Person(game, name)));
        }

        Assert.Equal(start, game.Overland.SettlementAt(keep!.Value));
        foreach (var name in new[] { "Ceri", "Asvald", "Moraith" })
        {
            var home = game.People.HomeOf(Person(game, name));
            Assert.NotNull(home);
            Assert.NotEqual(start, game.Overland.SettlementAt(home!.Value));
        }
    }

    [Fact]
    public void The_traitor_and_the_faction_they_serve_are_drawn_together_and_differ_between_seeds()
    {
        var pairs = new HashSet<(string, string)>();
        for (var seed = 1; seed <= 8; seed++)
        {
            var game = NewGame(seed);
            var traitor = Role(game, "traitor").Name;
            var contact = Role(game, "contact").Name;
            Assert.Equal(traitor.StartsWith("Gwenith", StringComparison.Ordinal) ? "Asvald Keldmund" : "Moraith Cadwen", contact);

            // The letter is with the right accomplice, and only there.
            var letters = game.World.Entities.Where(e => e.Template == Id.Of("oath", "cipher-letter")).ToList();
            Assert.Equal(Role(game, "contact").Id, Assert.Single(letters).Location);
            pairs.Add((traitor, contact));
        }

        Assert.True(pairs.Count >= 2, string.Join(", ", pairs));
    }

    [Fact]
    public void Condemning_the_traitor_to_the_lord_warden_clears_your_name()
    {
        var game = NewGame();
        Assert.Contains("ten days", game.Submit("journal").Text, StringComparison.Ordinal);
        Decipher(game);
        var crown = Standing(game, Crown);

        GoTo(game, Person(game, "Eadric"));
        var text = game.Submit("give reading to eadric").Text;

        Assert.Equal("condemned", Stage(game));
        Assert.True(game.Over);
        Assert.Contains("innocent", text, StringComparison.Ordinal);
        Assert.True(Standing(game, Crown) > crown);
        Assert.Equal(0, Bounty(game));
    }

    [Fact]
    public void Giving_the_proof_to_the_traitor_throws_in_your_lot_with_their_faction()
    {
        var game = NewGame();
        Decipher(game);
        var traitor = Role(game, "traitor");
        var theirs = game.Factions.FactionOf(Role(game, "contact"))!;
        var before = game.Factions.Standing(theirs);

        GoTo(game, traitor);
        game.Submit($"give reading to {traitor.Name.Split(' ')[0]}");

        Assert.Equal("supported", Stage(game));
        Assert.True(game.Over);
        Assert.True(game.Factions.Standing(theirs) > before);
    }

    [Fact]
    public void Walking_away_is_laid_down_at_a_shrine()
    {
        var game = NewGame();
        var elder = Role(game, "elder");
        GoTo(game, elder);
        var said = game.Submit("ask ceri about peace").Text + game.Submit("wait").Text;

        Assert.True(Stage(game) == "peace", said);
        Assert.True(game.Over);
    }

    [Fact]
    public void Killing_the_traitor_before_you_can_prove_it_makes_you_look_guilty_but_the_story_goes_on()
    {
        var game = NewGame();
        game.Ledger.SetFlag(Role(game, "traitor").Id, Props.Dead, true, Test);
        game.Submit("wait");

        Assert.Equal("silenced", Stage(game));
        Assert.Equal(100, Bounty(game));
        Assert.False(game.Over);
        Assert.Contains("Only the letter", game.Submit("journal").Text, StringComparison.Ordinal);

        // The letter still clears you, read plain.
        var letter = game.Items.AllCarried(Role(game, "contact")).Single();
        game.Ledger.Move(letter.Id, game.Player.Id, Test);
        game.Submit("wait");
        Assert.Equal("proof", Stage(game));
    }

    [Fact]
    public void If_the_lord_warden_dies_whoever_leads_the_wardens_next_hears_the_proof()
    {
        var game = NewGame();
        Decipher(game);
        var eadric = Person(game, "Eadric");
        game.Ledger.SetFlag(eadric.Id, Props.Dead, true, Test);
        var notice = game.Submit("wait").Text;
        var leader = Role(game, "leader");

        Assert.NotEqual(eadric, leader);
        Assert.Contains($"{leader.Name} speaks for the Wardens now", notice, StringComparison.Ordinal);
        Assert.Equal(Crown, game.Factions.FactionOf(leader)!.Id);

        GoTo(game, leader);
        var text = game.Submit($"give reading to {leader.Name.Split(' ')[0]}").Text;
        Assert.Equal("condemned", Stage(game));
        Assert.Contains("too late for the one who should have heard it", text, StringComparison.Ordinal);
    }

    [Fact]
    public void On_the_tenth_day_you_are_outlawed_wherever_the_story_stands()
    {
        var game = NewGame();
        game.Ledger.Advance(TimeSpan.FromDays(9), Test);
        game.Submit("wait");
        Assert.Equal(0, Bounty(game));

        game.Ledger.Advance(TimeSpan.FromDays(1), Test);
        var text = game.Submit("wait").Text;

        Assert.Contains("tenth day has come and gone", text, StringComparison.Ordinal);
        Assert.Equal(150, Bounty(game));
        Assert.Equal("accused", Stage(game));
        Assert.False(game.Over);
    }

    [Fact]
    public void The_letter_can_be_lifted_from_the_accomplice_or_taken_from_their_body()
    {
        var game = NewGame();
        var contact = Role(game, "contact");
        var first = contact.Name.Split(' ')[0].ToLowerInvariant();
        GoTo(game, contact);
        game.Ledger.SetBase(game.Player.Id, Id.Of("base", "agility"), 30, Test);
        game.Skills.Practise(game.Player.Id, Id.Of("base", "pickpocket"), 2000);

        var said = new List<string>();
        for (var tries = 0; tries < 10 && Stage(game) != "proof"; tries++)
        {
            said.Add(game.Submit($"steal letter from {first}").Text);
            if (Stage(game) != "proof" && !contact.Flag(Props.Dead))
            {
                // Caught: settle it the hard way and take it from the body.
                game.Ledger.SetFlag(contact.Id, Props.Dead, true, Test);
                said.Add(game.Submit($"take letter from {first}").Text);
            }
        }

        Assert.True(Stage(game) == "proof", string.Join("\n---\n", said));
    }

    [Fact]
    public void Packs_are_told_about_a_person_with_nowhere_to_live()
    {
        var files = new Dictionary<string, string>
        {
            ["pack.yaml"] = "id: bad\nname: Bad\nversion: 1.0.0\ndepends: { base: \">=1.0.0\", isle: \">=0.1.0\" }\n",
            ["people.yaml"] = """
                npcs:
                  - { id: drifter, species: base:human, culture: isle:dunfolk, occupation: base:farmer }
                  - { id: sailor, species: base:human, culture: isle:dunfolk, occupation: base:farmer, lives-in: lighthouse }
                quests:
                  - id: q
                    name: Q
                    roles: { a: { pick: [x] } }
                    stages:
                      - { id: one, plants: { cipher: b }, standing: { nobody: 5 }, when: [{ after: soon }] }
                """,
        };
        IPackSource[] sources = [.. DirectoryPackSource.FindAll(Repo.Packs), new InMemoryPackSource("bad", files)];

        var error = Assert.Throws<PackLoadException>(() => PackLoader.Load(sources, "bad"));

        Assert.Contains(error.Errors, e => e.Contains("'bad:drifter' needs a place", StringComparison.Ordinal));
        Assert.Contains(error.Errors, e => e.Contains("lives in 'lighthouse'", StringComparison.Ordinal));
        Assert.Contains(error.Errors, e => e.Contains("on role 'b'", StringComparison.Ordinal));
        Assert.Contains(error.Errors, e => e.Contains("standing with 'nobody'", StringComparison.Ordinal));
        Assert.Contains(error.Errors, e => e.Contains("condition after", StringComparison.Ordinal));
    }
}
