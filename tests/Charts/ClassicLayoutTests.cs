using System.Collections.Generic;
using System.Linq;
using Xunit;
using STS2_DamageCharts.Charts;
using STS2_DamageCharts.Tracking;

public class ClassicLayoutTests
{
    private static float U(float vh, float uiScale) => 1.5f * System.Math.Clamp(vh / 1080f, 0.75f, 2.0f) * uiScale;

    public static IEnumerable<object[]> Viewports()
    {
        foreach (var (w, h) in new[] { (1280f, 720f), (1440f, 900f), (1024f, 768f), (1920f, 1080f), (1920f, 1200f),
                                       (1920f, 1440f), (2560f, 1440f), (3440f, 1440f) })
            foreach (var ui in new[] { 1.0f, 1.25f, 1.5f })
                yield return new object[] { w, h, ui };
    }


    [Theory]
    [MemberData(nameof(Viewports))]
    public void FullFrameNeverOverlapsAndKeepsTheTextColumn(float vw, float vh, float ui)
    {
        float u0 = U(vh, ui);
        var f = ClassicLayout.Frame(vw, u0);
        float u = f.U;
        Assert.True(u <= u0 + 1e-3f);
        // Left to right: pad | sidebar | gap | log | pad, exactly filling the width.
        Assert.Equal(f.Pad + f.SideW + f.Gap, f.LogX, 2);
        Assert.Equal(vw, f.LogX + f.LogW + f.Pad, 1);
        Assert.True(f.SideW >= ClassicLayout.SideMin * u - 0.01f && f.SideW <= ClassicLayout.SideMax * u + 0.01f);
        Assert.True(f.Pad >= ClassicLayout.PadMin * u - 0.01f);
        Assert.True(f.LogW >= (ClassicLayout.RowFixed + ClassicLayout.TextMin + ClassicLayout.BarMin) * u - 0.5f);
    }

    [Fact]
    public void FullFrameIsTheMockupAt1080p()
    {
        var f = ClassicLayout.Frame(1920f, 1.5f);
        Assert.Equal(1.5f, f.U);
        Assert.Equal(60f, f.Pad, 3);
        Assert.Equal(495f, f.SideW, 3);
        Assert.Equal(48f, f.Gap, 3);
        Assert.Equal(360f, f.BarW, 3);
    }

    [Fact]
    public void NarrowViewportsShrinkBarThenSidebarThenScale()
    {
        // 1920x1440 (4:3) at ui_scale 1.5: the review's collapsing case.
        float u0 = U(1440f, 1.5f);                        // 3.0
        var f = ClassicLayout.Frame(1920f, u0);
        Assert.True(f.U < u0);                            // even the minimums don't fit at the requested scale
        Assert.Equal(ClassicLayout.BarMin * f.U, f.BarW, 2);
        Assert.Equal(ClassicLayout.SideMin * f.U, f.SideW, 2);
        // Narrower than 1080p's 16:9: the text's extra room goes first (1920 leaves it 300 px over its minimum),
        // then the bar track; the sidebar and scale stay.
        var g = ClassicLayout.Frame(1920f - 300f - 60f, 1.5f);
        Assert.Equal(1.5f, g.U);
        Assert.Equal(495f, g.SideW, 3);
        Assert.Equal(300f, g.BarW, 2);
    }

    [Fact]
    public void CompactAmount_MatchesSpireUi()
    {
        long[] ns = { 0, 7, 999, 1000, 1049, 1050, 1149, 9949, 9950, 12_345, 999_499, 999_500, 1_250_000, 12_600_000, -1500 };
        Assert.Equal(new[] { "0", "7", "999", "1k", "1k", "1.1k", "1.1k", "9.9k", "10k", "12k", "999k", "1M", "1.3M", "13M", "-1.5k" },
            ns.Select(ClassicLayout.CompactAmount).ToArray());
    }

    [Theory]
    [InlineData(8, 2, 3, 2, 3)]   // both fit
    [InlineData(6, 10, 10, 3, 3)] // half each
    [InlineData(7, 10, 10, 4, 3)] // the odd slot goes to dealt
    [InlineData(6, 1, 10, 1, 5)]  // dealt's unused half goes to taken
    [InlineData(6, 10, 0, 6, 0)]  // and taken's to dealt
    [InlineData(0, 4, 4, 0, 0)]
    public void SidebarSourcesShareTheSlots(int slots, int dealt, int taken, int expD, int expT)
    {
        Assert.Equal((expD, expT), ClassicLayout.SplitSources(slots, dealt, taken));
    }
}

public class SidebarPlanTests
{
    // Mockup px: a row is 29 tall, rows 44 apart at most, 33 at least.
    private static (int D, int T, int More, float Pitch) S(float avail, int d, int t) => ClassicLayout.SidebarPlan(avail, d, t, 29f, 44f, 33f);

    [Fact]
    public void EverySourceShowsWhenItFitsAtTheMinimumPitch()
    {
        // The real-game case: 2 dealt + 3 taken in 170 px (29 + 4 x 35.25): all five, spread to fill.
        var p = S(170f, 2, 3);
        Assert.Equal((2, 3, 0), (p.D, p.T, p.More));
        Assert.Equal(35.25f, p.Pitch, 3);
    }

    [Fact]
    public void RowsSpreadNoFurtherThanTheMaximumPitch()
    {
        var p = S(1000f, 2, 3);
        Assert.Equal((2, 3, 0, 44f), (p.D, p.T, p.More, p.Pitch));
    }

    [Fact]
    public void WhenOutOfRoomTheLastSlotSaysHowManyMore()
    {
        // 29 + 3 x 33 = 128: four slots of five sources: three rows and "+ 2 more".
        var p = S(130f, 2, 3);
        Assert.Equal(33f, p.Pitch);
        Assert.Equal(3, p.D + p.T);
        Assert.Equal(2, p.More);
        Assert.Equal((2, 1), (p.D, p.T));          // dealt keeps its half (rounded up), taken the rest
        // A lone side takes every shown slot.
        var lone = S(130f, 0, 9);
        Assert.Equal((0, 3, 6), (lone.D, lone.T, lone.More));
    }

    [Fact]
    public void FewerThanTwoSlotsShowNothing()
    {
        // One slot can't hold a row and its "+ N more": nothing (and no heading) rather than a bare count.
        var one = S(40f, 2, 3);
        Assert.Equal((0, 0, 5), (one.D, one.T, one.More));
        var none = S(20f, 2, 3);
        Assert.Equal((0, 0, 5), (none.D, none.T, none.More));
        var single = S(29f, 1, 0);                 // one source in one slot fits outright
        Assert.Equal((1, 0, 0), (single.D, single.T, single.More));
        var empty = S(500f, 0, 0);
        Assert.Equal((0, 0, 0), (empty.D, empty.T, empty.More));
    }
}
