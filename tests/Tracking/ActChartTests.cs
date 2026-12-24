using System.Collections.Generic;
using System.Linq;
using Xunit;
using STS2_DamageCharts.Tracking;

// The run recap's act chart model: one slot per floor of the act, fights on their floor, the rest dashed.
public class ActChartTests
{
    private static FightColumn Fight(int n, int act, int actFloor, FightKind kind = FightKind.Normal, int runFloor = 0) => new()
    {
        Fight = n,
        Meta = new FightMeta { Act = act, ActFloor = actFloor, Kind = kind, Floor = runFloor },
        Dealt = new long[] { 40 }, Taken = new long[] { 15 },
    };

    [Fact]
    public void OneFightFillsItsFloorAndTheRestAreDashed()
    {
        var act = new ActInfo(0, 17, 4);
        var cols = new List<FightColumn> { Fight(1, 0, 4) };
        var (kinds, fight) = ActChart.Slots(act, cols);
        Assert.Equal(17, kinds.Length);
        Assert.Equal(FloorSlot.Fight, kinds[3]);
        Assert.Equal(0, fight[3]);
        Assert.All(kinds.Take(3), k => Assert.Equal(FloorSlot.Passed, k));
        Assert.All(kinds.Skip(4), k => Assert.Equal(FloorSlot.Ahead, k));
        Assert.Equal("Act 1 · damage per floor", ActChart.Title(act));
        Assert.Equal("floor 4 of 17", ActChart.Caption(act));
    }

    [Fact]
    public void NoFightsStillChartsTheAct()
    {
        var act = ActChart.Resolve(new ActInfo(1, 16, 0), new List<FightColumn>());
        var (kinds, fight) = ActChart.Slots(act, new List<FightColumn>());
        Assert.Equal(16, kinds.Length);
        Assert.All(kinds, k => Assert.Equal(FloorSlot.Ahead, k));
        Assert.All(fight, f => Assert.Equal(-1, f));
        Assert.Equal("Act 2 · damage per floor", ActChart.Title(act));
        Assert.Equal("16 floors", ActChart.Caption(act));
    }

    [Fact]
    public void AFullActWithABossAndOtherActsFights()
    {
        var cols = new List<FightColumn>();
        // Act 1's fights are not on act 2's chart.
        cols.Add(Fight(1, 0, 3)); cols.Add(Fight(2, 0, 17, FightKind.Boss));
        int[] fightFloors = { 1, 2, 4, 6, 7, 9, 11, 13, 14 };
        foreach (int f in fightFloors) cols.Add(Fight(cols.Count + 1, 1, f, f == 9 ? FightKind.Elite : FightKind.Normal));
        cols.Add(Fight(cols.Count + 1, 1, 17, FightKind.Boss));
        var act = ActChart.Resolve(new ActInfo(1, 17, 17), cols);
        var (kinds, fight) = ActChart.Slots(act, cols);
        Assert.Equal(17, kinds.Length);
        Assert.DoesNotContain(FloorSlot.Ahead, kinds);
        Assert.Equal(fightFloors.Length + 1, kinds.Count(k => k == FloorSlot.Fight));
        Assert.Equal(FightKind.Boss, cols[fight[16]].Meta.Kind);
        Assert.Equal(FightKind.Elite, cols[fight[8]].Meta.Kind);
        Assert.Equal(FloorSlot.Passed, kinds[2]);   // act 1's floor-3 fight doesn't land on act 2's floor 3
        Assert.Equal("floor 17 of 17", ActChart.Caption(act));
    }

    [Fact]
    public void AFightWithoutAnActIsPlacedByItsRunFloorInActOne()
    {
        var cols = new List<FightColumn> { Fight(1, -1, 0, runFloor: 5) };
        Assert.Equal(5, ActChart.FloorOf(cols[0].Meta, new ActInfo(0, 17, 6)));
        Assert.Equal(0, ActChart.FloorOf(cols[0].Meta, new ActInfo(1, 17, 6)));
    }

    [Fact]
    public void TheFloorCountIsNeverUnderTheFloorsReachedOrFought()
    {
        // A fallback count that came out short still holds every floor fought on.
        var cols = new List<FightColumn> { Fight(1, 0, 19) };
        var act = ActChart.Resolve(new ActInfo(0, 15, 12, FloorsFromGame: false), cols);
        Assert.Equal(19, act.Floors);
        Assert.Equal(19, act.Floor);
        Assert.Equal(FloorSlot.Fight, ActChart.Slots(act, cols).Kinds[18]);
    }
}
