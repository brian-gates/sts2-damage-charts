using System;
using STS2_DamageCharts.Forecast;
using STS2_DamageCharts.Share;
using STS2_DamageCharts.Tracking;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Charts;

// Pure (unit-tested) layout of the end-of-combat summary (surface S3): a panel right of the rewards list (the left
// edge holds the player frames in multiplayer) with the title
// and close button, the local player's Dealt and Taken source columns, the potions row, then the shared combat log
// (CombatLogView) filling the rest. Share fight is an icon-only gold square in the title row, left of the close
// button (the Share box), drawn by ShareButton over the panel. Panel boxes are viewport px; everything inside is panel-local px (the view's container).

// One source column (rule B4): icon, name (ellipsized), the number right-aligned just left of the bar, and the bars
// all starting at one x.
internal readonly record struct SourceColumn(float X, float W, float IconX, float NameX, float NameW, float NumberX, float NumberW,
                                             float BarX, float BarW);

internal readonly record struct SummaryPlan(
    float Scale, Box Panel, Box Frame,
    Box Title, Box Close, Box Share,
    float HeadY, float RowsTop, float RowH, SourceColumn Dealt, SourceColumn Taken,
    int DealtShown, bool DealtMore, int TakenShown, bool TakenMore,
    Box Potions, float LogHeadY, Box Log);

internal static class SummaryLayout
{
    // The panel at scale 1 (1080p, ui_scale 1), its frame's distance from the right edge, and the native frame's growth
    // around it (the hover-tip art's margins: the view draws the frame at -12, -8, +47, +26).
    public const float W = 480f, H = 540f, Edge = 28f, MinTop = 10f;
    public const float FrameL = 12f, FrameT = 8f, FrameR = 35f, FrameB = 18f;
    public const int MaxRows = 10;

    // The band of the window's height the panel stays inside: under the game's top bar, and above the
    // rewards screen's Proceed / Skip arrow, which sits at the right edge from about 70% of the height down.
    public const float TopBar = 0.09f, ProceedTop = 0.69f;

    // The rewards list's right edge (its banner included) as a fraction of the window's width: the panel stays right of it.
    public const float RewardsRight = 0.64f;

    // The frame's distance from the right edge: 28 px, or the Share buttons' viewport margin when that is wider (at 4K).
    public static float RightInset(float game) => Math.Max(Edge, ShareLayout.Margin * game);

    // The panel's left edge for a panel w px wide.
    public static float PanelX(float vpW, float w, float game) => vpW - RightInset(game) - FrameR - w;

    // Under the game's top bar and under its build watermark (version, seed, MODDED, HASH), which the game draws in the
    // top-right corner the panel now shares; the band's top is the reserved corner's bottom (ForecastLayout.Watermark).
    public static float BandTop(float vpH) => Math.Max(MinTop, Math.Max(vpH * TopBar, ForecastLayout.Watermark(0f, vpH).Bottom));
    public static float BandBottom(float vpH) => vpH * ProceedTop;

    public static float LineH(int size) => size * 1.4f;     // a label's line box per px of type size (layout px)
    public static float RowH => Design.Icon.Small + Design.Space.XS;
    public static float LogHeadH => Design.Icon.Large + Design.Space.XS;   // the log header (its toggle button) to the first item
    public static float LogMinH => FightLog.SummaryH + 3f * FightLog.LineH + FightLog.BlockTop + FightLog.BlockBottom;

    // The shortest the panel gets (layout px) before its text shrinks instead: the title, the headings, three source
    // rows, the potions row, the log header and the log's minimum.
    public static float MinH => Design.Space.PanelPad + LineH(Design.Type.Title) + Design.Space.M + LineH(Design.Type.Heading)
        + Design.Space.XS + 3f * RowH + Design.Space.S + RowH + Design.Space.M + Design.Space.XS + LogHeadH + LogMinH
        + Design.Space.PanelPad;

    // The window px the panel may take in height: the band less its frame (Share fight is inside the panel now).
    public static float RoomH(float vpH, float game) => BandBottom(vpH) - BandTop(vpH) - FrameT - FrameB;

    // The surface scale: the game's resolution scale (as the Share button's) times ui_scale, shrunk so the panel and
    // its frame fit the window. Short of height, the panel first gets shorter (down to MinH: a shorter log), and only
    // then smaller.
    public static float Scale(float vpW, float vpH, float uiScale)
    {
        float game = Math.Clamp(vpH > 0f ? vpH / 1080f : 1f, 0.75f, 2f);
        float s = game * Math.Clamp(uiScale > 0f ? uiScale : 1f, 0.5f, 4f);
        float byH = RoomH(vpH, game) / MinH;
        float byW = (vpW * (1f - RewardsRight) - RightInset(game) - FrameR - FrameL) / W;
        return Math.Max(0.1f, Math.Min(s, Math.Min(byH, byW)));
    }

