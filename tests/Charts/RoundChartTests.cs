using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using STS2_DamageCharts.Charts;
using STS2_DamageCharts.Tracking;

public class RoundChartTests
{
    private static ChartRow Row(int round, int players, (int Slot, string Src, int Amt, string? Icon)[] dealt, (int Slot, int Amt)[] taken)
    {
        var segs = new List<DealtSeg>[players];
        for (int s = 0; s < players; s++) segs[s] = new List<DealtSeg>();
        var d = new int[players]; var t = new int[players];
        foreach (var (slot, src, amt, icon) in dealt) { segs[slot].Add(new DealtSeg(amt, icon, src)); d[slot] += amt; }
        foreach (var (slot, amt) in taken) t[slot] += amt;
        return new ChartRow(round, d, t, segs);
    }

    [Fact]
    public void PlotRectMatchesTheInCombatChart()
    {
        // Full style, 340x168 at scale 1 with the native frame inset (6, 5): gutter 30, title 26, numbers 18.
        var p = RoundChart.PlotRect(340f, 168f, 1f, 6f, 5f, compact: false, legend: false);
        Assert.Equal(new ChartBox(36f, 31f, 340f - 8f - 6f - 36f, 168f - 18f - 5f - 31f), p);
        var leg = RoundChart.PlotRect(340f, 168f, 1f, 6f, 5f, compact: false, legend: true);
        Assert.Equal(45f, leg.Y);
        var c = RoundChart.PlotRect(216f, 92f, 1f, 6f, 5f, compact: true, legend: true);   // compact never has a legend row
        Assert.Equal(25f, c.Y);
        Assert.Equal(20f, c.X);
    }

    [Fact]
    public void DealtAndTakenShareOneScaleAroundTheBaseline()
    {
        var rows = new List<ChartRow> { Row(1, 1, new[] { (0, "Shiv", 30, (string?)null) }, new[] { (0, 10) }) };
        var plot = new ChartBox(0f, 0f, 120f, 80f);
        var L = RoundChart.Build(rows, 1, plot, 1f, false, 0, 1, 6);
        Assert.Equal(60f, L.BaseY, 3);                       // 30 : 10 of 80 px
        Assert.Equal(2f, L.PerDamage, 3);
        var seg = Assert.Single(L.Segs);
        Assert.Equal(60f - 60f, seg.Bar.Y, 3);
        var taken = Assert.Single(L.Taken);
        Assert.Equal(61f, taken.Bar.Y, 3);
        Assert.Equal(19f, taken.Bar.H, 3);
        Assert.Equal(3, L.Grid.Count);                       // baseline + both peaks
    }

    [Fact]
    public void CellsAreSeventyPercentBarsLeftAlignedByCapacity()
    {
        var rows = new List<ChartRow> { Row(1, 2, new[] { (0, "A", 5, (string?)null), (1, "B", 5, (string?)null) }, new (int, int)[0]) };
        var L = RoundChart.Build(rows, 2, new ChartBox(0f, 0f, 120f, 60f), 1f, false, 0, 1, 6);
        Assert.Equal(2, L.Cells.Count);
        Assert.Equal(10f, L.Cells[1].Box.X, 3);               // group 20 px wide (120 / 6), two 10 px cells
        Assert.Equal(1.5f, L.Segs[0].Bar.X, 3);
        Assert.Equal(7f, L.Segs[0].Bar.W, 3);
    }

    [Fact]
    public void RepeatsMergeAndGetXnAndIconsWhenTheyFit()
    {
        var rows = new List<ChartRow> { Row(1, 1, new[] { (0, "Shiv", 10, (string?)"shiv.png"), (0, "Shiv", 10, (string?)"shiv.png"), (0, "Bash", 1, (string?)"bash.png") }, new (int, int)[0]) };
        var L = RoundChart.Build(rows, 1, new ChartBox(0f, 0f, 240f, 100f), 1f, false, 0, 1, 6);
        Assert.Equal(2, L.Segs.Count);
        var shiv = L.Segs[0];
        Assert.Equal(2, shiv.Count);
        Assert.Equal("shiv.png", shiv.Icon);
        Assert.True(shiv.XnX >= 0f);
        Assert.Null(L.Segs[1].Icon);                         // 1 damage: too short for an icon
        var compact = RoundChart.Build(rows, 1, new ChartBox(0f, 0f, 240f, 100f), 1f, true, 0, 1, 8);
        Assert.True(compact.Segs[0].XnX < 0f);                // no xN in the compact strip
    }

