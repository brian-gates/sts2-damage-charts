using System;
using System.Collections.Generic;
using STS2_DamageCharts.Tracking;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Charts;

// Pure (unit-tested) layout of the per-round damage chart, shared by the always-on in-combat chart
// (DamageChartView) and the fight screen's sidebar (DamageDetailView.Screens). Both draw the result with
// RoundChartPainter, so they look the same: a cell per player per round, the player's bar 70% of the cell,
// dealt stacked above a baseline one segment per source (repeats merged, the source's icon when it fits, "xN" in
// the full style), taken as one bar hanging below at the same damage per pixel (ChartScale.Baseline / PerDamage),
// faint gridlines at both peaks with the peak values in a left gutter (full style), and the round number under each
// group. Geometry is in px; `sc` is px per layout unit (the chart's scale).

internal readonly record struct ChartBox(float X, float Y, float W, float H)
{
    public bool Contains(float x, float y) => x >= X && x < X + W && y >= Y && y < Y + H;
}

// One dealt segment: its bar, its slot (for the colour), its source's icon box (Icon = null: none drawn) and the
// "xN" label's top-left (XnX < 0: none), and whether its round is dimmed.
internal readonly record struct ChartSeg(ChartBox Bar, int Slot, string? Icon, ChartBox IconBox, int Count, float XnX, float XnY, bool Dim);
internal readonly record struct ChartTaken(ChartBox Bar, int Slot, bool Dim);
internal readonly record struct ChartGrid(float Y, long Value, bool Strong);
internal readonly record struct ChartRoundLabel(float X, float W, float Y, int Round, bool Dim);
// A hover / click cell: one player's slice of one round, the full plot height. RowIndex indexes the rows given.
internal readonly record struct ChartCell(ChartBox Box, int Round, int Slot, int RowIndex);

internal sealed class RoundChartLayout
{
    public ChartBox Plot;
    public float BaseY, PerDamage;
    public long MaxDealt, MaxTaken;
    public bool Compact;
    public readonly List<ChartGrid> Grid = new();
    public readonly List<ChartSeg> Segs = new();
    public readonly List<ChartTaken> Taken = new();
    public readonly List<ChartRoundLabel> Labels = new();
    public readonly List<ChartCell> Cells = new();

    // The cell under (x, y), or null.
    public ChartCell? CellAt(float x, float y)
    {
        foreach (var c in Cells) if (c.Box.Contains(x, y)) return c;
        return null;
    }
}

// The in-combat panel's chart (option B): the most recent rounds that fit, ending with this round's column, where
// the coming enemy turn's forecast also goes. Ghost is that turn's forecast loss as a taken bar (dashed outline, light hatch) under the line, in the
// local player's cell, at the real bars' damage per pixel; it hangs below what that round has already taken when the
// round already has a column (the player dealt or took damage this turn). GhostCell is its hover box (the forecast
// card), GhostLabel its round number (gold).
internal sealed record CombatChartLayout(RoundChartLayout Bars, ChartBox? Ghost, ChartBox GhostCell, ChartRoundLabel? GhostLabel);

internal static class RoundChart
{
    // The in-combat floor of the scale (ScaleFloor): each side of the line spans at least a tenth of the local
    // player's max HP, and never under 10 damage (an 80 HP Ironclad: 10 a side, so a 6-damage first round fills 30%
    // of the dealt side, not all of it).
    public const long MinSideFloor = 10;
    public static long ScaleFloor(int maxHp) => Math.Max(MinSideFloor, Math.Max(0, maxHp) / 10);

