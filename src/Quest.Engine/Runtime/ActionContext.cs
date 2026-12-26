using Quest.Engine.Content;
using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Parsing;
using Quest.Engine.State;

namespace Quest.Engine.Runtime;

/// <summary>Everything a verb handler needs: the command, who is acting, the game, and where to write.</summary>
public sealed class ActionContext(GameSession game, CommandFrame frame, Entity actor, GameOutput output)
{
    public GameSession Game { get; } = game;

    public CommandFrame Frame { get; } = frame;

    public Entity Actor { get; } = actor;

    public GameOutput Output { get; } = output;

    public Ledger.Ledger Ledger => Game.Ledger;

    public WorldState World => Game.World;

    /// <summary>How long the action took. Null means one ordinary action at the current tier.</summary>
    public TimeSpan? Elapsed { get; set; }

    /// <summary>The action didn't happen, so no time passes.</summary>
    public bool Failed { get; private set; }

    /// <summary>The handler described the new place itself, so the describer needn't.</summary>
    public bool Described { get; set; }

    public Cause Cause(string text) => new(text, Frame.Verb, Actor.Id);

    public void Say(string text) => Output.Say(text);

    /// <summary>Reports that the action can't be done. No time passes.</summary>
    public void Fail(string text)
    {
        Output.Error(text);
        Failed = true;
    }

    /// <summary>Asks the player to choose; the answer completes this command.</summary>
    internal void Ask(Resolution.Ambiguous ambiguous, NounPhrase phrase)
    {
        Output.Add(OutputKind.Question, ambiguous.Question);
        Game.SetPending(new PendingQuestion(Frame, phrase, ambiguous.Item));
        Failed = true;
    }

    /// <summary>Everything the actor can refer to right now.</summary>
    public IReadOnlyList<Referent> Scope => Game.Scope.Build(Actor);

    /// <summary>
    /// Resolves the direct object against what can be seen. On failure, says why (or asks which)
    /// and returns null.
    /// </summary>
    public IReadOnlyList<Referent>? Objects(Func<Referent, bool>? allFilter = null) =>
        Frame.DirectObject is { } phrase ? Resolve(phrase, allFilter) : null;

    public Referent? One(NounPhrase? phrase)
    {
        if (phrase is null)
        {
            return null;
        }

        var found = Resolve(phrase);
        if (found is null)
        {
            return null;
        }

        if (found.Count != 1)
        {
            Fail($"You can only do that with one thing at a time.");
            return null;
        }

        return found[0];
    }

    public IReadOnlyList<Referent>? Resolve(NounPhrase phrase, Func<Referent, bool>? allFilter = null)
    {
        switch (Game.Resolver.Resolve(phrase, Scope, allFilter))
        {
            case Resolution.Found found:
                Game.Resolver.Context.Remember(found.Referents);
                Recognise(phrase, found.Referents);
                return found.Referents;
            case Resolution.Ambiguous ambiguous:
                Ask(ambiguous, phrase);
                return null;
            case Resolution.NotFound notFound:
                Fail(Game.Light.CanSee(Actor) ? notFound.Message : "It's too dark to see.");
                return null;
            default:
                return null;
        }
    }

    /// <summary>Someone the player calls by name answers to it, so from then on it is known to be theirs.</summary>
    private void Recognise(NounPhrase phrase, IReadOnlyList<Referent> found)
    {
        var words = phrase.Items.SelectMany(i => i.Text.Split(' ')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var npc in found.Select(EntityOf).OfType<Entity>().Where(e => e.Kind == EntityKind.Npc && Actor == Game.Player && e.Name.Split(' ').Any(words.Contains)))
        {
            Game.People.LearnName(npc, PeopleService.Learned.Called, Cause($"you call {npc.Name} by name"));
        }
    }

    public Entity? EntityOf(Referent referent) => referent.Entity.IsNone ? null : World.Find(referent.Entity);

    public ItemDefinition? ItemOf(Entity entity) => Game.Items.Definition(entity);
}

/// <summary>A question waiting for its answer, with the command it belongs to.</summary>
internal sealed record PendingQuestion(CommandFrame Frame, NounPhrase Phrase, NounItem Item);