    [Fact]
    public void ShowsEveryRoundGivenAndDimsByIndex()
    {
        var rows = Enumerable.Range(1, 14).Select(r => Row(r, 1, new[] { (0, "A", r, (string?)null) }, new (int, int)[0])).ToList();
        var L = RoundChart.Build(rows, 1, new ChartBox(0f, 0f, 196f, 100f), 1f, false, 0, 14, 6, i => i < 6);
        Assert.Equal(14, L.Cells.Count);                      // capacity grows to the round count
        Assert.Equal(14f, L.Cells[1].Box.X, 3);
        Assert.True(L.Segs[0].Dim);
        Assert.False(L.Segs[13].Dim);
        Assert.Equal(14, L.MaxDealt);
        Assert.Equal(7, L.Labels.Count);                      // 14 px groups: every second number
        Assert.Equal(3, L.Labels[1].Round);
    }

    [Theory]
    [InlineData(40f, 1)]
    [InlineData(16f, 1)]
    [InlineData(15f, 2)]
    [InlineData(5f, 4)]
    public void LabelEvery(float groupW, int want) => Assert.Equal(want, RoundChart.LabelEvery(groupW, 1f));

    [Fact]
    public void CellAtFindsThePlayerSlice()
    {
        var rows = new List<ChartRow> { Row(4, 2, new (int, string, int, string?)[0], new[] { (1, 3) }) };
        var L = RoundChart.Build(rows, 2, new ChartBox(0f, 0f, 120f, 60f), 1f, false, 0, 1, 6);
        var c = L.CellAt(15f, 30f);
        Assert.NotNull(c);
        Assert.Equal(4, c!.Value.Round);
        Assert.Equal(1, c.Value.Slot);
        Assert.Null(L.CellAt(500f, 30f));
    }

    [Fact]
    public void EmptyChartHasOnlyTheBaseline()
    {
        var L = RoundChart.Build(new List<ChartRow>(), 1, new ChartBox(0f, 0f, 100f, 50f), 1f, false, 0, 0, 6);
        Assert.Single(L.Grid);
        Assert.Equal(50f, L.BaseY);
        Assert.Empty(L.Cells);
    }

    // Option B: this round's column is the last one; the coming enemy turn's forecast goes there, at the real bars'
    // damage per pixel.
    [Fact]
    public void TheForecastIsTheLastColumnOnTheSameScale()
    {
        var rows = Enumerable.Range(1, 4).Select(r => Row(r, 1, new[] { (0, "Strike", 10, (string?)null) }, new[] { (0, 5) })).ToList();
        var plot = new ChartBox(0, 0, 100, 60);
        var c = RoundChart.BuildCombat(rows, 1, plot, 62, 1f, 5, 5, 20, 0);
        Assert.Equal(4, c.Bars.Cells.Count);
        Assert.Equal(5, c.GhostLabel!.Value.Round);
        var g = c.Ghost!.Value;
        Assert.Equal(80f, c.GhostCell.X, 2);                                   // the fifth of five columns
        Assert.Equal(20 * c.Bars.PerDamage, g.H + 1f, 2);                       // 20 damage, one damage per px as the bars
        Assert.Equal(5 * c.Bars.PerDamage, c.Bars.Taken[0].Bar.H + 1f, 2);
        Assert.Equal(20, c.Bars.MaxTaken);                                      // the scale makes room for it
    }

    [Fact]
    public void ManyRoundsKeepTheMostRecentWithThisRoundLast()
    {
        var rows = Enumerable.Range(1, 12).Select(r => Row(r, 1, new[] { (0, "Strike", 6, (string?)null) }, new (int, int)[0])).ToList();
        var c = RoundChart.BuildCombat(rows, 1, new ChartBox(0, 0, 120, 60), 62, 1f, 6, 13, 8, 0);
        Assert.Equal(new[] { 8, 9, 10, 11, 12 }, c.Bars.Cells.Select(x => x.Round).ToArray());
        Assert.Equal(100f, c.GhostCell.X, 2);
    }

    [Fact]
    public void AThisTurnColumnTakesTheForecastUnderWhatItAlreadyTook()
    {
        // Round 5 already has a column (the player dealt 8 and took 3 from their own card): the forecast hangs below the 3.
        var rows = new List<ChartRow>
        {
            Row(4, 2, new[] { (0, "Strike", 6, (string?)null) }, new[] { (1, 4) }),
            Row(5, 2, new[] { (0, "Bash", 8, (string?)null) }, new[] { (1, 3) }),
        };
        var c = RoundChart.BuildCombat(rows, 2, new ChartBox(0, 0, 80, 60), 62, 1f, 4, 5, 10, localSlot: 1);
        Assert.Equal(2, c.Bars.Cells.Select(x => x.Round).Distinct().Count());
        Assert.Equal(20f, c.GhostCell.X, 2);                                    // round 5's column, not a new one
        var g = c.Ghost!.Value;
        Assert.Equal(c.Bars.BaseY + 1f + 3 * c.Bars.PerDamage, g.Y, 2);
        Assert.True(g.X >= 30f, "in the local player's (second) cell");
        Assert.DoesNotContain(c.Bars.Labels, l => l.Round == 5);                // one gold 5, not two
        Assert.Equal(13, c.Bars.MaxTaken);
    }

