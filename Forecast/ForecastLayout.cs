using System;
using System.Collections.Generic;
using STS2_DamageCharts.Charts;
using STS2_DamageCharts.Share;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Forecast;

// Where everything in the incoming forecast goes (pure, tested under the layout rules at every window and UI scale).
//
//   Panel:  [ 10–14            HP ]    the predicted loss (Display type), "HP" or "safe" beside it
//           [ ███████████▓▓▓░░░░░ ]    HP bar: what survives, guaranteed loss, the uncertain tail
//           [ ▼6 (ring)(art)      ]    what last moved the number (fades), or the revive note
//
//   Hover:  Enemy turn N · forecast                         taken │ prevented
//           [ Changed (ring)(art) Clownsh0es played Hibernate: 16 to 10 ]
//           INCOMING AT YOU
//           [who][src][you] |  14 ████|          Rush            (one combat-log line per row)
//           PREVENTED
//           [who][src][you] |     |████ 6        Tank: allies take less / CptClutch
//           You lose 10   |   prevented 17       HP 62 to 52
//
// All sizes are layout px times the plan's scale; text boxes hold their type size after the view's Small floor.
internal readonly record struct ForecastPanelPlan(
    float Scale, Box Frame, Box Number, Box Unit, Box Bar, Box Chip, Box ChipText, Box ChipRing, Box ChipArt, Box Revive);

internal readonly record struct ForecastHoverPlan(
    float Scale, Box Frame, Box Title, Box Legend, Box Changed, Box ChangedLabel, Box ChangedRing, Box ChangedArt, Box ChangedText,
    Box IncomingLabel, IReadOnlyList<Box> Incoming, Box IncomingMore,
    Box PreventedLabel, IReadOnlyList<Box> Prevented, Box PreventedMore,
    Box Total, Box TotalLabel, Box TotalHp, LogColumns Columns, int IncomingShown, int PreventedShown)
{
    // A row's note (label over its tag) sits right of the split, in the log's strip column.
    public Box Note(Box row) => new(Columns.StripX, row.Y, Math.Max(0f, Frame.Right - Design.Space.PanelPad * Scale - Columns.StripX), row.H);
}

internal static class ForecastLayout
{
    public const float PanelW = 208f;              // layout px: holds "99–99 +?" at Display size beside "safe"
    public const float HoverW = 760f;              // wide enough for the log's wide columns (CombatLogLayout.WideAt)
    public const int MaxRowsPerSide = 8;
    public const float RowH = Design.Icon.Large + Design.Space.XS;   // a hover row: the log's line icons, a two-line note
    public const float Margin = 8f;                // from the window's edge, layout px

    public static float BaseScale(float vh, float ui) => Math.Clamp(vh > 0 ? vh / 1080f : 1f, 0.75f, 2f) * (ui > 0 ? ui : 1f);

    // A line box for text of `size` at `scale`, after the view's floor at Design.Type.Small (T1).
    public static float Line(int size, float scale) => SummaryLayout.LineH(1) * Math.Max(Design.Type.Small, size * scale);
    public static float Px(int size, float scale) => Math.Max(Design.Type.Small, size * scale);

    // ---- Panel ----
    public static ForecastPanelPlan Panel(float vw, float vh, float ui, bool chip, bool revive)
    {
        float s = BaseScale(vh, ui);
        float w = PanelW * s, pad = Design.Space.PanelPad * s, gap = Design.Space.S * s, inner = w - 2f * pad;
        float numH = Line(Design.Type.Display, s);
        float unitW = Px(Design.Type.Heading, s) * 2.8f;          // "safe" / "HP"
        var number = new Box(pad, pad, inner - unitW - Design.Space.XS * s, numH);
        float unitH = Line(Design.Type.Heading, s);
        var unit = new Box(number.Right + Design.Space.XS * s, pad + numH - unitH - Design.Space.XS * s, unitW, unitH);
        var bar = new Box(pad, number.Bottom + Design.Space.XS * s, inner, Design.Space.S * s);
        float y = bar.Bottom + gap;
        Box chipBox = default, chipText = default, ring = default, art = default, rev = default;
        if (chip)
        {
            float ic = Design.Icon.Small * s, th = Line(Design.Type.Body, s);
            float h = Math.Max(ic, th) + Design.Space.XS * s;
            chipBox = new Box(pad, y, inner, h);
            float cy = y + (h - ic) * 0.5f;
            float textW = Px(Design.Type.Body, s) * 0.6f * 4.5f;   // "▼99"
            chipText = new Box(pad + Design.Space.XS * s, y + (h - th) * 0.5f, textW, th);
            ring = new Box(chipText.Right + Design.Space.XS * s, cy, ic, ic);
            art = new Box(ring.Right + Design.Space.XS * s, cy, ic, ic);
            y = chipBox.Bottom + gap;
        }
        if (revive)
        {
            rev = new Box(pad, y, inner, Line(Design.Type.Small, s));
            y = rev.Bottom + gap;
        }
        float h0 = y - gap + pad;
        return new ForecastPanelPlan(s, new Box(0f, 0f, w, h0), number, unit, bar, chipBox, chipText, ring, art, rev);
    }

