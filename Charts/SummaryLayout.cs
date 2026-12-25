using System;
using STS2_DamageCharts.Share;
using STS2_DamageCharts.Tracking;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Charts;

// Pure (unit-tested) layout of the end-of-combat summary (surface S3): a panel beside the rewards list with the title
// and close button, the local player's Dealt and Taken source columns, the potions row, then the shared combat log
// (CombatLogView) filling the rest. Share fight sits under the panel (ShareLayout.PlaceNear), so the panel leaves
// room for it. Panel boxes are viewport px; everything inside is panel-local px (the view's container).

// One source column (rule B4): icon, name (ellipsized), the number right-aligned just left of the bar, and the bars
// all starting at one x.
internal readonly record struct SourceColumn(float X, float W, float IconX, float NameX, float NameW, float NumberX, float NumberW,
                                             float BarX, float BarW);

internal readonly record struct SummaryPlan(
    float Scale, Box Panel, Box Frame,
    Box Title, Box Close,
    float HeadY, float RowsTop, float RowH, SourceColumn Dealt, SourceColumn Taken,
    int DealtShown, bool DealtMore, int TakenShown, bool TakenMore,
    Box Potions, float LogHeadY, Box Log);

internal static class SummaryLayout
{
    // The panel at scale 1 (1080p, ui_scale 1), its distance from the left edge, and the native frame's growth around
    // it (the hover-tip art's margins: the view draws the frame at -12, -8, +47, +26).
    public const float W = 480f, H = 540f, Left = 40f, MinTop = 10f;
    public const float FrameL = 12f, FrameT = 8f, FrameR = 35f, FrameB = 18f;
    public const int MaxRows = 10;

    // The panel's left edge: 40 px, or further in so its frame keeps Share fight's viewport margin (at 4K).
    public static float PanelX(float game) => Math.Max(Left, ShareLayout.Margin * game + FrameL);

    public static float LineH(int size) => size * 1.4f;     // a label's line box per px of type size (layout px)
    public static float RowH => Design.Icon.Small + Design.Space.XS;
    public static float LogHeadH => Design.Icon.Large + Design.Space.XS;   // the log header (its toggle button) to the first item
    public static float LogMinH => FightLog.SummaryH + 3f * FightLog.LineH + FightLog.BlockTop + FightLog.BlockBottom;

    // The surface scale: the game's resolution scale (as the Share button's) times ui_scale, shrunk so the panel, its
    // frame and the Share fight button below it fit the window.
    public static float Scale(float vpW, float vpH, float uiScale)
    {
        float game = Math.Clamp(vpH > 0f ? vpH / 1080f : 1f, 0.75f, 2f);
        float s = game * Math.Clamp(uiScale > 0f ? uiScale : 1f, 0.5f, 4f);
        float share = ShareBelow(game);
        float byH = (vpH - MinTop - FrameT - FrameB - share) / H;
        float byW = (vpW - PanelX(game) - FrameR - ShareLayout.Margin * game) / W;
        return Math.Max(0.1f, Math.Min(s, Math.Min(byH, byW)));
    }

    // Room under the frame for Share fight: PlaceNear's gap, the button and the viewport margin.
    public static float ShareBelow(float shareScale) => (10f + ShareLayout.ButtonH + ShareLayout.Margin) * shareScale;

    public static SummaryPlan Plan(float vpW, float vpH, float uiScale, int dealtCount, int takenCount, bool potions)
    {
        float s = Scale(vpW, vpH, uiScale);
        float game = Math.Clamp(vpH > 0f ? vpH / 1080f : 1f, 0.75f, 2f);
        float w = W * s, h = H * s;
        // Centred in the height left after the Share button's room, never above MinTop.
        float y = Math.Max(MinTop + FrameT, (vpH - h - FrameB - ShareBelow(game)) * 0.5f);
        var panel = new Box(PanelX(game), y, w, h);
        var frame = new Box(panel.X - FrameL, panel.Y - FrameT, w + FrameL + FrameR, h + FrameT + FrameB);

        float pad = Design.Space.PanelPad, close = Design.Icon.Large;
        var closeBox = new Box((W - pad - close) * s, (pad - Design.Space.XS) * s, close * s, close * s);
        var title = new Box(pad * s, pad * s, closeBox.X - Design.Space.S * s - pad * s, LineH(Design.Type.Title) * s);

        float headY = pad + LineH(Design.Type.Title) + Design.Space.M;
        float rowsTop = headY + LineH(Design.Type.Heading) + Design.Space.XS;
        float colW = (W - 2f * pad - Design.Space.M) * 0.5f;
        var dealt = Column(pad, colW, s);
        var taken = Column(pad + colW + Design.Space.M, colW, s);

        // Source rows: as many as leave the log its minimum (room to open the last round: its summary and three lines).
        float potH = potions ? Design.Space.S + RowH : 0f;
        float avail = H - pad - LogMinH - LogHeadH - Design.Space.M - potH - rowsTop;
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
        return new SummaryPlan(s, panel, frame, title, closeBox, headY * s, rowsTop * s, RowH * s, dealt, taken,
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
