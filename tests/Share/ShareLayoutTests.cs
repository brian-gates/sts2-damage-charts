using Xunit;
using STS2_DamageCharts.Share;

public class ShareLayoutTests
{
    // The game's rows at 1920x1080 (game_over_screen.tscn): Continue, then Main Menu at its resting spot.
    private static readonly Box Continue = new(830, 910, 260, 58);
    private static readonly Box MainMenu = new(818, 910, 260, 58);
    private static readonly Box None = default;

    // ----- Share run and Share fight: fixed spots -----

    [Fact]
    public void RunSitsRightOfTheRowAndFightDirectlyUnderIt()
    {
        var (run, fight) = ShareLayout.Pair(MainMenu, 1920, 1080, 1f);
        Assert.Equal(new Box(1102, 909, 220, 60), run);
        Assert.Equal(new Box(1102, 909 + 60 + 12, 220, 60), fight);
    }

    [Fact]
    public void ScalesWithTheUi()
    {
        var row = new Box(1245, 1365, 390, 87);   // Continue at 2880x1620
        var (run, fight) = ShareLayout.Pair(row, 2880, 1620, 1.5f);
        Assert.Equal(1245 + 390 + 36, run.X);
        Assert.Equal(new Box(run.X, run.Bottom + 18, 330, 90), fight);
    }