    // Share fight's square is never smaller than this many px at 1080p (times the game's resolution scale): a click
    // target even at a low ui_scale.
    public const float MinShare = 24f;

    // `share`: Share fight shows in the title row (its square left of the close button); without it the title gets
    // the full width and the Share box is empty.
    public static SummaryPlan Plan(float vpW, float vpH, float uiScale, int dealtCount, int takenCount, bool potions, bool share = true)
    {
        float s = Scale(vpW, vpH, uiScale);
        float game = Math.Clamp(vpH > 0f ? vpH / 1080f : 1f, 0.75f, 2f);
        // The panel's height in layout px: H, or what the band has room for at this scale.
        float H = Math.Max(MinH, Math.Min(SummaryLayout.H, RoomH(vpH, game) / s));
        float w = W * s, h = H * s;
        // Centred in the band.
        float top = BandTop(vpH);
        float y = top + FrameT + Math.Max(0f, (RoomH(vpH, game) - h) * 0.5f);
        var panel = new Box(PanelX(vpW, w, game), y, w, h);
        var frame = new Box(panel.X - FrameL, panel.Y - FrameT, w + FrameL + FrameR, h + FrameT + FrameB);

        float pad = Design.Space.PanelPad, close = Design.Icon.Large;
        var closeBox = new Box((W - pad - close) * s, (pad - Design.Space.XS) * s, close * s, close * s);
        // Share fight: an icon-only gold square the close button's size (at least MinShare), just left of it, centred
        // on its row (kept inside the panel's top when MinShare makes it the taller).
        float side = Math.Max(close * s, MinShare * game);
        var shareBox = share
            ? new Box(closeBox.X - Design.Space.S * s - side, Math.Max(0f, closeBox.CenterY - side * 0.5f), side, side)
            : default;
        float titleRight = share ? shareBox.X : closeBox.X;
        var title = new Box(pad * s, pad * s, titleRight - Design.Space.S * s - pad * s, LineH(Design.Type.Title) * s);

        // The column headings start under the title row, and under Share fight when MinShare makes it taller.
        float headY = pad + LineH(Design.Type.Title) + Design.Space.M;
        if (share) headY = Math.Max(headY, shareBox.Bottom / s + Design.Space.XS);
        float rowsTop = headY + LineH(Design.Type.Heading) + Design.Space.XS;
        float colW = (W - 2f * pad - Design.Space.M) * 0.5f;
        var dealt = Column(pad, colW, s);
        var taken = Column(pad + colW + Design.Space.M, colW, s);

        // Source rows: as many as leave the log its minimum (room to open the last round: its summary and three lines).
        float potH = potions ? Design.Space.S + RowH : 0f;
        float avail = H - pad - LogMinH - LogHeadH - Design.Space.M - Design.Space.XS - potH - rowsTop;
        int cap = Math.Clamp((int)Math.Floor(avail / RowH), 1, MaxRows);
        var (dShown, dMore) = Fit(Math.Max(1, dealtCount), cap);
        var (tShown, tMore) = Fit(Math.Max(1, takenCount), cap);
        if (dealtCount == 0) dShown = 0;
        if (takenCount == 0) tShown = 0;
        int lines = Math.Max(Math.Max(1, dShown) + (dMore ? 1 : 0), Math.Max(1, tShown) + (tMore ? 1 : 0));
        float colBottom = rowsTop + lines * RowH;

        var pot = potions ? new Box(pad * s, (colBottom + Design.Space.S) * s, (W - 2f * pad) * s, RowH * s) : default;
        float logHead = colBottom + potH + Design.Space.M + Design.Space.XS;
        float listTop = logHead + LogHeadH;
        var log = new Box(pad * s, listTop * s, (W - 2f * pad) * s, (H - pad - listTop) * s);
        return new SummaryPlan(s, panel, frame, title, closeBox, shareBox, headY * s, rowsTop * s, RowH * s, dealt, taken,
            dShown, dMore, tShown, tMore, pot, logHead * s, log);
    }

    // A column: [icon][name][number|gap|bar ...], the bar taking 30% of the column.
    public static SourceColumn Column(float x, float w, float s)
    {
        float icon = Design.Icon.Small, gap = Design.Space.XS, num = Design.Split.NumberSlot, toBar = Design.Split.Gap;
        float bar = w * 0.3f;
        float nameX = x + icon + gap;
        float nameW = Math.Max(0f, w - icon - gap - gap - num - toBar - bar);
        float numX = nameX + nameW + gap;
        float barX = numX + num + toBar;
        return new SourceColumn(x * s, w * s, x * s, nameX * s, nameW * s, numX * s, num * s, barX * s, (x + w - barX) * s);
    }

    // `count` rows in `cap` lines: all, or cap - 1 and a "+ N more" line.
    public static (int Shown, bool More) Fit(int count, int cap) =>
        count <= cap ? (count, false) : (Math.Max(0, cap - 1), true);
}