    [Fact]
    public void NoForecastMeansNoGhost()
    {
        var rows = new List<ChartRow> { Row(1, 1, new[] { (0, "Strike", 6, (string?)null) }, new (int, int)[0]) };
        var c = RoundChart.BuildCombat(rows, 1, new ChartBox(0, 0, 80, 60), 62, 1f, 4, 1, null, 0);
        Assert.Null(c.Ghost);
        Assert.Null(c.GhostLabel);
    }

    // No layout shift: the columns don't move when the forecast appears or goes, or when this round's first bar lands
    // (before it, this round's column is empty; after, its bar is in the same column).
    [Fact]
    public void ColumnsStayPutWithOrWithoutTheForecastAndThisRoundsFirstBar()
    {
        var past = Enumerable.Range(1, 11).Select(r => Row(r, 2, new[] { (0, "Strike", 6 + r, (string?)null) }, new[] { (1, r % 3) })).ToList();
        var withNow = past.Append(Row(12, 2, new[] { (0, "Bash", 9, (string?)null) }, new (int, int)[0])).ToList();
        var plot = new ChartBox(10, 0, 160, 60);
        var layouts = new[]
        {
            RoundChart.BuildCombat(past, 2, plot, 62, 1f, 8, 12, 9, 0, 10),
            RoundChart.BuildCombat(past, 2, plot, 62, 1f, 8, 12, null, 0, 10),
            RoundChart.BuildCombat(withNow, 2, plot, 62, 1f, 8, 12, 9, 0, 10),
            RoundChart.BuildCombat(withNow, 2, plot, 62, 1f, 8, 12, null, 0, 10),
        };
        foreach (var l in layouts)
        {
            Assert.Equal(layouts[0].GhostCell, l.GhostCell);   // this round's column
            foreach (var c in l.Bars.Cells.Where(c => c.Round < 12))
                Assert.Equal(layouts[0].Bars.Cells.Single(x => x.Round == c.Round && x.Slot == c.Slot).Box.X, c.Box.X, 3);
            Assert.Equal(new[] { 5, 6, 7, 8, 9, 10, 11 }, l.Bars.Cells.Where(c => c.Round < 12).Select(c => c.Round).Distinct().ToArray());
        }
        Assert.Contains(layouts[2].Bars.Cells, c => c.Round == 12 && Math.Abs(c.Box.X - layouts[0].GhostCell.X) < 0.01f);
    }

    // The scale floor: one small early round doesn't fill the chart. Each side spans at least ScaleFloor(maxHp) damage
    // (a tenth of max HP, never under 10); above the floor the real peak sets the scale as before.
    [Theory]
    [InlineData(80, 10)]
    [InlineData(70, 10)]
    [InlineData(150, 15)]
    [InlineData(0, 10)]
    public void TheScaleFloorIsATenthOfMaxHp(int maxHp, long floor) => Assert.Equal(floor, RoundChart.ScaleFloor(maxHp));

    [Fact]
    public void OneEarlyRoundDoesNotFillTheChart()
    {
        var rows = new List<ChartRow> { Row(1, 1, new[] { (0, "Strike", 6, (string?)null) }, new (int, int)[0]) };
        var plot = new ChartBox(0, 0, 100, 60);
        var c = RoundChart.BuildCombat(rows, 1, plot, 62, 1f, 5, 1, 0, 0, RoundChart.ScaleFloor(80));
        float dealtH = c.Bars.Segs.Sum(s => s.Bar.H);
        Assert.Equal(60f / 20f, c.Bars.PerDamage, 3);                           // 10 a side: 20 damage over 60 px
        Assert.InRange(dealtH, 6 * c.Bars.PerDamage - 1.5f, 6 * c.Bars.PerDamage + 0.5f);
        Assert.True(dealtH < 60f * 0.5f, "a 6-damage round fills well under the dealt side");
        Assert.Equal(30f, c.Bars.BaseY, 2);                                     // room below for what comes in
        // Past the floor the peak sets it, as without a floor.
        var big = new List<ChartRow> { Row(1, 1, new[] { (0, "Strike", 50, (string?)null) }, new[] { (0, 30) }) };
        var b = RoundChart.BuildCombat(big, 1, plot, 62, 1f, 5, 2, null, 0, 10);
        Assert.Equal(60f / 80f, b.Bars.PerDamage, 3);
        Assert.Equal(b.Bars.Plot.Y, b.Bars.Grid.Single(g => g.Value == 50).Y, 2);
    }
}