    [Fact]
    public void SameSpotsOnEveryPage()
    {
        // The row doesn't depend on which buttons are shown, and nothing on the page moves the pair, so page one
        // (Continue), page two (Main Menu, the run summary) and a daily's leaderboard all place it identically.
        var row = ShareLayout.Row(Rests);
        var page = ShareLayout.Pair(row, 1920, 1080, 1f);
        Assert.Equal(new Box(1114, 909, 220, 60), page.Run);
        Assert.False(page.Run.Intersects(MainMenu) || page.Run.Intersects(Continue) || page.Run.Intersects(Rests[3]));
        Assert.False(page.Fight.Intersects(page.Run));
    }

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1080)]
    [InlineData(3840, 2160)]
    public void StaysStackedInsideTheViewportAndOffTheRow(float w, float h)
    {
        float sc = System.Math.Clamp(h / 1080f, 0.75f, 2f);
        var row = ShareLayout.FallbackRow(w, h, sc);
        var (run, fight) = ShareLayout.Pair(row, w, h, sc);
        Assert.False(run.Intersects(row) || fight.Intersects(row));
        Assert.Equal(run.X, fight.X);
        Assert.Equal(run.Bottom + ShareLayout.StackGap * sc, fight.Y, 3);
        Assert.True(run.X >= 0 && run.Y >= 0 && fight.Right <= w && fight.Bottom <= h);
    }

    [Fact]
    public void AShortViewportShiftsThePairUpTogether()
    {
        var row = new Box(520, 600, 260, 58);
        var (run, fight) = ShareLayout.Pair(row, 1300, 700, 1f);
        Assert.Equal(700 - 24, fight.Bottom);
        Assert.Equal(run.Bottom + 12, fight.Y);
        Assert.Equal(row.Right + 24, run.X);
    }

    [Fact]
    public void BadScaleIsTreatedAsOne()
    {
        Assert.Equal(ShareLayout.Pair(MainMenu, 1920, 1080, 1f), ShareLayout.Pair(MainMenu, 1920, 1080, float.NaN));
        Assert.Equal(ShareLayout.Pair(MainMenu, 1920, 1080, 1f), ShareLayout.Pair(MainMenu, 1920, 1080, 0f));
    }

    [Fact]
    public void PanelSitsAboveTheButtonOrAboveTheRow()
    {
        var btn = new Box(1102, 909, 220, 60);
        Assert.Equal(new Box(1102, 909 - 10 - 100, 420, 100), ShareLayout.PlacePanel(btn, MainMenu, 420, 100, 1920, 1080, 1f));
        // Button below the row: above the button would cover the row, so above the row.
        var below = new Box(838, 980, 220, 60);
        var p = ShareLayout.PlacePanel(below, MainMenu, 420, 100, 1920, 1080, 1f);
        Assert.Equal(910 - 10 - 100, p.Y);
        Assert.Equal(0f, ShareLayout.Overlap(p, MainMenu));
    }

    [Fact]
    public void PanelThatCannotAvoidEverythingOverlapsLeast()
    {
        // 1000x300: above runs off the top and below off the bottom; clamped, above covers the least.
        var row = new Box(300, 200, 260, 58);
        var btn = new Box(584, 199, 220, 60);
        var p = ShareLayout.PlacePanel(btn, row, 420, 200, 1000, 300, 1f);
        Assert.Equal(new Box(556, 24, 420, 200), p);
        var below = new Box(556, 76, 420, 200);   // the clamped below spot
        Assert.True(ShareLayout.Overlap(p, row) + ShareLayout.Overlap(p, btn) < ShareLayout.Overlap(below, row) + ShareLayout.Overlap(below, btn));
    }

    [Fact]
    public void BoxesThatOnlyTouchDoNotIntersect()
    {
        Assert.False(new Box(0, 0, 10, 10).Intersects(new Box(10, 0, 10, 10)));
        Assert.True(new Box(0, 0, 10, 10).Intersects(new Box(9, 9, 10, 10)));
        Assert.False(new Box(0, 0, 10, 10).Intersects(None));
        Assert.Equal(Continue, None.Union(Continue));
        Assert.Equal(new Box(818, 910, 272, 58), MainMenu.Union(Continue));
        Assert.True(new Box(float.NaN, 0, 10, 10).IsEmpty);
    }

    [Fact]
    public void GlowPulsesThenStops()
    {
        Assert.True(ShareLayout.Glow(0) > 0.3f);
        Assert.True(ShareLayout.Glow(500) > 0.9f);            // the first peak
        Assert.Equal(0f, ShareLayout.Glow(3000));
        Assert.Equal(0f, ShareLayout.Glow(60_000));
        Assert.Equal(0f, ShareLayout.Glow(-1));
        Assert.Equal(0f, ShareLayout.Glow(double.NaN));
        Assert.True(ShareLayout.Glow(2999) < 0.01f);          // fades to nothing, no pop at the end
        for (double t = 0; t < 3000; t += 7)
        {
            float g = ShareLayout.Glow(t);
            Assert.InRange(g, 0f, 1f);
        }
    }

    [Fact]
    public void IconAndLabelAreCentredAsAPair()
    {
        // 220x60 button, 18 px glyph, 9 px gap, 100 px of text: the pair is 127 wide.
        var (x, y, shift) = ShareLayout.IconRow(220, 60, 18, 9, 100);
        Assert.Equal(46.5f, x);
        Assert.Equal(21f, y);
        Assert.Equal(13.5f, shift);
        // The text's centre (label centred in the button, then shifted) sits right after the glyph and gap.
        float textLeft = 220 / 2f + shift - 100 / 2f;
        Assert.Equal(x + 18 + 9, textLeft);
        Assert.Equal(220 - (textLeft + 100), x);   // equal margins either side
        Assert.Equal((0f, 0f, 0f), ShareLayout.IconRow(220, 60, 0, 9, 100));
        Assert.Equal((0f, 0f, 0f), ShareLayout.IconRow(220, 60, float.NaN, 9, 100));
    }

    [Fact]
    public void IconIsAboutTheCapHeightAndScales()
    {
        Assert.Equal(18.2f, ShareLayout.IconSize(26), 3);
        Assert.Equal(2 * ShareLayout.IconSize(26), ShareLayout.IconSize(52), 3);
        Assert.Equal(0f, ShareLayout.IconSize(0));
        Assert.Equal(0f, ShareLayout.IconSize(float.PositiveInfinity));
    }

    [Fact]
    public void GlyphHasOneNodeLeftAndTwoRightInsideItsSquare()
    {
        var g = ShareLayout.ShareGlyph(20);
        Assert.True(g.LX < g.TX && g.TX == g.BX);           // left node, two on the right
        Assert.True(g.TY < g.LY && g.LY < g.BY);            // top, middle, bottom
        Assert.Equal(10f, g.LY);
        Assert.Equal(g.LY - g.TY, g.BY - g.LY, 3);           // symmetric about the middle
        foreach (var (cx, cy) in new[] { (g.LX, g.LY), (g.TX, g.TY), (g.BX, g.BY) })
        {
            Assert.InRange(cx - g.Radius, -0.001f, 20.001f);
            Assert.InRange(cx + g.Radius, -0.001f, 20.001f);
            Assert.InRange(cy - g.Radius, -0.001f, 20.001f);
            Assert.InRange(cy + g.Radius, -0.001f, 20.001f);
        }
        Assert.True(g.Line >= 1f && g.Line < 2 * g.Radius);
        Assert.Equal(default, ShareLayout.ShareGlyph(0));
        Assert.Equal(2 * g.Radius, ShareLayout.ShareGlyph(40).Radius, 3);
    }

    // The resting rects at 1920x1080: Continue, Leaderboard (same spot), Main Menu, View Run.
    private static readonly Box[] Rests = { Continue, Continue, MainMenu, new Box(702, 910, 260, 58) };

    [Fact]
    public void RowIsTheUnionOfEveryButtonAtRest()
    {
        Assert.Equal(new Box(702, 910, 388, 58), ShareLayout.Row(Rests));
        Assert.Equal(Continue, ShareLayout.Row(new[] { None, Continue, None }));
        Assert.True(ShareLayout.Row(new Box[0]).IsEmpty);
    }

    [Fact]
    public void RowFreezesOnceRectsAreRealAndTheScreenHoldsStill()
    {
        var f = new RowFreeze();
        Assert.False(f.Step(true, 0, 0, 1, 1, 0));
        Assert.False(f.Step(true, 0, 0, 1, 1, 16));
        Assert.True(f.Step(true, 0, 0, 1, 1, 33));     // three frames the same
        Assert.True(f.Frozen);
        // Frozen for the rest of the screen: later changes (a page change, a button hiding) don't unfreeze it.
        Assert.True(f.Step(false, 50, 50, 2, 2, 5000));
    }

    [Fact]
    public void RowWaitsWhileTheScreenAnimatesIn()
    {
        var f = new RowFreeze();
        for (int i = 0; i < 20; i++)   // an open tween: scale grows each frame
            Assert.False(f.Step(true, 0, 0, 0.8f + i * 0.01f, 0.8f + i * 0.01f, i * 16));
        Assert.False(f.Step(true, 0, 0, 1, 1, 400));
        Assert.False(f.Step(true, 0, 0, 1, 1, 416));
        Assert.True(f.Step(true, 0, 0, 1, 1, 432));
    }

    [Fact]
    public void RowWaitsForRealRestRectsThenGivesUpAfterTwoSeconds()
    {
        var f = new RowFreeze();
        for (double t = 0; t < RowFreeze.MaxWaitMs; t += 16)
            Assert.False(f.Step(false, 0, 0, 1, 1, t));   // a button still without a resting rect
        Assert.True(f.Step(false, 0, 0, 1, 1, RowFreeze.MaxWaitMs));
        Assert.True(new RowFreeze().Step(false, 0, 0, 1, 1, double.NaN));   // a bad clock never waits forever
    }

    // ----- Share fight under the end-of-combat summary -----

    [Fact]
    public void NearSitsBelowTheAnchorLeftAligned()
    {
        var summary = new Box(28, 262, 527, 566);
        Assert.Equal(new Box(28, 838, 165, 45), ShareLayout.PlaceNear(summary, summary, 165, 45, 1920, 1080, 1f));
    }

    [Fact]
    public void NearAvoidsTheAnchorAndWhatItMustNotCover()
    {
        // A short screen: below the summary doesn't fit, so beside it, bottom-aligned.
        var summary = new Box(28, 100, 527, 566);
        var b = ShareLayout.PlaceNear(summary, summary, 165, 45, 1280, 700, 1f);
        Assert.Equal(new Box(28 + 527 + 10, 100 + 566 - 45, 165, 45), b);
        // A message by that button: never over the summary or the button.
        var avoid = summary.Union(b);
        var m = ShareLayout.PlaceNear(b, avoid, 420, 80, 1280, 700, 1f);
        Assert.Equal(0f, ShareLayout.Overlap(m, avoid));
    }
}
