using System;
using STS2_DamageCharts.Share;
using STS2_DamageCharts.Tracking;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Charts;

// Pure (unit-tested) geometry of the full-screen takeover's screens: the back button every takeover has, the fight
// screen (S2 in combat, S4 from the recap) and the run recap (S5). Viewport px; the screens' own sizes are mockup px
// (1440x810) times k, spacing from Design.Space. DamageDetailView.Screens draws from these plans, and LayoutRulesTests
// checks them at 1280x720, 1920x1080 and 3840x2160 (no overlaps, everything inside the window).

internal readonly record struct FightScreenPlan(
    float K, Box Back, Box Prev, Box Next, Box Title, Box Subtitle,
    Box Totals, float TotalsRowsY, float TotalsPitch, Box Chart, bool ChartLegend,
    Box LogHeader, Box Log);

internal readonly record struct RecapPlan(float K, Box Title, Box Subtitle, Box[] Cards, Box Chart);

// The recap's act chart (S5): "Act N · damage per floor" with "floor 4 of 17" on the right, one slot per floor of the
// act (all the same width, whatever the number of fights), the centre line across them, a floor number (or the
// boss / elite marker) under each slot, and a footnote. Ghost is each slot's dashed placeholder, on the line.
internal readonly record struct ActChartPlan(
    float K, Box Title, Box Caption, Box Plot, float LineY, double PxPerDamage, Box[] Slots, Box[] Ghosts, Box[] Labels,
    int LabelEvery, Box Note);

internal static class ScreenLayout
{
    // The screens' scale: mockup px (1440x810) to the window, times ui_scale.
    public static float K(float vpW, float vpH, float uiScale) =>
        Math.Min(vpW / 1440f, vpH / 810f) * Math.Clamp(uiScale > 0f ? uiScale : 1f, 0.5f, 4f);

    // Content starts below the game's top bar (about 9% of the height).
    public static float Top(float vpH) => Math.Max(48f, vpH * 0.09f);

    // The takeover's back button, bottom left (the classic frame's padding and scale), and how far from the bottom the
    // sidebar must stop to stay clear of it.
    public static (Box Rect, float Reserve) BackButton(float vpW, float vpH, float uiScale)
    {
        float game = Math.Clamp(vpH > 0f ? vpH / 1080f : 1f, 0.75f, 2f);
        var f = ClassicLayout.Frame(vpW, 1.5f * game * Math.Clamp(uiScale > 0f ? uiScale : 1f, 0.5f, 4f));
        float fs = f.U / 1.5f;
        float bw = 120f * fs, bh = 84f * fs;
        return (new Box(f.Pad, vpH - bh - f.Pad * 0.5f, bw, bh), bh + f.Pad);
    }

    public const float SideW = 280f, ButtonH = Design.Icon.Large + Design.Space.M, BackW = 120f, FightBtnW = 104f;
    public static float Margin => 2f * Design.Space.L;
    public static float LineH(int size) => size * 1.4f;