    // currentRound's column is always the last one: the past rounds take the capacity - 1 columns before it (the most
    // recent that fit), so nothing moves when this round's first bar, or the forecast (ghost), appears or goes.
    public static CombatChartLayout BuildCombat(IReadOnlyList<ChartRow> rows, int playerCount, ChartBox plot, float labelsY, float sc,
                                               int capacity, int currentRound, long? ghostLoss, int localSlot, long minSide = 0)
    {
        playerCount = Math.Max(1, playerCount);
        capacity = Math.Max(2, capacity);
        int past = 0;
        while (past < rows.Count && rows[past].Round < currentRound) past++;
        bool hasCurrent = past < rows.Count && rows[past].Round == currentRound;
        int pastShown = Math.Min(past, capacity - 1);
        int start = past - pastShown, count = pastShown + (hasCurrent ? 1 : 0);
        bool ghost = ghostLoss is long;
        long already = hasCurrent && localSlot >= 0 && localSlot < rows[past].Taken.Length ? rows[past].Taken[localSlot] : 0;
        var bars = Build(rows, playerCount, plot, sc, compact: true, start, count, capacity,
            extraTaken: ghost ? already + Math.Max(0, ghostLoss!.Value) : 0, minSide: minSide);
        // Round numbers sit on the panel's label row.
        for (int i = 0; i < bars.Labels.Count; i++) bars.Labels[i] = bars.Labels[i] with { Y = labelsY };

        float groupW = plot.W / capacity, cellW = groupW / playerCount;
        float groupX = plot.X + pastShown * groupW;
        var cell = new ChartBox(groupX, plot.Y, groupW, plot.H);
        if (!ghost) return new CombatChartLayout(bars, null, cell, null);

        int slot = Math.Clamp(localSlot, 0, playerCount - 1);
        float cellX = groupX + slot * cellW, barW = cellW * 0.7f, barX = cellX + cellW * 0.15f;
        float y = bars.BaseY + 1f + bars.PerDamage * already;
        float h = bars.PerDamage * Math.Max(0, ghostLoss!.Value);
        ChartBox? bar = h > 0.5f ? new ChartBox(barX, y, barW, Math.Max(h - 1f, 1f)) : null;
        bars.Labels.RemoveAll(l => l.Round == currentRound);   // one gold number for this round
        var label = new ChartRoundLabel(groupX, groupW, labelsY, currentRound, false);
        return new CombatChartLayout(bars, bar, cell, label);
    }

    public const int MaxGroups = 6, CompactMaxGroups = 8;
    public const float DimAlpha = 0.35f;
    public const float Gutter = 30f;   // the full style's peak-value gutter, left of the plot

    // R3: a source icon is drawn at one of the icon sizes, the largest that fits its segment (Large / Medium / Small in
    // the full style, Small only in the compact strip), or not at all.
    public static float IconFor(float barW, float barH, float sc, bool compact)
    {
        float room = Math.Min(barW, barH) - 2f;
        if (!compact && room >= Design.Icon.Large * sc) return Design.Icon.Large * sc;
        if (!compact && room >= Design.Icon.Medium * sc) return Design.Icon.Medium * sc;
        if (room >= Design.Icon.Small * sc) return Design.Icon.Small * sc;
        return 0f;
    }

    // The plot inside a w x h chart: below the title (and the co-op legend row in the full style), right of the
    // value gutter (full style), above the round numbers. ix / iy: the frame's inset.
    public static ChartBox PlotRect(float w, float h, float sc, float ix, float iy, bool compact, bool legend)
    {
        float top = (compact ? 20f : legend ? 40f : 26f) * sc + iy;
        float left = (compact ? 14f : Gutter) * sc + ix, right = w - 8f * sc - ix;
        float bottom = h - (compact ? 20f : 18f) * sc - iy;
        return new ChartBox(left, top, Math.Max(0f, right - left), Math.Max(0f, bottom - top));
    }

    // Every n-th round gets its number, so numbers never crowd: groups narrower than a two-digit label skip some.
    public static int LabelEvery(float groupW, float sc)
    {
        float need = 16f * sc;
        if (groupW <= 0f) return 1;
        return Math.Max(1, (int)Math.Ceiling(need / groupW));
    }

