using System.Collections.Generic;
using Xunit;
using STS2_DamageCharts.Tracking;

public class RecapRowsTests
{
    private static List<SourceEntry> Sources(params long[] amounts)
    {
        var list = new List<SourceEntry>();
        for (int i = 0; i < amounts.Length; i++) list.Add(new SourceEntry($"S{i}", amounts[i], null, hits: i + 1));
        return list;
    }

    [Fact]
    public void TopFoursAndFoldsTheRestIntoEverythingElse()
    {
        var src = Sources(50, 20, 10, 8, 6, 4, 2);   // total 100
        var rows = RecapRows.Top(src, 100, 4, out var rest);
        Assert.Equal(5, rows.Count);
        Assert.Equal("S0", rows[0].Name);
        Assert.Equal(0.5, rows[0].Share, 6);
        Assert.Equal(50, rows[0].Pct);
        Assert.Equal(1, rows[0].Hits);
        Assert.True(rows[4].IsRest);
        Assert.Equal(RecapRows.RestName, rows[4].Name);
        Assert.Equal(12, rows[4].Amount);
        Assert.Equal(3, rest.Count);
    }

    [Fact]
    public void OneSourcePastTheTopIsShownNotFolded()
    {
        var rows = RecapRows.Top(Sources(5, 4, 3, 2, 1), 15, 4, out var rest);
        Assert.Equal(5, rows.Count);
        Assert.False(rows[4].IsRest);
        Assert.Empty(rest);
    }

    [Fact]
    public void ShortListsShowEverything()
    {
        var rows = RecapRows.Top(Sources(9, 1), 10, 4, out var rest);
        Assert.Equal(2, rows.Count);
        Assert.Empty(rest);
        Assert.Empty(RecapRows.Top(new List<SourceEntry>(), 0, 4, out _));
    }

    [Fact]
    public void SoloCardListsTopEightAndIsSizedToItsContent()
    {
        // 3 dealt sources, 1 taken source: 4 lines at the tallest row height, nowhere near the 600 px available.
        var (top, rowH, h) = RecapRows.FitCards(1, new[] { 3 }, new[] { 1 }, false, 600f);
        Assert.Equal(8, top);
        Assert.Equal(RecapRows.RowMax, rowH);
        Assert.Equal(RecapRows.CardBase + 4 * RecapRows.RowMax, h);
    }

    [Fact]
    public void FourPlayersListTopFourAndShrinkBeforeFolding()
    {
        var many = new[] { 20, 20, 20, 20 };
        var (top, rowH, h) = RecapRows.FitCards(4, many, many, true, 450f);
        Assert.Equal(4, top);                                           // 5 + 5 lines
        Assert.True(rowH < RecapRows.RowMax && rowH >= RecapRows.RowMin);
        Assert.True(h <= 450.5f);
    }

    [Fact]
    public void FoldsMoreWhenEvenSmallRowsDoNotFit()
    {
        var many = new[] { 20 };
        var (top, rowH, _) = RecapRows.FitCards(1, many, many, false, 188f + 10 * 22f);
        Assert.Equal(4, top);                                           // 5 + 5 lines at 22 px
        Assert.Equal(RecapRows.RowMin, rowH);
    }

    [Theory]
    [InlineData(0, 4, 1)]
    [InlineData(5, 4, 5)]
    [InlineData(6, 4, 5)]
    [InlineData(3, 8, 3)]
    public void LinesCountTheRestRow(int count, int top, int want) => Assert.Equal(want, RecapRows.Lines(count, top));

    [Theory]
    [InlineData(1, "1 fight")]
    [InlineData(0, "0 fights")]
    [InlineData(14, "14 fights")]
    public void CountPluralizes(long n, string want) => Assert.Equal(want, RecapRows.Count(n, "fight"));

    [Fact]
    public void BarWidthKeepsAFloorForTinySharesAndNoneForZero()
    {
        Assert.Equal(50f, RecapRows.BarWidth(0.5, 100f, 2f));
        Assert.Equal(2f, RecapRows.BarWidth(0.001, 100f, 2f));
        Assert.Equal(0f, RecapRows.BarWidth(0, 100f, 2f));
        Assert.Equal(100f, RecapRows.BarWidth(1.5, 100f, 2f));
    }

    [Fact]
    public void SplitPutsTheLineWhereTheBiggestBarsMeet()
    {
        var s = RecapRows.Split(300, 100, 120f);
        Assert.Equal(90f, s.DealtH, 3);
        Assert.Equal(30f, s.TakenH, 3);
        Assert.Equal(0.3, s.PxPerDamage, 6);
        var empty = RecapRows.Split(0, 0, 120f);
        Assert.Equal(120f, empty.DealtH);
        Assert.Equal(0.0, empty.PxPerDamage);
    }

