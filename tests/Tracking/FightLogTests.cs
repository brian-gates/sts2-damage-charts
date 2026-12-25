using System.Collections.Generic;
using System.Linq;
using Xunit;
using STS2_DamageCharts.Tracking;

public class FightLogTests
{
    private static Hit Dealt(int round, int slot, string card, string target, long amount, string? icon = null) =>
        new(round, HitKind.Dealt, slot, card, null, slot, target, -1, amount, icon);

    private static Hit Taken(int round, int slot, string attacker, long amount) =>
        new(round, HitKind.Taken, slot, attacker, null, -1, $"P{slot}", slot, amount);

    // Three rounds: round 1 has 3 rows, round 2 has 1, round 3 has 2.
    private static FightRoundsView Fight() => FightRounds.Build(new List<Hit>
    {
        Dealt(1, 0, "Strike", "Nob", 6), Dealt(1, 0, "Shiv", "Nob", 4), Taken(1, 0, "Nob", 9),
        Dealt(2, 0, "Bash", "Nob", 8),
        Dealt(3, 0, "Shiv", "Nob", 4), Taken(3, 0, "Nob", 14),
    }, 1);

    private static int[] Rounds(FightRoundsView fv) => fv.Rounds.Select(r => r.Round).ToArray();

    // ----- Fold state -----

    [Fact]
    public void RoundsStartCollapsedAndToggleOpenAndShut()
    {
        var f = new RoundFold();
        Assert.False(f.IsOpen(1));
        f.Toggle(1);
        Assert.True(f.IsOpen(1));
        Assert.False(f.IsOpen(2));
        f.Toggle(1);
        Assert.False(f.IsOpen(1));
    }

    [Fact]
    public void ExpandAllOpensEveryRoundAndCollapseAllClosesThem()
    {
        var f = new RoundFold();
        var rounds = new[] { 1, 2, 3 };
        Assert.False(f.AllOpen(rounds));
        f.ExpandAll(rounds);
        Assert.True(f.AllOpen(rounds));
        Assert.All(rounds, r => Assert.True(f.IsOpen(r)));
        f.Toggle(2);
        Assert.False(f.AllOpen(rounds));                // one closed: the toggle reads "Expand all" again
        f.CollapseAll(rounds);
        Assert.All(rounds, r => Assert.False(f.IsOpen(r)));
        Assert.False(f.AllOpen(new int[0]));
    }

    [Fact]
    public void FollowKeepsTheNewestRoundOpenAndClosesTheOneBefore()
    {
        var f = new RoundFold();
        f.Follow(1);
        Assert.True(f.IsOpen(1));
        f.Follow(2);
        Assert.False(f.IsOpen(1));
        Assert.True(f.IsOpen(2));
        f.Toggle(2);                                    // the player closes it: it stays closed this round
        f.Follow(2);
        Assert.False(f.IsOpen(2));
        f.Toggle(2);                                    // reopened by hand: the next round leaves it open
        f.Follow(3);
        Assert.True(f.IsOpen(2));
        Assert.True(f.IsOpen(3));
    }

    [Fact]
    public void ChartPeekOpensAndHighlightsWithoutStaying()
    {
        var f = new RoundFold { Peek = 2 };
        Assert.True(f.IsOpen(2));
        Assert.True(f.IsHighlighted(2));
        f.Peek = int.MinValue;
        Assert.False(f.IsOpen(2));
        f.Open(3); f.Highlight = 3;
        Assert.True(f.IsOpen(3));
        Assert.True(f.IsHighlighted(3));
        f.Clear();
        Assert.False(f.IsOpen(3));
        Assert.False(f.IsHighlighted(3));
    }

    // ----- Items and scrolling -----

    [Fact]
    public void ItemsListSummariesThenOpenLinesThenTheOutcome()
    {
        var fv = Fight();
        var items = FightLog.Items(fv.Rounds, r => r == 1, outcome: true);
        Assert.Equal(new[] { LogItemKind.Summary, LogItemKind.Line, LogItemKind.Line, LogItemKind.Line, LogItemKind.Summary, LogItemKind.Summary, LogItemKind.Outcome },
            items.Select(i => i.Kind).ToArray());
        Assert.Equal(FightLog.SummaryH, items[0].Height);                       // open: its block continues
        Assert.Equal(FightLog.SummaryH + FightLog.BlockGap, items[4].Height);   // closed: the gap to the next block
        Assert.Equal(FightLog.BlockTop, items[1].Lead);
        Assert.Equal(FightLog.LineH + FightLog.BlockBottom + FightLog.BlockGap, items[3].Height);
        Assert.Equal(2, items[3].RowIndex);
    }

    [Fact]
    public void ExpandAllMakesTheLogTallerThanCollapsed()
    {
        var fv = Fight();
        var f = new RoundFold();
        float collapsed = FightLog.Height(FightLog.Items(fv.Rounds, f.IsOpen, true));
        f.ExpandAll(Rounds(fv));
        var open = FightLog.Items(fv.Rounds, f.IsOpen, true);
        Assert.Equal(3 + 6 + 1, open.Count);
        Assert.True(FightLog.Height(open) > collapsed);
    }

