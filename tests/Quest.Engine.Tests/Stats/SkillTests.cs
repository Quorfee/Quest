using Quest.Engine.Core;
using Quest.Engine.Ledger;
using Quest.Engine.Skills;
using Quest.Engine.Stats;
using Quest.Engine.Tests.Support;

namespace Quest.Engine.Tests.Stats;

public class SkillTests
{
    private static readonly Id Digging = Id.Parse("base:digging");
    private readonly TestWorld _t = new();
    private readonly SkillService _skills;

    public SkillTests()
    {
        _skills = new SkillService(_t.Ledger, _t.Stats, new Dictionary<Id, SkillDefinition>
        {
            [Digging] = new() { Id = Digging, Name = "digging", GoverningStats = [CoreStats.Strength, CoreStats.Stamina], XpPerUse = 5 },
        });
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(4.9, 0)]
    [InlineData(5, 1)]
    [InlineData(20, 2)]
    [InlineData(500, 10)]
    public void Levels_follow_experience(double xp, int level) => Assert.Equal(level, SkillMath.LevelFor(xp));

    [Fact]
    public void Practice_grows_a_skill()
    {
        var you = _t.Spawn();

        var level = 0;
        for (var i = 0; i < 4; i++)
        {
            level = _skills.Practise(you.Id, Digging);
        }

        Assert.Equal(2, level);
        Assert.Equal(20, you.Skills[Digging]);
    }

    [Fact]
    public void Stronger_attributes_learn_faster()
    {
        var weak = _t.Spawn("weak");
        var strong = _t.Spawn("strong");
        _t.Ledger.SetBase(strong.Id, CoreStats.Strength, 20, Cause.Of("born strong"));
        _t.Ledger.SetBase(strong.Id, CoreStats.Stamina, 20, Cause.Of("born strong"));

        _skills.Practise(weak.Id, Digging);
        _skills.Practise(strong.Id, Digging);

        Assert.Equal(2 * weak.Skills[Digging], strong.Skills[Digging]);
    }

    [Fact]
    public void Attributes_cap_how_far_a_skill_can_go()
    {
        var you = _t.Spawn();
        _t.Ledger.SetBase(you.Id, CoreStats.Strength, 2, Cause.Of("frail"));
        _t.Ledger.SetBase(you.Id, CoreStats.Stamina, 2, Cause.Of("frail"));

        Assert.Equal(46, _skills.Cap(you.Id, Digging));
        for (var i = 0; i < 5000; i++)
        {
            _skills.Practise(you.Id, Digging, difficulty: 10);
        }

        Assert.Equal(46, _skills.Level(you.Id, Digging));
    }

    [Fact]
    public void Levelling_up_is_announced()
    {
        var you = _t.Spawn();
        var improved = new List<SkillImproved>();
        _t.Events.Subscribe<SkillImproved>(improved.Add);

        _skills.Practise(you.Id, Digging);

        var e = Assert.Single(improved);
        Assert.Equal(1, e.Level);
    }

    [Fact]
    public void Skill_experience_is_a_ledger_change_and_undoes()
    {
        var you = _t.Spawn();
        _t.Ledger.BeginTurn();
        _skills.Practise(you.Id, Digging, cause: Cause.Of("digging north"));

        Assert.IsType<GainSkillXp>(_t.Ledger.CurrentTurn.Single().Change);
        _t.Ledger.UndoTurn();
        Assert.Equal(0, _skills.Level(you.Id, Digging));
    }
}