    [Theory]
    [InlineData(5f, 0)]
    [InlineData(49.9f, 1)]
    [InlineData(-1f, -1)]
    [InlineData(150f, -1)]
    public void ColumnAtMapsXToAFight(float x, int want) => Assert.Equal(want, RecapRows.ColumnAt(x + 10f, 10f, 40f, 3));

    [Fact]
    public void FightLabelReadsFloorKindAndName()
    {
        Assert.Equal("F31 · Boss · Queen", RecapRows.FightLabel(31, new FightMeta { Floor = 31, Kind = FightKind.Boss, Name = "Queen" }));
        Assert.Equal("F7 · Cultist", RecapRows.FightLabel(3, new FightMeta { Floor = 7, Name = "Cultist" }));
        Assert.Equal("Fight 3", RecapRows.FightLabel(3, new FightMeta { Name = "ENCOUNTER.FOO.title" }));
        Assert.Equal("Fight 2", RecapRows.FightLabel(2, null));
    }

    [Fact]
    public void SourceDetailListsBestFightsFirst()
    {
        var row = new ShareRow("Shiv", 60, null, 0.4, 40, 0, false);
        var byFight = new List<(int, FightMeta, long, int)>
        {
            (1, new FightMeta { Floor = 2 }, 10, 3),
            (2, new FightMeta { Floor = 5, Kind = FightKind.Elite, Name = "Nob" }, 50, 7),
        };
        var d = RecapRows.SourceDetail("Brian", false, row, byFight);
        Assert.Equal("Shiv", d.Title);
        Assert.Equal("Brian · 40% of dealt · 10 hits", d.Players[0].Label);
        Assert.Equal("F5 · Elite · Nob", d.Players[0].Dealt[0].Name);
        Assert.Equal(60, d.Players[0].DealtTotal);
    }

    [Fact]
    public void RestDetailListsFoldedSourcesOnTheirSide()
    {
        var rest = Sources(6, 4);
        var d = RecapRows.RestDetail("Brian", true, rest, 100);
        Assert.Equal(10, d.Players[0].TakenTotal);
        Assert.Equal(2, d.Players[0].Taken.Count);
        Assert.Equal(6, d.Players[0].Taken[0].Pct);
        Assert.Empty(d.Players[0].Dealt);
    }

    [Fact]
    public void FightDetailHasEveryPlayer()
    {
        var col = new FightColumn { Fight = 4, Meta = new FightMeta { Floor = 9, Rounds = 5 }, Dealt = new long[] { 10, 20 }, Taken = new long[] { 1, 2 } };
        var d = RecapRows.FightDetail(col, new[] { "A", "B" }, 2);
        Assert.Equal("F9 · 5 rounds", d.Title);
        Assert.Equal(2, d.Players.Count);
        Assert.Equal("B", d.Players[1].Label);
        Assert.Equal(20, d.Players[1].DealtTotal);
    }

    // ----- RunAggregate: what the recap and the fight screen read -----

    private static SourceSnapshot Snap(long dealt, int hits, string potion, params Hit[] fightHits)
    {
        var ps = new PlayerSources { DealtTotal = dealt };
        ps.Dealt.Add(new SourceEntry("Shiv", dealt, null, hits));
        ps.Potions.Add(new SourceEntry(potion, 1, null));
        return new SourceSnapshot(new[] { ps }, new[] { "Brian" }, 1, 0, new LogEntry[0], fightHits);
    }

    private static ChartSnapshot Chart() => new(new List<ChartRow>(), new string[1], 1);

    [Fact]
    public void RunAggregateKeepsEachFightsHitsColumnsAndSourceBreakdown()
    {
        var run = new RunAggregate();
        var h = new Hit(1, HitKind.Dealt, 0, "Shiv", null, 0, "Nob", -1, 4);
        run.Fold(Snap(12, 3, "Fire Potion", h, h, h), Chart(), new FightMeta { Floor = 2 });
        run.Fold(Snap(30, 5, "Fire Potion"), Chart(), new FightMeta { Floor = 5, Kind = FightKind.Elite });

        Assert.Equal(3, run.FightHits(1).Count);
        Assert.Empty(run.FightHits(2));
        Assert.Empty(run.FightHits(9));

        var cols = run.FightColumns();
        Assert.Equal(2, cols.Count);
        Assert.Equal(30, cols[1].Dealt[0]);
        Assert.Equal(FightKind.Elite, cols[1].Meta.Kind);

        var byFight = run.SourceByFight(0, false, "Shiv");
        Assert.Equal(2, byFight.Count);
        Assert.Equal(5, byFight[1].Hits);

        var snap = run.RunSourceSnapshot();
        Assert.Equal(8, snap.PerPlayer[0].Dealt[0].Hits);              // hits summed over the run
        Assert.Single(snap.PerPlayer[0].Potions);                        // potions now reach the recap
        Assert.Equal(2, snap.PerPlayer[0].Potions[0].Total);             // used twice
    }
}
