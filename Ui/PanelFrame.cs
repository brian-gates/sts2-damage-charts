using System;
using Godot;
using STS2_DamageCharts.Common;

namespace STS2_DamageCharts.Ui;

// The one panel frame every surface draws (guideline P1): the in-combat panel (forecast + round chart), the
// forecast's hover card, the round chart's hover card, and the takeover's panels (recap cards, act chart, the fight
// screen's boxes). Flat slate background (Design.Panel), a 1 px Edge border (2 px Taken when the turn could kill you),
// Space.S corners, a soft drop shadow. No game StyleBox and no hover-tip bevel: a rule test checks that these views
// get their frame here.
internal static class PanelFrame
{
    public static Panel Make()
    {
        var p = new Panel { MouseFilter = Control.MouseFilterEnum.Stop };
        Th.Stylebox(p, "panel", new StyleBoxFlat());
        return p;
    }

    // Styles `p` (made by Make) for this frame's scale. Alert: the lethal red border.
    public static void Apply(Panel p, float sc, bool alert = false)
    {
        if (p.GetThemeStylebox("panel") is not StyleBoxFlat sb) { sb = new StyleBoxFlat(); Th.Stylebox(p, "panel", sb); }
        Apply(sb, sc, alert);
    }

    public static void Apply(StyleBoxFlat sb, float sc, bool alert = false)
    {
        sb.BgColor = Design.Panel;
        sb.BorderColor = alert ? Design.Taken : Design.Edge;
        sb.SetBorderWidthAll(alert ? Math.Max(2, (int)Math.Round(2 * sc)) : 1);
        sb.SetCornerRadiusAll(Radius(sc));
        sb.ShadowColor = Design.Alpha(Design.Shadow, 0.5f);
        sb.ShadowSize = Math.Max(2, (int)Math.Round(Design.Space.S * sc));
        sb.ShadowOffset = new Vector2(0f, Math.Max(1f, Design.Space.XS * sc * 0.5f));
        sb.SetContentMarginAll(0f);
    }

    public static int Radius(float sc) => (int)Math.Round(Design.Space.S * sc);
}
