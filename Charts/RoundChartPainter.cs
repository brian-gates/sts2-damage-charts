using System;
using Godot;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Charts;

// Draws a RoundChartLayout (and the chart's title and co-op legend) the same way in every view that shows the
// per-round chart: the always-on in-combat chart (DamageChartView) and the fight screen's sidebar. Each view
// supplies an IRoundChartCanvas over its own pooled nodes; colours, sizes and rules live here only.
//   dealt  the player's colour at 95% (class colour, UiTheme / DamageChartsMod.PlayerColors), stacked per source
//   taken  #FF5555 (UiTheme.Red), one bar below the baseline
//   grid   white 22% (baseline) / 10% (peaks), peak values cream 55% in the gutter (full style)
//   rounds cream 60% under each group; a dimmed round draws everything at 35%
//   hover  the hovered player's cell gets a cream 8% wash

internal enum ChartText { Title, Legend, Value, OnBar }

internal interface IRoundChartCanvas
{
    // A filled rectangle; `under` = drawn beneath the bars (gridlines, the hover wash).
    void Rect(ChartBox b, Color c, bool under);
    // The texture at res:// `path`, if it loads, at `alpha`.
    void Icon(ChartBox b, string path, float alpha);
    // A label at (x, y) of `size` layout units; width > 0 bounds it (ellipsis) and `center` centres it in that width.
    // Returns the drawn text's width in px.
    float Text(string text, float x, float y, int size, Color c, ChartText role, float width = 0f, bool center = false);
}

internal static class RoundChartPainter
{
    public static Color TakenColor => UiTheme.Red;   // #FF5555
    private static Color Cream(float a) => new(UiTheme.Cream.R, UiTheme.Cream.G, UiTheme.Cream.B, a);
    private static Color Faded(Color c, float a) => new(c.R, c.G, c.B, c.A * a);

    // "Damage Out | In / Round": the title doubles as the legend (Out in the player's colour solo, cream in co-op;
    // In in the taken red). Native look: gold in the game's numeric font; flat: cream 85%, one size smaller.
    public static void Title(IRoundChartCanvas cv, float x, float y, bool compact, bool native, Color outColor)
    {
        int size = (compact ? 12 : 15) - (native ? 0 : 1);
        var titleColor = native ? UiTheme.Gold : Cream(0.85f);
        foreach (var (text, color) in new[] { ("Damage", titleColor), (" Out", outColor), (" | ", Cream(0.55f)), ("In", TakenColor), (" / Round", titleColor) })
            x += cv.Text(text, x, y, size, color, ChartText.Title);
    }

    // The co-op legend row (full style): "■ name" per player in their colour, each in an equal share of the width.
    public static void Legend(IRoundChartCanvas cv, string[] labels, int players, Color[] palette, float x, float y, float width, float sc)
    {
        if (players <= 1 || palette.Length == 0) return;
        float share = width / players;
        for (int s = 0; s < players; s++)
        {
            string name = s < labels.Length && !string.IsNullOrEmpty(labels[s]) ? labels[s] : $"P{s + 1}";
            cv.Text("■ " + name, x + s * share, y, 11, palette[Math.Min(s, palette.Length - 1)], ChartText.Legend, Math.Max(1f, share - 6f * sc));
        }
    }

    public static void Paint(IRoundChartCanvas cv, RoundChartLayout L, Color[] palette, float sc, ChartCell? hover = null)
    {
        if (hover is { } h) cv.Rect(h.Box, Cream(0.08f), under: true);

        foreach (var g in L.Grid)
        {
            cv.Rect(new ChartBox(L.Plot.X, g.Y, L.Plot.W, Math.Max(1f, sc)), new Color(1f, 1f, 1f, g.Strong ? 0.22f : 0.10f), under: true);
            if (!L.Compact && !g.Strong)
                cv.Text(g.Value.ToString(), L.Plot.X - 27f * sc, g.Y - 7f * sc, 13, Cream(0.55f), ChartText.Value);
        }

        foreach (var s in L.Segs)
        {
            float a = s.Dim ? RoundChart.DimAlpha : 1f;
            var c = palette.Length > 0 ? palette[Math.Clamp(s.Slot, 0, palette.Length - 1)] : UiTheme.Cream;
            cv.Rect(s.Bar, new Color(c.R, c.G, c.B, 0.95f * a), under: false);
            if (s.Icon != null) cv.Icon(s.IconBox, s.Icon, a);
            if (s.XnX >= 0f) cv.Text($"x{s.Count}", s.XnX, s.XnY, 11, Faded(UiTheme.Cream, a), ChartText.OnBar);
        }
        foreach (var t in L.Taken)
            cv.Rect(t.Bar, Faded(TakenColor, t.Dim ? RoundChart.DimAlpha : 1f), under: false);

        foreach (var r in L.Labels)
            cv.Text(r.Round.ToString(), r.X, r.Y, L.Compact ? 11 : 13, Cream(0.6f * (r.Dim ? RoundChart.DimAlpha : 1f)), ChartText.Value, r.W, center: true);
    }
}
