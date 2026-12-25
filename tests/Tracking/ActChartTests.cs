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
    public void AnActOneFightWithoutAnActFloorUsesItsRunFloor()
    {
        var m = new FightMeta { Act = 0, ActFloor = 0, Floor = 7 };
        Assert.Equal(7, ActChart.FloorOf(m, new ActInfo(0, 17, 8)));
        Assert.Equal(0, ActChart.FloorOf(m, new ActInfo(1, 17, 8)));
    }

    [Fact]
    public void AfterAContinueTheFloorsBeforeTrackingAreUnknownNotPassed()
    {
        // Continued on act 1 floor 6; fights on 7 and 9 since.
        var cols = new List<FightColumn> { Fight(1, 0, 7), Fight(2, 0, 9) };
        var act = ActChart.Pick(new ActInfo(0, 17, 10), new Dictionary<int, ActInfo>(), cols, new TrackStart(0, 6, Fresh: false));
        var (kinds, _) = ActChart.Slots(act, cols);
        Assert.All(kinds.Take(6), k => Assert.Equal(FloorSlot.Unknown, k));
        Assert.Equal(FloorSlot.Fight, kinds[6]);
        Assert.Equal(FloorSlot.Passed, kinds[7]);
        Assert.Equal(FloorSlot.Ahead, kinds[10]);
        // A fresh run has no unknown floors.
        var fresh = ActChart.Pick(new ActInfo(0, 17, 10), new Dictionary<int, ActInfo>(), cols, new TrackStart(0, 0, Fresh: true));
        Assert.DoesNotContain(FloorSlot.Unknown, ActChart.Slots(fresh, cols).Kinds);
    }

    [Fact]
    public void RightAfterAnActTransitionTheLastActWithFightsIsCharted()
    {
        var cols = new List<FightColumn> { Fight(1, 0, 2), Fight(2, 0, 17, FightKind.Boss) };
        var seen = new Dictionary<int, ActInfo> { [0] = new ActInfo(0, 17, 17), [1] = new ActInfo(1, 16, 1) };
        var act = ActChart.Pick(new ActInfo(1, 16, 1), seen, cols, new TrackStart(0, 0, true));
        Assert.Equal(0, act.Index);
        Assert.Equal(17, act.Floors);
        Assert.Equal("Act 1 · damage per floor", ActChart.Title(act));
        // Once act 2 has a fight, act 2 is charted.
        cols.Add(Fight(3, 1, 2));
        Assert.Equal(1, ActChart.Pick(new ActInfo(1, 16, 2), seen, cols, new TrackStart(0, 0, true)).Index);
        // An earlier act with no record of its size is sized by its fights.
        var unseen = ActChart.Pick(new ActInfo(1, 16, 1), new Dictionary<int, ActInfo>(), new List<FightColumn> { Fight(1, 0, 5) }, null);
        Assert.Equal((0, 5), (unseen.Index, unseen.Floors));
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