    [Fact]
    public void ScrollWindowStopsAtTheBottom()
    {
        var fv = Fight();
        var items = FightLog.Items(fv.Rounds, _ => true, true);   // 10 items
        float all = FightLog.Height(items);
        Assert.Equal(0, FightLog.LastStart(items, all));          // fits: no scrolling
        int last = FightLog.LastStart(items, 100f);
        Assert.True(FightLog.Height(items, last) <= 100f);
        Assert.True(FightLog.Height(items, last - 1) > 100f);
        Assert.Equal(last, FightLog.ClampFirst(items, 99, 100f));
        Assert.Equal(0, FightLog.ClampFirst(items, -3, 100f));
        Assert.Equal(items.Count - last, FightLog.VisibleCount(items, last, 100f));
        Assert.Equal(1, FightLog.VisibleCount(items, 0, 1f));    // always at least one
    }

    [Fact]
    public void RevealScrollsJustEnoughToShowARound()
    {
        var fv = Fight();
        var items = FightLog.Items(fv.Rounds, _ => true, true);
        // Round 3 (index 2) starts at item 6 and ends at item 8.
        int f = FightLog.Reveal(items, 0, 120f, 2);
        Assert.True(f <= 6);
        Assert.True(FightLog.Height(items, f, 8) <= 120f);
        Assert.Equal(0, FightLog.Reveal(items, 5, 120f, 0));    // above the window: scroll up to its summary
        Assert.Equal(0, FightLog.Reveal(items, 0, 1000f, 2));   // already visible: no change
    }

    // ----- Summary groupings, scale, outcome -----

    [Fact]
    public void CardsMergePerPlayerAndSourceBiggestFirst()
    {
        var fv = FightRounds.Build(new List<Hit>
        {
            Dealt(1, 0, "Shiv", "Nob", 4, "shiv.png"), Dealt(1, 1, "Shiv", "Nob", 4), Dealt(1, 0, "Strike", "Nob", 6),
            Dealt(1, 0, "Shiv", "Lagavulin", 4), Taken(1, 1, "Nob", 9),
        }, 2);
        var cards = FightLog.Cards(fv.Rounds[0]);
        Assert.Equal(3, cards.Count);                               // P0 Shiv (two targets merged), P0 Strike, P1 Shiv
        Assert.Equal((0, "Shiv", 8L, 2), (cards[0].Slot, cards[0].Ability, cards[0].Amount, cards[0].Count));
        Assert.Equal("shiv.png", cards[0].Icon);
        Assert.Equal("Strike", cards[1].Ability);
        Assert.Equal(1, cards[2].Slot);
    }

    [Fact]
    public void FoeHitsMergePerTarget()
    {
        var fv = FightRounds.Build(new List<Hit>
        {
            Taken(1, 0, "Nob", 9), Taken(1, 0, "Sentry", 3), Taken(1, 1, "Nob", 5), Dealt(1, 0, "Bash", "Nob", 8),
        }, 2);
        var hits = FightLog.FoeHits(fv.Rounds[0]);
        Assert.Equal(2, hits.Count);
        Assert.Equal((0, 12L, 2), (hits[0].TargetSlot, hits[0].Amount, hits[0].Count));
        Assert.Equal((1, 5L), (hits[1].TargetSlot, hits[1].Amount));
    }

    [Fact]
    public void SplitScaleFitsTheBiggestValueOnEachSide()
    {
        // 150 px left, 260 px right, 30 px number slot, 5 px gaps.
        float px = FightLog.PxPerDamage(150f, 260f, 20, 100, 30f, 5f);
        Assert.Equal(2.2f, px, 3);                 // right side binds: (260 - 40) / 100
        Assert.True(20 * px <= 150f - 40f);
        Assert.Equal(5.5f, FightLog.PxPerDamage(150f, 260f, 20, 0, 30f, 5f), 3);
        Assert.Equal(0f, FightLog.PxPerDamage(150f, 260f, 0, 0, 30f, 5f));
        var (l, r) = FightLog.LineMax(Fight());
        Assert.Equal((14L, 8L), (l, r));
    }

    [Fact]
    public void OutcomeLines()
    {
        Assert.Equal("Gremlin Nob dies · Victory in 6 rounds", FightLog.OutcomeLine(FightOutcome.Victory, "Gremlin Nob", 6, false));
        Assert.Equal("Victory in 1 round", FightLog.OutcomeLine(FightOutcome.Victory, null, 1, false));
        Assert.Equal("Defeat in round 4", FightLog.OutcomeLine(FightOutcome.Defeat, "Nob", 4, false));
        Assert.Equal("Ended after 3 rounds", FightLog.OutcomeLine(FightOutcome.Unknown, "Nob", 3, false));
        Assert.Equal("Round 3 · in progress", FightLog.OutcomeLine(FightOutcome.Unknown, null, 3, true));
        var hits = new List<Hit> { Dealt(1, 0, "Strike", "Louse", 3), Taken(1, 0, "Nob", 2), Dealt(2, 0, "Bash", "Gremlin Nob", 8), Taken(2, 0, "Nob", 1) };
        Assert.Equal("Gremlin Nob", FightLog.LastFoe(hits));
        Assert.Null(FightLog.LastFoe(new List<Hit>()));
    }
}
