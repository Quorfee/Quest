using Quest.Engine.Core;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Time;
using Quest.Engine.World;

namespace Quest.Engine.Ledger;

/// <summary>One recorded change, with when and why it happened.</summary>
public sealed record LedgerEntry(long Sequence, GameTime At, Cause Cause, IChange Change);

/// <summary>Raised after each change is applied.</summary>
public sealed record LedgerRecorded(LedgerEntry Entry) : GameEvent;

/// <summary>
/// The only way to change the world. Every change is applied, recorded with its cause, and
/// published on the event bus. Changes are grouped into turns so the last move can be undone.
/// </summary>
public sealed class Ledger(WorldState world, StatCatalogue stats, int undoDepth = 1)
{
    private readonly LinkedList<List<LedgerEntry>> _turns = new();
    private long _sequence;

    public WorldState World { get; } = world;

    public StatCatalogue Stats { get; } = stats;

    /// <summary>The changes recorded since the current turn began.</summary>
    public IReadOnlyList<LedgerEntry> CurrentTurn => _turns.Last?.Value ?? [];

    public long Sequence => _sequence;

    public bool CanUndo => _turns.Any(t => t.Count > 0);

    /// <summary>Starts a new turn; older turns beyond the undo depth are forgotten.</summary>
    public void BeginTurn()
    {
        _turns.AddLast([]);
        while (_turns.Count > undoDepth)
        {
            _turns.RemoveFirst();
        }
    }

    /// <summary>Forgets every recorded turn so none can be undone, as after setting up a new game or loading a save.</summary>
    public void Commit() => _turns.Clear();

    /// <summary>Starts again from a loaded game: no undo, and entry numbers carry on from the save.</summary>
    internal void Restore(long sequence)
    {
        _turns.Clear();
        _sequence = sequence;
    }

    /// <summary>Reverts the most recent turn that changed anything. Returns false if there is nothing to undo.</summary>
    public bool UndoTurn()
    {
        while (_turns.Last is { } last)
        {
            _turns.RemoveLast();
            if (last.Value.Count == 0)
            {
                continue;
            }

            for (var i = last.Value.Count - 1; i >= 0; i--)
            {
                last.Value[i].Change.Revert(World);
            }

            return true;
        }

        return false;
    }

    public LedgerEntry Record(IChange change, Cause cause)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(cause);
        change.Apply(World);
        var entry = new LedgerEntry(++_sequence, World.Clock.Now, cause, change);
        if (_turns.Last is null)
        {
            BeginTurn();
        }

        _turns.Last!.Value.Add(entry);
        World.Events.Publish(new LedgerRecorded(entry));
        return entry;
    }

    public Entity Spawn(EntityKind kind, string name, EntityId location, Cause cause, Id template = default)
    {
        var entity = new Entity(World.AllocateId(), kind, name) { Template = template, Location = location };
        Record(new SpawnEntity(entity), cause);
        return entity;
    }

    public void Despawn(EntityId target, Cause cause) => Record(new DespawnEntity(target), cause);

    public void Move(EntityId target, EntityId to, Cause cause)
    {
        if (World[target].Location != to)
        {
            Record(new MoveEntity(target, to), cause);
        }
    }

    public void SetPosition(EntityId target, BlockPos? position, Cause cause)
    {
        if (World[target].Position != position)
        {
            Record(new SetPosition(target, position), cause);
        }
    }

    public void SetBlock(BlockPos position, Id material, Cause cause) => Record(new SetBlock(position, material), cause);

    public void SetProperty(EntityId target, Id key, string? value, Cause cause)
    {
        if (World[target].Property(key) != value)
        {
            Record(new SetProperty(target, key, value), cause);
        }
    }

    public void SetFlag(EntityId target, Id key, bool on, Cause cause) =>
        SetProperty(target, key, on ? "true" : null, cause);

    public void SetFact(FactKey key, string? value, Cause cause)
    {
        if (World.Fact(key) != value)
        {
            Record(new SetFact(key, value), cause);
        }
    }

    public void SetBase(EntityId target, StatKey key, double? value, Cause cause)
    {
        CheckStat(key);
        Record(new SetBaseStat(target, key, value), cause);
    }

    /// <summary>
    /// Changes a stat through the modifier pipeline. Permanent additions are folded into the base
    /// value when the entity is next compacted.
    /// </summary>
    public Modifier Adjust(
        EntityId target,
        StatKey key,
        double amount,
        Cause cause,
        Duration? duration = null,
        ModifierOp op = ModifierOp.Add,
        EntityId source = default)
    {
        CheckStat(key);
        var modifier = new Modifier(_sequence + 1, key, amount, op, duration ?? Duration.Permanent, cause, source);
        Record(new AddModifier(target, modifier), cause);
        return modifier;
    }

    public void RemoveModifier(EntityId target, long modifierId, Cause cause) =>
        Record(new RemoveModifier(target, modifierId), cause);

    /// <summary>Moves time on, then expires any timed modifiers that have run out.</summary>
    public void Advance(TimeSpan span, Cause cause)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(span, TimeSpan.Zero);
        if (span == TimeSpan.Zero)
        {
            return;
        }

        Record(new AdvanceClock(World.Clock.Now + span), cause);
        ExpireModifiers();
    }

    public void SetTier(TravelTier tier, Cause cause)
    {
        if (World.Clock.Tier != tier)
        {
            Record(new SetTier(tier), cause);
        }
    }

    public void GainXp(EntityId target, Id skill, double amount, Cause cause)
    {
        if (amount > 0)
        {
            Record(new GainSkillXp(target, skill, amount), cause);
        }
    }

    /// <summary>Removes every timed modifier whose time is up, recording each with its original cause.</summary>
    public void ExpireModifiers()
    {
        var now = World.Clock.Now;
        var expired = World.Entities
            .SelectMany(e => e.Stats.Modifiers.Where(m => m.Duration.HasExpired(now)).Select(m => (e.Id, m)))
            .ToList();
        foreach (var (id, modifier) in expired)
        {
            Record(new RemoveModifier(id, modifier.Id), modifier.Cause with { Text = $"{modifier.Cause.Text} (worn off)" });
        }
    }

    /// <summary>Folds permanent modifiers into base values for every entity that has any.</summary>
    public void Compact()
    {
        foreach (var entity in World.Entities.ToList())
        {
            if (entity.Stats.Modifiers.Any(m => m.Op == ModifierOp.Add && m.Duration.Kind == DurationKind.Permanent))
            {
                Record(new CompactStats(entity.Id, Stats), Cause.Of("snapshot"));
            }
        }
    }

    private void CheckStat(StatKey key)
    {
        var definition = Stats[key.Stat];
        if (definition.IsPairwise && key.Towards.IsNone)
        {
            throw new ArgumentException($"Stat '{key.Stat}' is held between two entities; say towards whom.", nameof(key));
        }
    }
}