    // The panel beside the player (right of their hitbox, vertically centred), or at a saved spot; inside the window.
    // The game's own build watermark in the top-right corner ("[v0.115.0] (date)", the seed, "MODDED (n)", "HASH [...]"):
    // four lines of small text under the top bar, scaled with the window height like the game's UI. The panel keeps
    // out of it (measured on a 7d49d9c Mac screenshot, with room to spare).
    public static Box Watermark(float vw, float vh) => new(vw - 0.19f * vh, 0f, 0.19f * vh, 0.19f * vh);

    // Where the docked panel goes: left of the player's hitbox (bottom-aligned, flipped right near the left edge), else
    // at the saved fraction of the window; then inside the window, under the relic row (`topInset`) and out of the
    // game's watermark (moved under it, else to its left).
    public static Box PlaceDocked(float w, float h, Box? hitbox, (float X, float Y) frac, float vw, float vh, float scale,
                                  float topInset)
    {
        float m = Margin * scale, x, y;
        if (hitbox is { } hb)
        {
            float gap = Design.Space.L * scale;
            x = hb.X - gap - w;
            if (x < m) x = hb.Right + gap;
            y = hb.Bottom - h;
        }
        else { x = frac.X * vw; y = frac.Y * vh; }
        x = Math.Clamp(x, 0f, Math.Max(0f, vw - w));
        y = Math.Clamp(y, topInset, Math.Max(topInset, vh - h));
        var box = new Box(x, y, w, h);
        var wm = Watermark(vw, vh);
        if (box.Intersects(wm))
        {
            if (wm.Bottom + m + h <= vh) box = box with { Y = wm.Bottom + m };
            else box = box with { X = Math.Max(0f, wm.X - m - w) };
        }
        return box;
    }

    public static Box PlacePanel(Box frame, Box? anchor, (float X, float Y)? saved, float vw, float vh, float scale)
    {
        float m = Margin * scale, x, y;
        if (anchor is { } a) { x = a.Right + Design.Space.M * scale; y = a.CenterY - frame.H * 0.5f; if (x + frame.W > vw - m) x = a.X - Design.Space.M * scale - frame.W; }
        else if (saved is { } p) { x = p.X; y = p.Y; }
        else { x = vw * 0.5f - frame.W * 0.5f; y = vh * 0.6f; }
        x = Math.Clamp(x, m, Math.Max(m, vw - m - frame.W));
        y = Math.Clamp(y, m, Math.Max(m, vh - m - frame.H));
        return frame with { X = x, Y = y };
    }

    // ---- Hover ----
    public static ForecastHoverPlan Hover(float vw, float vh, float ui, int incoming, int prevented, bool changed)
    {
        float s = BaseScale(vh, ui);
        // Shrink to the window's width (never under 0.75 x the base, the floor of the other surfaces).
        s = Math.Min(s, (vw - 2f * Margin * s) / HoverW);
        int inShown = Math.Min(incoming, MaxRowsPerSide), prShown = Math.Min(prevented, MaxRowsPerSide);
        var plan = Build(s, incoming, prevented, inShown, prShown, changed);
        // Too tall for the window: drop rows (the rest go into "+N more") until it fits.
        while (plan.Frame.H > vh - 2f * Margin * s && (inShown > 1 || prShown > 1))
        {
            if (inShown >= prShown && inShown > 1) inShown--; else prShown--;
            plan = Build(s, incoming, prevented, inShown, prShown, changed);
        }
        return plan;
    }

