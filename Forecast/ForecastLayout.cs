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
//           AT OSTY                                  (Necrobinder: each attack's share on Osty, then his total)
//           [who][src][osty] |   8 ████|        Kin Follower
//           Osty loses 9  |                       HP 9 to 0, dies
//
// All sizes are layout px times the plan's scale; text boxes hold their type size after the view's Small floor.
internal readonly record struct ForecastPanelPlan(
    float Scale, Box Frame, Box Number, Box Unit, Box Bar, Box Chip, Box ChipText, Box ChipRing, Box ChipArt, Box Revive);

// The in-combat panel (option B): the forecast and the per-round chart in one flat frame. Either section may be off
// (config "forecast" / "show_bars" / combat_panel "compact"); the same plan then drops it. Range is "HP X to Y" under
// the number (Revive is the same row: a revive replaces that line). Chart is the
// chart's region (bars and the round numbers under them), Plot the bars' part of it; Capacity how many round
// columns fit (the coming enemy turn's column included). The HP bar runs under both, the panel's full inner width.
//
//   [ 8 HP          ▆ █ ▄ ▃          ]
//   [ HP 25 to 17   ▔▔▔▔▔▔▔▔ ⬚ ←ghost ]
//   [ ▼6 (ring)     1 2 3 4 5        ]
//   [ █████████▓▓▓▓░░░░░░░░░░░░░░░░░ ]
//   [ (o) ████▓▓▓░░░░  Osty −8 14 to 6 ]   Osty's row (Necrobinder): his badge, his bar on his own max HP, the text
internal readonly record struct CombatPanelPlan(
    float Scale, Box Frame, bool HasForecast, bool HasChart,
    Box Number, Box Unit, Box Range, Box Chip, Box ChipText, Box ChipRing, Box ChipArt, Box Revive,
    Box Bar, Box Chart, Box Plot, float LabelsY, int Capacity,
    Box Osty = default, Box OstyBadge = default, Box OstyBar = default, Box OstyText = default);

