using System;
using System.Collections.Generic;
using Godot;

namespace STS2_DamageCharts.Ui;

// The striped fill every taken bar is drawn with (guidelines C2, Design.Stripe). Each view's bar primitives (pooled
// Panels and ColorRects) pass their fill through Paint: a Design.Taken fill gets the stripe shader, one too small for
// stripes gets solid Design.TakenSmall, anything else has the material cleared (pools reuse nodes). The shader
// draws in screen space, so neighbouring bars' stripes line up; the fill's alpha (dimmed rounds, the forecast's
// uncertain tail, rounded corners) is kept. One material per stripe width, built once.
internal static class TakenFill
{
    private const string Code = @"shader_type canvas_item;
uniform vec4 light : source_color;
uniform vec4 dark : source_color;
uniform float width = 3.0;
void fragment() {
    float d = (FRAGCOORD.x + FRAGCOORD.y) * 0.70710678;
    float band = mod(floor(d / width), 2.0);
    vec4 c = mix(light, dark, band);
    COLOR = vec4(c.rgb, c.a * COLOR.a);
}";

    private static Shader? _shader;
    private static readonly Dictionary<int, ShaderMaterial> _materials = new();

    // A fill in the taken red (any alpha): the bars this rule covers.
    public static bool IsTaken(Color c) =>
        Math.Abs(c.R - Design.Taken.R) < 0.002f && Math.Abs(c.G - Design.Taken.G) < 0.002f && Math.Abs(c.B - Design.Taken.B) < 0.002f;

    // Sets the node's material for this fill and returns the colour to fill with.
    public static Color Paint(CanvasItem node, Color fill, float w, float h, float scale)
    {
        Material? want = null;
        if (IsTaken(fill))
        {
            if (Design.Stripe.Fits(w, h, scale)) want = Material(scale);
            else fill = Design.Alpha(Design.TakenSmall, fill.A);
        }
        if (node.Material != want) node.Material = want;
        return fill;
    }

    private static ShaderMaterial? Material(float scale)
    {
        try
        {
            int key = (int)Math.Round(Design.Stripe.Width * Math.Max(0.5f, scale) * 10f);
            if (_materials.TryGetValue(key, out var m)) return m;
            _shader ??= new Shader { Code = Code };
            m = new ShaderMaterial { Shader = _shader };
            m.SetShaderParameter("light", Design.Taken);
            m.SetShaderParameter("dark", Design.TakenDark);
            m.SetShaderParameter("width", key / 10f);
            _materials[key] = m;
            return m;
        }
        catch { return null; }
    }
}