    private static ForecastHoverPlan Build(float s, int incoming, int prevented, int inShown, int prShown, bool changed)
    {
        float w = HoverW * s, pad = Design.Space.PanelPad * s, gap = Design.Space.S * s, inner = w - 2f * pad;
        // A log line, tall enough for the note's label over its tag (after the Small floor).
        float rowH = Math.Max(RowH * s, Line(Design.Type.Body, s) + Line(Design.Type.Small, s));
        var cols = CombatLogLayout.Columns(0f, w, s);
        float y = pad;

        float titleH = Line(Design.Type.Title, s);
        float legendW = Px(Design.Type.Small, s) * 0.6f * 20f;    // "taken │ prevented"
        var title = new Box(pad, y, inner - legendW - gap, titleH);
        var legend = new Box(w - pad - legendW, y + (titleH - Line(Design.Type.Small, s)) * 0.5f, legendW, Line(Design.Type.Small, s));
        y = title.Bottom + gap;

        Box ch = default, chLabel = default, chRing = default, chArt = default, chText = default;
        if (changed)
        {
            float ic = Design.Icon.Small * s, th = Line(Design.Type.Body, s), h = Math.Max(ic, th) + 2f * Design.Space.XS * s;
            ch = new Box(pad, y, inner, h);
            float cy = y + (h - ic) * 0.5f, ty = y + (h - th) * 0.5f;
            float labelW = Px(Design.Type.Body, s) * 0.6f * 9f;     // "Changed"
            chLabel = new Box(pad + Design.Space.S * s, ty, labelW, th);
            chRing = new Box(chLabel.Right + Design.Space.S * s, cy, ic, ic);
            chArt = new Box(chRing.Right + Design.Space.XS * s, cy, ic, ic);
            chText = new Box(chArt.Right + Design.Space.S * s, ty, Math.Max(0f, ch.Right - Design.Space.S * s - (chArt.Right + Design.Space.S * s)), th);
            y = ch.Bottom + gap;
        }

        float labelH = Line(Design.Type.Small, s), moreH = Line(Design.Type.Small, s);
        Box inLabel = default, inMore = default, prLabel = default, prMore = default;
        var inRows = new List<Box>();
        var prRows = new List<Box>();
        if (incoming > 0)
        {
            inLabel = new Box(pad, y, inner, labelH); y = inLabel.Bottom;
            for (int i = 0; i < inShown; i++) { inRows.Add(new Box(pad, y, inner, rowH)); y += rowH; }
            if (incoming > inShown) { inMore = new Box(cols.StripX, y, Math.Max(0f, w - pad - cols.StripX), moreH); y = inMore.Bottom; }
            y += gap;
        }
        if (prevented > 0)
        {
            prLabel = new Box(pad, y, inner, labelH); y = prLabel.Bottom;
            for (int i = 0; i < prShown; i++) { prRows.Add(new Box(pad, y, inner, rowH)); y += rowH; }
            if (prevented > prShown) { prMore = new Box(cols.StripX, y, Math.Max(0f, w - pad - cols.StripX), moreH); y = prMore.Bottom; }
            y += gap;
        }

        // Total: "You lose" left of the split's numbers, the HP change in the note column.
        float totalH = Math.Max(rowH, Line(Design.Type.Heading, s));
        var total = new Box(pad, y, inner, totalH);
        var totalLabel = new Box(cols.WhoX, y + (totalH - Line(Design.Type.Heading, s)) * 0.5f,
            Math.Max(0f, cols.Mid - cols.TakenRoom - cols.WhoX - gap), Line(Design.Type.Heading, s));
        var totalHp = new Box(cols.StripX, y + (totalH - Line(Design.Type.Body, s)) * 0.5f, Math.Max(0f, w - pad - cols.StripX), Line(Design.Type.Body, s));
        y = total.Bottom + pad;

        return new ForecastHoverPlan(s, new Box(0f, 0f, w, y), title, legend, ch, chLabel, chRing, chArt, chText,
            inLabel, inRows, inMore, prLabel, prRows, prMore, total, totalLabel, totalHp, cols, inRows.Count, prRows.Count);
    }

    // The hover beside the cursor: to its lower right, flipped left / up when it would leave the window, then clamped.
    public static Box PlaceHover(Box frame, float mx, float my, float vw, float vh, float scale)
    {
        float off = Design.Space.L * scale, m = Margin * scale;
        float x = mx + off, y = my + off;
        if (x + frame.W > vw - m) x = mx - off - frame.W;
        if (y + frame.H > vh - m) y = my - off - frame.H;
        x = Math.Clamp(x, m, Math.Max(m, vw - m - frame.W));
        y = Math.Clamp(y, m, Math.Max(m, vh - m - frame.H));
        return frame with { X = x, Y = y };
    }
}