internal readonly record struct ForecastHoverPlan(
    float Scale, Box Frame, Box Title, Box Legend, Box Changed, Box ChangedLabel, Box ChangedRing, Box ChangedArt, Box ChangedText,
    Box IncomingLabel, IReadOnlyList<Box> Incoming, Box IncomingMore,
    Box PreventedLabel, IReadOnlyList<Box> Prevented, Box PreventedMore,
    Box Total, Box TotalLabel, Box TotalHp, LogColumns Columns, int IncomingShown, int PreventedShown, Box Footer,
    Box OstyLabel = default, IReadOnlyList<Box>? Osty = null, Box OstyMore = default, Box OstyTotal = default,
    Box OstyTotalLabel = default, Box OstyTotalHp = default, int OstyShown = 0)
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

    // ---- The in-combat panel (forecast + round chart) ----
    public const float CombatLeftW = 132f;     // the forecast column beside the chart: "99–99 +?" at Display
    public const float CombatChartW = 192f;    // the chart column (the compact chart's old plot width)
    public const float CombatPlotH = 56f;      // the bars' height, at least (taller when the forecast column is)
    public static float GroupMin(int players) => Math.Max(20f, Math.Clamp(players, 1, 8) * 8f + 6f);

    // Mode "merged" (config combat_panel, the default): forecast and chart side by side, with the "HP X to Y" row
    // under the number (a revive replaces its text) and the change chip's row, both always reserved. "compact"
    // (chart = false): the number with its unit on one line and the HP bar under it, nothing else (no HP line, no chip;
    // the change and a revive are in the hover card). Its width is fixed by the widest number it shows (CompactChars
    // at Display, "−99–99" plus a space, then "HP"), never by the number showing. Either way the frame and every
    // section keep their place whether a chip, a revive, the safe turn's heart or the forecast column is showing.
    // CompactChars: "−99–99" (the loss's minus included) plus a space before the unit.
    public const float CompactChars = 7f;
    public const float OstyChars = 17f;   // "Osty −99 99 to 99"

    // A safe turn (nothing can be lost, no hidden intent) shows a green heart in the number's slot instead of "0 safe":
    // a square the number's cap height (0.7 em at Display), at the slot's left, centred on the number's line. The slot
    // and everything around it stay put.
    public static bool ShowsHeart(int maxLoss, bool hidden) => maxLoss <= 0 && !hidden;
    public static Box Heart(Box number, float s)
    {
        float cap = Px(Design.Type.Display, s) * 0.7f;
        return new Box(number.X, number.Y + (number.H - cap) * 0.5f, cap, cap);
    }

    // The fallback heart's outline (when the game's heart art isn't there), in a box: two lobes and a point, clockwise.
    public static (float X, float Y)[] HeartShape(Box b, int perLobe = 10)
    {
        var pts = new List<(float, float)>();
        float r = b.W * 0.25f, cy = b.Y + b.H * 0.3f;
        // Lobes: circles of radius W/4 centred at (X + W/4, cy) and (X + 3W/4, cy); the point at the bottom middle.
        float lx = b.X + b.W * 0.25f, rx = b.X + b.W * 0.75f;
        for (int i = 0; i <= perLobe; i++)
        {
            double t = Math.PI * (0.75 + 1.0 * i / perLobe);          // 135 .. 315 degrees (screen y down: up and over)
            pts.Add((lx + r * (float)Math.Cos(t), cy + r * (float)Math.Sin(t)));
        }
        for (int i = 0; i <= perLobe; i++)
        {
            double t = Math.PI * (1.25 + 1.0 * i / perLobe);          // 225 .. 405 degrees
            pts.Add((rx + r * (float)Math.Cos(t), cy + r * (float)Math.Sin(t)));
        }
        pts.Add((b.X + b.W * 0.5f, b.Y + b.H));                        // the point
        return pts.ToArray();
    }

    // The panel's number for a loss: one leading minus for the whole range ("−9", "−12–18", "−12–18 +?"); no sign when
    // nothing can be lost ("0", or "0 +?" for an unknown intent). Minus is U+2212 (both of the game's Kreon fonts carry
    // it); the view passes "-" when its font lacks the glyph.
    public const string Minus = "\u2212";
    public static string LossText(int minLoss, int maxLoss, bool hidden, string minus = Minus)
    {
        int lo = Math.Max(0, minLoss), hi = Math.Max(lo, maxLoss);
        string core = hi <= 0 ? "0" : lo == hi ? $"{minus}{hi}" : $"{minus}{lo}–{hi}";
        return hidden ? core + " +?" : core;
    }
    // osty: the player has an Osty (alive or dead), so a row for him goes under the HP bar (forecast on only). The view
    // passes it for the whole fight once he's known, so his death doesn't shrink the panel (P3).
    public static CombatPanelPlan Combat(float vw, float vh, float ui, bool forecast, bool chart, int players, bool osty = false)
    {
        float s = BaseScale(vh, ui);
        if (!forecast && !chart) forecast = true;   // never an empty frame
        float pad = Design.Space.PanelPad * s, gap = Design.Space.S * s, xs = Design.Space.XS * s;
        float unitW0 = Px(Design.Type.Heading, s) * 2.8f;
        // Both modes fit "−99–99" in the number's slot; merged keeps at least its old column width.
        float numberRow = Px(Design.Type.Display, s) * 0.6f * CompactChars + xs + unitW0;
        float leftW = !forecast ? 0f : chart ? Math.Max(CombatLeftW * s, numberRow) : numberRow;
        float chartW = chart ? CombatChartW * s : 0f;
        float between = forecast && chart ? Design.Space.M * s : 0f;
        float w = pad + leftW + between + chartW + pad;

        Box number = default, unit = default, range = default, chipBox = default, chipText = default, ring = default, art = default;
        float leftBottom = pad;
        if (forecast)
        {
            float numH = Line(Design.Type.Display, s), unitW = Px(Design.Type.Heading, s) * 2.8f, unitH = Line(Design.Type.Heading, s);
            number = new Box(pad, pad, leftW - unitW - xs, numH);
            // The unit's slot: the view draws "HP" right after the number's text, inside this slot's row (none with the heart).
            unit = new Box(number.Right + xs, pad + numH - unitH - xs, unitW, unitH);
            leftBottom = number.Bottom;
            if (chart)
            {
                range = new Box(pad, number.Bottom, leftW, Line(Design.Type.Small, s));
                float ic = Design.Icon.Small * s, th = Line(Design.Type.Body, s), h = Math.Max(ic, th) + xs;
                chipBox = new Box(pad, range.Bottom + xs, leftW, h);
                float cy = chipBox.Y + (h - ic) * 0.5f;
                // Fixed slots: the delta text ellipsizes in its box, the ring and the art never move.
                chipText = new Box(pad + xs, chipBox.Y + (h - th) * 0.5f, Math.Min(Px(Design.Type.Body, s) * 0.6f * 4.5f, leftW - 2f * (ic + xs) - xs), th);
                ring = new Box(chipText.Right + xs, cy, ic, ic);
                art = new Box(ring.Right + xs, cy, ic, ic);
                leftBottom = chipBox.Bottom;
            }
        }

        Box chartBox = default, plot = default;
        float labelsY = 0f, chartBottom = pad;
        int capacity = 0;
        if (chart)
        {
            float labelH = Line(Design.Type.Small, s);
            float plotH = Math.Max(CombatPlotH * s, leftBottom - pad - xs - labelH);
            float cx = pad + leftW + between;
            plot = new Box(cx, pad, chartW, plotH);
            labelsY = plot.Bottom + xs;
            chartBox = new Box(cx, pad, chartW, plotH + xs + labelH);
            chartBottom = chartBox.Bottom;
            capacity = Math.Max(2, (int)Math.Floor(chartW / (GroupMin(players) * s)));
        }

        float top = Math.Max(leftBottom, chartBottom);
        Box bar = default;
        float bottom = top;
        if (forecast) { bar = new Box(pad, top + gap, w - 2f * pad, Design.Space.S * s); bottom = bar.Bottom; }
        // Osty's row: a Small icon's height under the HP bar. The text slot holds "Osty −99 99 to 99" (OstyChars at Body),
        // at most half the row (compact is narrow: the view then drops the HP part); his bar takes the rest.
        Box ostyRow = default, ostyBadge = default, ostyBar = default, ostyText = default;
        if (forecast && osty)
        {
            float ic = Design.Icon.Small * s, inner = w - 2f * pad;
            ostyRow = new Box(pad, bottom + xs, inner, Math.Max(ic, Line(Design.Type.Body, s)));
            ostyBadge = new Box(pad, ostyRow.Y + (ostyRow.H - ic) * 0.5f, ic, ic);
            float textW = Math.Min(Px(Design.Type.Body, s) * 0.6f * OstyChars, inner * 0.5f);
            ostyText = new Box(ostyRow.Right - textW, ostyRow.Y, textW, ostyRow.H);
            float bh = Design.Stripe.MinBar * Math.Max(1f, s), bx = ostyBadge.Right + gap;   // the thinnest bar that still stripes (C2)
            ostyBar = new Box(bx, ostyRow.Y + (ostyRow.H - bh) * 0.5f, Math.Max(0f, ostyText.X - gap - bx), bh);
            bottom = ostyRow.Bottom;
        }
        // The revive's row: the HP line in merged; compact has none (the hover card names it).
        Box revive = forecast && chart ? range : default;
        return new CombatPanelPlan(s, new Box(0f, 0f, w, bottom + pad), forecast, chart, number, unit, range, chipBox, chipText,
            ring, art, revive, bar, chartBox, plot, labelsY, capacity, ostyRow, ostyBadge, ostyBar, ostyText);
    }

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
    // A left click anywhere on the in-combat panel toggles combat stats: the number and heart, the HP line, the chip row,
    // the HP bar and the chart are all inside the frame, so the frame is the hit area (panel-local px).
    public static bool OpensStats(CombatPanelPlan p, float x, float y) =>
        p.Frame.W > 0f && x >= p.Frame.X && x <= p.Frame.Right && y >= p.Frame.Y && y <= p.Frame.Bottom;

    // The forecast card's footer: how to open combat stats, and the merged/compact toggle when the chart is on.
    public const string StatsHint = "Click: combat stats";
    public static string PanelHint(bool chartOn, bool compact) =>
        !chartOn ? StatsHint : StatsHint + " · Right-click: " + (compact ? "round chart" : "compact");

    // osty: the AT OSTY rows (attacks that reach Osty's HP); 0 = no Osty section.
    public static ForecastHoverPlan Hover(float vw, float vh, float ui, int incoming, int prevented, bool changed, int osty = 0)
    {
        float s = BaseScale(vh, ui);
        // Shrink to the window's width (never under 0.75 x the base, the floor of the other surfaces).
        s = Math.Min(s, (vw - 2f * Margin * s) / HoverW);
        int inShown = Math.Min(incoming, MaxRowsPerSide), prShown = Math.Min(prevented, MaxRowsPerSide);
        int osShown = Math.Min(osty, MaxRowsPerSide);
        var plan = Build(s, incoming, prevented, inShown, prShown, changed, osty, osShown);
        // Too tall for the window: drop rows (the rest go into "+N more") until it fits; Osty's first.
        while (plan.Frame.H > vh - 2f * Margin * s && (inShown > 1 || prShown > 1 || osShown > 1))
        {
            if (osShown > 1) osShown--;
            else if (inShown >= prShown && inShown > 1) inShown--; else prShown--;
            plan = Build(s, incoming, prevented, inShown, prShown, changed, osty, osShown);
        }
        return plan;
    }

    private static ForecastHoverPlan Build(float s, int incoming, int prevented, int inShown, int prShown, bool changed,
                                           int osty = 0, int osShown = 0)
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
        y = total.Bottom;

        // At Osty: his rows, then what the turn costs him (laid out like the player's total).
        Box osLabel = default, osMore = default, osTotal = default, osTotalLabel = default, osTotalHp = default;
        var osRows = new List<Box>();
        if (osty > 0)
        {
            y += gap;
            osLabel = new Box(pad, y, inner, labelH); y = osLabel.Bottom;
            for (int i = 0; i < osShown; i++) { osRows.Add(new Box(pad, y, inner, rowH)); y += rowH; }
            if (osty > osShown) { osMore = new Box(cols.StripX, y, Math.Max(0f, w - pad - cols.StripX), moreH); y = osMore.Bottom; }
            osTotal = new Box(pad, y, inner, totalH);
            osTotalLabel = totalLabel with { Y = y + (totalH - Line(Design.Type.Heading, s)) * 0.5f };
            osTotalHp = totalHp with { Y = y + (totalH - Line(Design.Type.Body, s)) * 0.5f };
            y = osTotal.Bottom;
        }
        // The footer: a muted hint (click for combat stats, right-click to toggle the chart), always reserved.
        var footer = new Box(pad, y + Design.Space.XS * s, inner, Line(Design.Type.Small, s));
        y = footer.Bottom + pad;

        return new ForecastHoverPlan(s, new Box(0f, 0f, w, y), title, legend, ch, chLabel, chRing, chArt, chText,
            inLabel, inRows, inMore, prLabel, prRows, prMore, total, totalLabel, totalHp, cols, inRows.Count, prRows.Count, footer,
            osLabel, osRows, osMore, osTotal, osTotalLabel, osTotalHp, osRows.Count);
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