    // The fight screen: header (back to the recap, title and subtitle, previous / next fight), the sidebar (the fight's
    // per-player totals, then the per-round chart when it fits above the back button), and the combat log right of it.
    public static FightScreenPlan Fight(float vpW, float vpH, float uiScale, int players, bool live, bool prev, bool next)
    {
        float k = K(vpW, vpH, uiScale), top = Top(vpH);
        players = Math.Max(1, players);
        float m = Margin * k, x0 = m, right = vpW - m;
        float hy = top + Design.Space.M * k, bh = ButtonH * k;

        float tx = x0;
        var back = default(Box);
        Box prevB = default, nextB = default;
        float btnRight = right;
        if (!live)
        {
            back = new Box(x0, hy, BackW * k, bh);
            tx = back.Right + Design.Space.M * k;
            float bw = FightBtnW * k;
            if (next) { nextB = new Box(right - bw, hy, bw, bh); btnRight = nextB.X - Design.Space.S * k; }
            if (prev) { prevB = new Box(btnRight - bw, hy, bw, bh); btnRight = prevB.X - Design.Space.S * k; }
            if (prev || next) btnRight -= Design.Space.S * k;
        }
        float titleW = Math.Max(0f, btnRight - tx);
        var title = new Box(tx, hy, titleW, LineH(Design.Type.Title) * k);
        var sub = new Box(tx, title.Bottom + Design.Space.XS * k, titleW, LineH(Design.Type.Body) * k);

        float bodyY = Math.Max(hy + bh, sub.Bottom) + Design.Space.M * k;
        float bodyBottom = vpH - Design.Space.L * k;
        float sideW = SideW * k;
        float sideBottom = vpH - BackButton(vpW, vpH, uiScale).Reserve;

        // Totals: heading, the TAKEN / DEALT captions, then a row per player (name over a split bar).
        float pitch = ButtonH;   // a name line and its bar
        float rowsY = Design.Space.M + LineH(Design.Type.Heading) + Design.Space.XS + LineH(Design.Type.Small) + Design.Space.XS;
        float totalsH = rowsY + players * pitch + Design.Space.XS;
        var totals = new Box(x0, bodyY, sideW, totalsH * k);

        bool legend = players > 1;
        float chartH = (legend ? 200f : 170f) * k;
        float chartY = totals.Bottom + Design.Space.M * k;
        var chart = chartY + chartH <= sideBottom ? new Box(x0, chartY, sideW, chartH) : default;

        float logX = x0 + sideW + Design.Space.L * k;
        var header = new Box(logX, bodyY, right - logX, ButtonH * k * 0.7f);
        float listTop = bodyY + ButtonH * k;
        var log = new Box(logX, listTop, right - logX, Math.Max(FightLog.SummaryH * k, bodyBottom - listTop));
        return new FightScreenPlan(k, back, prevB, nextB, title, sub, totals, bodyY + rowsY * k, pitch * k, chart, legend, header, log);
    }

    // The recap's scale: the screens' K, shrunk so the title row, the cards at their smallest (RecapRows.FitCards'
    // height with no room to spare, layout px) and the chart at its minimum fit the window's height (G3).
    public const float RecapHead = Design.Space.M + 52f, RecapChartMin = 168f, RecapChartMax = 260f;
    public static float RecapK(float vpW, float vpH, float uiScale, float cardsMinH)
    {
        float need = RecapHead + cardsMinH + Design.Space.L + RecapChartMin + Design.Space.L;
        return Math.Min(K(vpW, vpH, uiScale), Math.Max(0.1f, (vpH - Top(vpH)) / need));
    }

    // The run recap at scale k (RecapK): the title row, the player cards (RecapRows.FitCards' height, side by side,
    // centred, at most a width per card), and the act chart under them, right of the back button.
    public static RecapPlan Recap(float vpW, float vpH, float uiScale, int players, float cardsH, float k)
    {
        float top = Top(vpH);
        players = Math.Clamp(players, 1, 8);
        float m = Margin * k, right = vpW - m;
        float hy = top + Design.Space.M * k;
        var title = new Box(m, hy, 170f * k - Design.Space.M * k, LineH(Design.Type.Title) * k);
        var sub = new Box(m + 170f * k, hy, right - m - 170f * k, LineH(Design.Type.Body) * k);

        float cardsY = top + RecapHead * k;
        float gap = Design.Space.L * k;
        float maxCardW = (players == 1 ? 720f : players == 2 ? 620f : 560f) * k;
        float cardW = Math.Min((right - m - gap * (players - 1)) / players, maxCardW);
        float groupW = cardW * players + gap * (players - 1);
        float cx0 = m + (right - m - groupW) * 0.5f;
        var cards = new Box[players];
        for (int s = 0; s < players; s++) cards[s] = new Box(cx0 + s * (cardW + gap), cardsY, cardW, cardsH);

        float chartY = cardsY + cardsH + gap;
        float chartH = Math.Clamp(vpH - Design.Space.L * k - chartY, RecapChartMin * k, RecapChartMax * k);
        var back = BackButton(vpW, vpH, uiScale).Rect;
        float chartX = Math.Max(m, back.Right) + gap;   // clear of the back button, whatever its own scale
        var chart = new Box(chartX, chartY, right - chartX, chartH);
        return new RecapPlan(k, title, sub, cards, chart);
    }

