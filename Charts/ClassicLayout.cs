using System;
using System.Collections.Generic;
using STS2_DamageCharts.Tracking;

namespace STS2_DamageCharts.Charts;

// Pure (unit-tested) layout math left from the classic full view (layout E, classic_detail): the frame that fits it to
// the window, the sidebar's source plan, and the compact amounts. The round cards it used to draw are gone: every
// combat log is the shared collapsible log (CombatLogView, rule L1).
internal readonly record struct FullFrame(float U, float Pad, float SideW, float Gap, float LogX, float LogW, float BarW);

internal static class ClassicLayout
{
    // Mockup widths (px at 1280x720) and the minimums they give way to, in this order, when the viewport is narrow
    // (16:10, 4:3, high ui_scale): the bar track, then the sidebar, then padding and gap; past that, the scale
    // unit itself shrinks so the text column keeps TextMin.
    public const float PadMax = 40f, PadMin = 20f, GapMax = 32f, GapMin = 16f, SideMax = 330f, SideMin = 230f;
    public const float BarMax = 240f, BarMin = 80f, AmountCol = 90f, IconCol = 30f, ColGap = 14f, TextMin = 200f;
    public const float CardPadX = 18f;
    // A card row without its text and bar: the card's side padding, icon column, three column gaps, amount column.
    public const float RowFixed = 2f * CardPadX + IconCol + 3f * ColGap + AmountCol;

    public static FullFrame Frame(float width, float u)
    {
        width = Math.Max(1f, width);
        float minPerU = 2f * PadMin + SideMin + GapMin + RowFixed + BarMin + TextMin;
        u = Math.Max(0.01f, Math.Min(u, width / minPerU));
        // Start at the minimums and hand the slack back in reverse order: padding and gap, sidebar, bar track;
        // whatever is left widens the text column.
        float slack = width / u - minPerU;
        float Give(float range) { float g = Math.Clamp(slack, 0f, range); slack -= g; return g; }
        float spacing = 2f * (PadMax - PadMin) + (GapMax - GapMin);
        float t = Give(spacing) / spacing;
        float pad = PadMin + t * (PadMax - PadMin), gap = GapMin + t * (GapMax - GapMin);
        float side = SideMin + Give(SideMax - SideMin);
        float bar = BarMin + Give(BarMax - BarMin);
        float logX = (pad + side + gap) * u;
        float logW = width - logX - pad * u;
        return new FullFrame(u, pad * u, side * u, gap * u, logX, logW, bar * u);
    }

    // An amount in at most four characters, for the round header's totals: as is under 1,000, then one decimal
    // ("1.1k", "9.9k"), then whole thousands ("12k", "999k"), then millions the same way ("1.2M"). Same rule as
    // Spire UI's compactAmount, so the game and Spire Sync print the same.
    public static string CompactAmount(long n)
    {
        long a = Math.Abs(n);
        string sign = n < 0 ? "-" : "";
        string Unit(double x, string suffix)
        {
            double tenths = Math.Round(x * 10, MidpointRounding.AwayFromZero) / 10;
            return tenths < 10
                ? sign + tenths.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + suffix
                : sign + Math.Round(x, MidpointRounding.AwayFromZero).ToString(System.Globalization.CultureInfo.InvariantCulture) + suffix;
        }
        if (a < 1000) return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (a < 999_500) return Unit(a / 1000.0, "k");
        return Unit(a / 1_000_000.0, "M");
    }

    // The sidebar's top sources in `avail` px. Every source shows when they fit at a pitch of at least minPitch
    // (rows spread up to maxPitch). Otherwise rows are minPitch apart and the last slot becomes a "+ N more" row
    // (More = the sources not shown, dealt and taken combined); with room for fewer than two slots nothing is
    // shown (D = T = 0, More = all), and the caller leaves out the heading too. Pitch includes the gap after a
    // row; the last row needs only rowH of it.
    public static (int Dealt, int Taken, int More, float Pitch) SidebarPlan(float avail, int dealtCount, int takenCount,
        float rowH, float maxPitch, float minPitch)
    {
        dealtCount = Math.Max(0, dealtCount); takenCount = Math.Max(0, takenCount);
        int n = dealtCount + takenCount;
        if (n == 0) return (0, 0, 0, maxPitch);
        if (avail < rowH) return (0, 0, n, minPitch);
        float room = avail - rowH;                       // the first row; every further row costs a pitch
        if (room + 1e-3f >= (n - 1) * minPitch)
        {
            float pitch = n > 1 ? Math.Min(maxPitch, room / (n - 1)) : maxPitch;
            return (dealtCount, takenCount, 0, pitch);
        }
        int slots = 1 + (int)Math.Floor(room / minPitch + 1e-4f);
        if (slots < 2) return (0, 0, n, minPitch);
        var (d, t) = SplitSources(slots - 1, dealtCount, takenCount);
        return (d, t, n - d - t, minPitch);
    }

    // The sidebar's top source rows: `slots` rows shared by the dealt and taken lists, half each, a side's unused
    // half going to the other.
    public static (int Dealt, int Taken) SplitSources(int slots, int dealtCount, int takenCount)
    {
        slots = Math.Max(0, slots);
        int d = Math.Min(Math.Max(0, dealtCount), (slots + 1) / 2);
        int t = Math.Min(Math.Max(0, takenCount), slots - d);
        d = Math.Min(Math.Max(0, dealtCount), slots - t);
        return (d, t);
    }
}
