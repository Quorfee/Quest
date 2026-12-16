using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.State;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;
using Quest.Engine.Time;

namespace Quest.Engine.Tests.Stats;

public class LedgerTests
{
    private readonly TestWorld _t = new();

    [Fact]
    public void Current_value_is_base_plus_active_entries()
    {
        var you = _t.Spawn();
        _t.Ledger.Adjust(you.Id, CoreStats.Warmth, -15, Cause.Of("your cloak is soaked from the river crossing"));
        _t.Ledger.Adjust(you.Id, CoreStats.Warmth, 5, Cause.Of("a hot drink"));

        Assert.Equal(90, _t.Stats.Value(you.Id, CoreStats.Warmth));
    }

    [Fact]
    public void Scale_modifiers_apply_after_additions_and_values_clamp_to_the_range()
    {
        var you = _t.Spawn();
        _t.Ledger.Adjust(you.Id, CoreStats.Strength, 2, Cause.Of("training"));
        _t.Ledger.Adjust(you.Id, CoreStats.Strength, 0.5, Cause.Of("a giant's draught"), op: ModifierOp.Scale);
        Assert.Equal(18, _t.Stats.Value(you.Id, CoreStats.Strength));

        _t.Ledger.Adjust(you.Id, CoreStats.Health, 50, Cause.Of("a feast"));
        Assert.Equal(100, _t.Stats.Value(you.Id, CoreStats.Health));
    }

    [Fact]
    public void Timed_entries_expire_into_history_when_time_passes()
    {
        var you = _t.Spawn();
        _t.Ledger.Adjust(you.Id, CoreStats.Warmth, -20, Cause.Of("soaked"), Duration.For(_t.World.Clock.Now, TimeSpan.FromHours(1)));
        Assert.Equal(80, _t.Stats.Value(you.Id, CoreStats.Warmth));

        _t.Ledger.Advance(TimeSpan.FromMinutes(59), Cause.Of("waiting"));
        Assert.Equal(80, _t.Stats.Value(you.Id, CoreStats.Warmth));

        _t.Ledger.Advance(TimeSpan.FromMinutes(1), Cause.Of("waiting"));
        Assert.Equal(100, _t.Stats.Value(you.Id, CoreStats.Warmth));
        var historic = Assert.Single(_t.World.History);
        Assert.Equal("soaked", historic.Modifier.Cause.Text);
    }

    [Fact]
    public void Conditional_entries_apply_only_while_their_condition_holds()
    {
        var you = _t.Spawn();
        var outdoors = Id.Parse("base:outdoors");
        var condition = new Toggle();
        _t.Handlers.Register<IConditionHandler>(outdoors, condition);
        _t.Ledger.Adjust(you.Id, CoreStats.Warmth, -10, Cause.Of("the wind"), Duration.While(outdoors));

        condition.On = true;
        Assert.Equal(90, _t.Stats.Value(you.Id, CoreStats.Warmth));
        condition.On = false;
        Assert.Equal(100, _t.Stats.Value(you.Id, CoreStats.Warmth));
    }

    [Fact]
    public void Explain_lists_the_causes_behind_a_value_newest_first()
    {
        var you = _t.Spawn();
        _t.Ledger.Adjust(you.Id, CoreStats.Warmth, -10, Cause.Of("drizzle"));
        _t.Ledger.Adjust(you.Id, CoreStats.Warmth, -15, Cause.Of("the river crossing"));

        Assert.Equal(["the river crossing", "drizzle"], _t.Stats.Explain(you.Id, CoreStats.Warmth).Select(m => m.Cause.Text));
    }

    [Fact]
    public void Pairwise_stats_are_held_towards_a_specific_entity()
    {
        var you = _t.Spawn();
        var miller = _t.Spawn("miller", EntityKind.Npc);
        _t.Ledger.Adjust(miller.Id, new StatKey(CoreStats.Obligation, you.Id), 3, Cause.Of("you mended the wheel"));

        Assert.Equal(3, _t.Stats.Value(miller.Id, CoreStats.Obligation, you.Id));
        Assert.Equal(0, _t.Stats.Value(miller.Id, CoreStats.Obligation, miller.Id));
        Assert.Throws<ArgumentException>(() => _t.Ledger.Adjust(miller.Id, CoreStats.Obligation, 1, Cause.Of("?")));
    }