    // The recap with no fight yet (C pressed before the run's first fight, or a run the mod has no record of): the
    // title row, one panel holding a short line in place of the player cards, and the act chart (every floor dashed or
    // "no data") under it. Message is the line's box inside the panel (Cards[0]).
    public const string EmptyRecapLine = "No fights recorded yet this session";
    public static float RecapEmptyH => 2f * Design.Space.PanelPad + LineH(Design.Type.Body) * 2f;
    public static (RecapPlan Plan, Box Message) RecapEmpty(float vpW, float vpH, float uiScale)
    {
        float k = RecapK(vpW, vpH, uiScale, RecapEmptyH);
        var plan = Recap(vpW, vpH, uiScale, 1, RecapEmptyH * k, k);
        var panel = plan.Cards[0];
        float pad = Design.Space.PanelPad * k, lh = LineH(Design.Type.Body) * k;
        var msg = new Box(panel.X + pad, panel.Y + (panel.H - lh) * 0.5f, Math.Max(0f, panel.W - 2f * pad), lh);
        return (plan, msg);
    }

    public const float ActSlotGap = 2f;           // layout px between floor slots
    public const float GhostShare = 0.6f;         // a dashed slot's width, as a share of the slot (the mockup's 60%)
    public const float NoFightLine = 0.7f;        // with no fight yet, the centre line sits this far down the plot

    // The act chart inside the recap's chart panel at scale k, for `floors` floors and the act's biggest dealt / taken
    // fight (one damage per pixel on both sides, RecapRows.Split).
    public static ActChartPlan ActChart(Box chart, float k, int floors, long maxDealt, long maxTaken)
    {
        floors = Math.Max(1, floors);
        float pad = Design.Space.L * k, ix = chart.X + pad, iw = Math.Max(0f, chart.W - 2f * pad);
        float y = chart.Y + Design.Space.M * k * 0.8f;
        float headH = LineH(Design.Type.Heading) * k, smallH = LineH(Design.Type.Small) * k;
        float capW = Math.Min(iw * 0.4f, 16f * Design.Type.Small * 0.6f * k);   // "floor 17 of 17"
        var title = new Box(ix, y, Math.Max(0f, iw - capW - Design.Space.M * k), headH);
        var caption = new Box(ix + iw - capW, y + (headH - smallH) * 0.5f, capW, smallH);

        float plotY = title.Bottom + Design.Space.S * k;
        float noteY = chart.Bottom - Design.Space.S * k - smallH;
        float labelH = smallH;
        float plotH = Math.Max(0f, noteY - Design.Space.XS * k - labelH - Design.Space.XS * k - plotY);
        var plot = new Box(ix, plotY, iw, plotH);
        var split = RecapRows.Split(maxDealt, maxTaken, plotH);
        float lineY = maxDealt + maxTaken > 0 ? plotY + split.DealtH : plotY + plotH * NoFightLine;

        float gap = ActSlotGap * k;
        float slotW = Math.Max(0f, (iw - gap * (floors - 1)) / floors);
        var slots = new Box[floors];
        var ghosts = new Box[floors];
        var labels = new Box[floors];
        float ghostH = Math.Min(Design.Space.S * k + Design.Space.XS * k * 0.5f, Math.Max(0f, lineY - plotY));
        for (int i = 0; i < floors; i++)
        {
            float x = ix + i * (slotW + gap);
            slots[i] = new Box(x, plotY, slotW, plotH);
            float gw = slotW * GhostShare;
            ghosts[i] = new Box(x + (slotW - gw) * 0.5f, lineY - ghostH, gw, ghostH);
            labels[i] = new Box(x, plotY + plotH + Design.Space.XS * k, slotW, labelH);
        }
        // Two-digit floor numbers need room; when slots are narrower, every other floor is labelled.
        float need = 2f * Design.Type.Small * 0.6f * k;
        int every = slotW >= need ? 1 : (int)Math.Ceiling(need / Math.Max(0.01f, slotW + gap));
        var note = new Box(ix, noteY, iw, smallH);
        return new ActChartPlan(k, title, caption, plot, lineY, split.PxPerDamage, slots, ghosts, labels, Math.Max(1, every), note);
    }

    // The height the recap's cards may take at scale k (RecapRows.FitCards' `available`, layout px).
    public static float RecapCardsRoom(float vpH, float k)
    {
        float cardsY = Top(vpH) + RecapHead * k;
        return (vpH - Design.Space.L * k - RecapChartMin * k - Design.Space.L * k - cardsY) / k;
    }
}