    // Lays out rows[start .. start + count) in `capacity` equal groups (left-aligned, so a short fight isn't stretched
    // across the plot). `dim(rowIndex)` greys a round (the fight screen dims rounds off the current page).
    public static RoundChartLayout Build(IReadOnlyList<ChartRow> rows, int playerCount, ChartBox plot, float sc, bool compact,
                                         int start, int count, int capacity, Func<int, bool>? dim = null, long extraTaken = 0,
                                         long minSide = 0)
    {
        var L = new RoundChartLayout { Plot = plot, Compact = compact };
        playerCount = Math.Max(1, playerCount);
        start = Math.Clamp(start, 0, rows.Count);
        count = Math.Clamp(count, 0, rows.Count - start);
        capacity = Math.Max(Math.Max(1, capacity), count);
        float top = plot.Y, bottom = plot.Y + plot.H;

        for (int i = start; i < start + count; i++)
            for (int s = 0; s < playerCount; s++)
            {
                var r = rows[i];
                if (s < r.Dealt.Length) L.MaxDealt = Math.Max(L.MaxDealt, r.Dealt[s]);
                if (s < r.Taken.Length) L.MaxTaken = Math.Max(L.MaxTaken, r.Taken[s]);
            }
        L.MaxTaken = Math.Max(L.MaxTaken, extraTaken);   // the forecast column shares the scale (one damage per px)
        // The scale floor (minSide, the in-combat panel): each side of the line spans at least that much damage, so one
        // small early round doesn't fill the chart and the taken side always has room for the forecast.
        long sd = Math.Max(L.MaxDealt, minSide), st = Math.Max(L.MaxTaken, minSide);
        L.BaseY = ChartScale.Baseline(sd, st, top, plot.H);
        L.PerDamage = ChartScale.PerDamage(sd, st, plot.H);

        L.Grid.Add(new ChartGrid(L.BaseY, 0, true));
        if (L.MaxDealt > 0) L.Grid.Add(new ChartGrid(L.BaseY - L.PerDamage * L.MaxDealt, L.MaxDealt, false));
        if (L.MaxTaken > 0) L.Grid.Add(new ChartGrid(L.BaseY + L.PerDamage * L.MaxTaken, L.MaxTaken, false));

        float groupW = plot.W / capacity, cellW = groupW / playerCount;
        int every = LabelEvery(groupW, sc);

        for (int gi = 0; gi < count; gi++)
        {
            int ri = start + gi;
            var row = rows[ri];
            bool dimmed = dim?.Invoke(ri) ?? false;
            float groupX = plot.X + gi * groupW;
            for (int s = 0; s < playerCount; s++)
            {
                float cellX = groupX + s * cellW;
                float barW = cellW * 0.7f, barX = cellX + cellW * 0.15f;
                L.Cells.Add(new ChartCell(new ChartBox(cellX, top, cellW, plot.H), row.Round, s, ri));

                float yTop = L.BaseY;
                if (s < row.DealtSegs.Length && row.DealtSegs[s] != null)
                {
                    foreach (var a in GroupDetails.AggregateBySource(row.DealtSegs[s]))
                    {
                        float bh = L.PerDamage * a.Sum;
                        if (bh < 0.5f) continue;
                        var bar = new ChartBox(barX, yTop - bh, barW, Math.Max(bh - 1f, 1f));
                        string? icon = null;
                        var iconBox = default(ChartBox);
                        float isz = a.Icon != null ? IconFor(barW, bh - 1f, sc, compact) : 0f;
                        if (isz > 0f)
                        {
                            icon = a.Icon;
                            iconBox = new ChartBox(barX + (barW - isz) * 0.5f, yTop - bh + (bh - isz) * 0.5f, isz, isz);
                        }
                        float xnX = -1f, xnY = 0f;
                        if (!compact && a.Count > 1 && bh >= 13f * sc && barW >= 16f * sc)
                        {
                            xnX = barX + barW - 16f * sc;
                            xnY = yTop - bh + 1f * sc;
                        }
                        L.Segs.Add(new ChartSeg(bar, s, icon, iconBox, a.Count, xnX, xnY, dimmed));
                        yTop -= bh;
                    }
                }

                long taken = s < row.Taken.Length ? row.Taken[s] : 0;
                float th = L.PerDamage * taken;
                if (th > 0.5f) L.Taken.Add(new ChartTaken(new ChartBox(barX, L.BaseY + 1f, barW, Math.Max(th - 1f, 1f)), s, dimmed));
            }
            if (gi % every == 0)
                L.Labels.Add(new ChartRoundLabel(groupX, groupW, bottom + (compact ? 1f : 3f) * sc, row.Round, dimmed));
        }
        return L;
    }
}