    [Fact]
    public void Compact_folds_permanent_additions_into_the_base_and_keeps_the_value()
    {
        var you = _t.Spawn();
        _t.Ledger.Adjust(you.Id, CoreStats.Hunger, 10, Cause.Of("a long walk"));
        _t.Ledger.Adjust(you.Id, CoreStats.Hunger, 5, Cause.Of("digging"));
        _t.Ledger.Adjust(you.Id, CoreStats.Warmth, -5, Cause.Of("fog"), Duration.For(_t.World.Clock.Now, TimeSpan.FromHours(2)));

        _t.Ledger.Compact();

        Assert.Equal(15, _t.Stats.Value(you.Id, CoreStats.Hunger));
        Assert.Equal(15, you.Stats.BaseValues[CoreStats.Hunger]);
        var remaining = Assert.Single(you.Stats.Modifiers);
        Assert.Equal("fog", remaining.Cause.Text);
        Assert.Equal(2, _t.World.History.Count);
    }

    [Fact]
    public void Undo_reverts_every_change_of_the_last_turn()
    {
        var you = _t.Spawn();
        var lamp = _t.Ledger.Spawn(EntityKind.Item, "lamp", EntityId.None, Cause.Of("test"));
        var start = _t.World.Clock.Now;

        _t.Ledger.BeginTurn();
        _t.Ledger.Move(lamp.Id, you.Id, Cause.Of("you take the lamp"));
        _t.Ledger.SetFlag(lamp.Id, Id.Parse("base:lit"), true, Cause.Of("you light it"));
        _t.Ledger.SetFact(new FactKey(Id.Parse("base:has-light"), you.Id), "true", Cause.Of("you light it"));
        _t.Ledger.Adjust(you.Id, CoreStats.Warmth, -5, Cause.Of("cold"), Duration.For(_t.World.Clock.Now, TimeSpan.FromMinutes(1)));
        _t.Ledger.Advance(TimeSpan.FromMinutes(2), Cause.Of("time passes"));
        _t.Ledger.Compact();

        Assert.True(_t.Ledger.UndoTurn());

        Assert.Equal(EntityId.None, lamp.Location);
        Assert.False(lamp.Flag(Id.Parse("base:lit")));
        Assert.Empty(_t.World.Facts);
        Assert.Empty(you.Stats.Modifiers);
        Assert.Empty(_t.World.History);
        Assert.Equal(start, _t.World.Clock.Now);
        Assert.False(_t.Ledger.UndoTurn());
    }

    [Fact]
    public void Undo_only_reaches_back_as_far_as_the_undo_depth()
    {
        var you = _t.Spawn();
        _t.Ledger.BeginTurn();
        _t.Ledger.Adjust(you.Id, CoreStats.Hunger, 1, Cause.Of("one"));
        _t.Ledger.BeginTurn();
        _t.Ledger.Adjust(you.Id, CoreStats.Hunger, 2, Cause.Of("two"));

        Assert.True(_t.Ledger.UndoTurn());
        Assert.False(_t.Ledger.UndoTurn());
        Assert.Equal(1, _t.Stats.Value(you.Id, CoreStats.Hunger));
    }

    [Fact]
    public void Every_change_is_published_with_its_cause_and_time()
    {
        var recorded = new List<LedgerEntry>();
        _t.Events.Subscribe<LedgerRecorded>(e => recorded.Add(e.Entry));
        var you = _t.Spawn();

        _t.Ledger.Adjust(you.Id, CoreStats.Health, -3, Cause.Of("an adder bite"));

        Assert.Equal(2, recorded.Count);
        Assert.IsType<AddModifier>(recorded[1].Change);
        Assert.Equal("an adder bite", recorded[1].Cause.Text);
        Assert.Equal(GameTime.At(1, 8), recorded[1].At);
        Assert.True(recorded[1].Sequence > recorded[0].Sequence);
    }

    [Fact]
    public void Despawned_entities_come_back_on_undo()
    {
        var bread = _t.Ledger.Spawn(EntityKind.Item, "bread", EntityId.None, Cause.Of("test"));
        _t.Ledger.BeginTurn();
        _t.Ledger.Despawn(bread.Id, Cause.Of("you eat the bread"));
        Assert.Null(_t.World.Find(bread.Id));

        _t.Ledger.UndoTurn();
        Assert.Same(bread, _t.World.Find(bread.Id));
    }

    private sealed class Toggle : IConditionHandler
    {
        public bool On { get; set; }

        public bool IsMet(WorldState world, EntityId subject) => On;
    }
}
