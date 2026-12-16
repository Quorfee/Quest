using Quest.Engine.Parsing;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Parsing;

public class ReferenceResolverTests
{
    private static readonly Referent BrassKey = new("k1", "brass key", ["key"], ["brass", "small"]);
    private static readonly Referent IronKey = new("k2", "iron key", ["key"], ["iron"]) { Slot = "left hand", Salience = 1 };
    private static readonly Referent Lamp = new("l", "brass lamp", ["lamp", "lantern"], ["brass"]);
    private static readonly Referent Rope = new("r", "rope", ["rope"], []);
    private static readonly Referent Miller = new("m", "miller", ["miller", "man"], ["old"]) { Animate = true };
    private static readonly Referent[] Scope = [BrassKey, IronKey, Lamp, Rope, Miller];

    private readonly ParserContext _context = new();
    private readonly ReferenceResolver _resolver;
    private readonly Lexicon _lexicon = Lexicon.From(BasePack.Content);

    public ReferenceResolverTests() => _resolver = new ReferenceResolver(_context);

    private static NounPhrase One(string head, params string[] adjectives) =>
        new([new NounItem(head, adjectives, string.Join(' ', adjectives.Append(head)))]);

    private static IReadOnlyList<Referent> Found(Resolution resolution) =>
        Assert.IsType<Resolution.Found>(resolution).Referents;

    [Fact]
    public void Adjectives_tell_things_apart()
    {
        Assert.Equal([BrassKey], Found(_resolver.Resolve(One("key", "brass"), Scope)));
        Assert.Equal([Lamp], Found(_resolver.Resolve(One("lantern"), Scope)));
    }

    [Fact]
    public void Ambiguity_asks_instead_of_guessing()
    {
        var scope = new[] { BrassKey, IronKey with { Salience = 0 } };
        var ambiguous = Assert.IsType<Resolution.Ambiguous>(_resolver.Resolve(One("key"), scope));

        Assert.Equal("Which key do you mean, the brass key or the iron key?", ambiguous.Question);
    }

    [Fact]
    public void The_answer_to_a_question_refines_the_noun()
    {
        var scope = new[] { BrassKey, IronKey with { Salience = 0 } };
        var ambiguous = (Resolution.Ambiguous)_resolver.Resolve(One("key"), scope);

        var refined = ReferenceResolver.Refine(ambiguous.Item, ["the", "iron", "one"], _lexicon);

        Assert.Equal([scope[1]], Found(_resolver.Resolve(new NounPhrase([refined]), scope)));
    }

    [Fact]
    public void Slot_hints_and_salience_break_ties()
    {
        var inHand = new NounItem("key", [], "key") { SlotHint = "left hand" };
        var held = IronKey with { Salience = 0 };
        Assert.Equal([held], Found(_resolver.Resolve(new NounPhrase([inHand]), [BrassKey, held])));
        Assert.Equal([IronKey], Found(_resolver.Resolve(One("key"), Scope)));
    }

    [Fact]
    public void Identical_things_do_not_need_a_question()
    {
        var stones = new[] { new Referent("s1", "stone", ["stone"], []), new Referent("s2", "stone", ["stone"], []) };
        Assert.Single(Found(_resolver.Resolve(One("stone"), stones)));
    }

    [Fact]
    public void Plural_heads_match_singular_nouns() =>
        Assert.Equal([Rope], Found(_resolver.Resolve(One("ropes"), Scope)));

    [Fact]
    public void Things_not_here_are_reported()
    {
        var notFound = Assert.IsType<Resolution.NotFound>(_resolver.Resolve(One("key", "golden"), Scope));
        Assert.Equal("You can't see any golden key here.", notFound.Message);
    }

    [Fact]
    public void All_except_uses_the_verbs_filter()
    {
        var phrase = new NounPhrase([], All: true) { Except = [new NounItem("rope", [], "rope")] };

        var found = Found(_resolver.Resolve(phrase, Scope, r => !r.Animate));

        Assert.Equal([BrassKey, IronKey, Lamp], found);
    }

    [Fact]
    public void Pronouns_resolve_to_what_was_mentioned_last()
    {
        _context.Remember([Lamp]);
        _context.Remember([Miller]);
        _context.Remember([Rope]);

        var it = new NounPhrase([new NounItem("it", [], "it") { Pronoun = "it" }]);
        var him = new NounPhrase([new NounItem("him", [], "him") { Pronoun = "him" }]);

        Assert.Equal([Rope], Found(_resolver.Resolve(it, Scope)));
        Assert.Equal([Miller], Found(_resolver.Resolve(him, Scope)));
    }

    [Fact]
    public void A_pronoun_for_something_that_has_gone_says_so()
    {
        _context.Remember([Lamp]);
        var it = new NounPhrase([new NounItem("it", [], "it") { Pronoun = "it" }]);

        var notFound = Assert.IsType<Resolution.NotFound>(_resolver.Resolve(it, [Rope]));
        Assert.Contains("brass lamp", notFound.Message, StringComparison.Ordinal);
    }
}
