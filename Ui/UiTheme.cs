using System;
using System.Collections.Generic;
using Godot;
using STS2_DamageCharts.Common;
using STS2_DamageCharts.Forecast;

namespace STS2_DamageCharts.Ui;

// Shared visual styling that matches STS2's own look (StsColors palette + game font + outlines),
// plus a resolution scale helper, so the overlay reads as native and adapts to any window size.
internal static class UiTheme
{
    // StsColors-matching palette: names for Design tokens (Ui/Design.cs holds every colour value).
    public static readonly Color Cream = Design.Ink;         // primary text
    public static readonly Color Gold = Design.Gold;         // headers / highlights
    public static readonly Color BrandGold = Design.BrandGold; // the mod's brand gold (the Share button's face)
    public static readonly Color Red = Design.Taken;         // taken / incoming
    public static readonly Color Saved = Design.Seats[0];    // HP a Buffer saved (StsColors blue), set apart from taken red
    public static readonly Color Gray = Design.Gray;
    public static readonly Color Border = Design.Border;
    public static readonly Color Outline = Design.Outline;

    // Seat palette: only for a character with no class colour (Design.Class).
    public static readonly Color[] Players = Design.Seats;

    public static float Scale(Vector2 viewport)
    {
        float s = viewport.Y > 0 ? viewport.Y / 1080f : 1f;
        return Math.Clamp(s, 0.75f, 2.0f);
    }

    // --- Game font (GameAssets' Kreon when native_visuals is on, else lifted once from a live game label,
    //     else the default font) ---
    private static Font? _font;
    private static bool _resolved;

    public static void EnsureFont(Node? sceneRoot)
    {
        if (_resolved || sceneRoot == null) return;
        // native_visuals: load the game's own Kreon straight from its pack; else lift it live as before.
        var native = GameAssets.KreonRegular;
        if (native != null) { _font = native; _resolved = true; return; }
        try
        {
            var rtl = FindFirst<RichTextLabel>(sceneRoot);
            if (rtl != null) _font = rtl.GetThemeDefaultFont();
            if (_font == null)
            {
                var lbl = FindFirst<Label>(sceneRoot);
                if (lbl != null) _font = lbl.GetThemeDefaultFont();
            }
        }
        catch { }
        if (_font == null) { try { _font = ThemeDB.FallbackFont; } catch { } }
        if (_font != null) _resolved = true; // lock in once we have a font
    }


    public static Label MakeLabel(int fontSize, Color color)
    {
        var lbl = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        Apply(lbl, fontSize, color);
        return lbl;
    }

    // Each property is written once with its final value: callers pass any font/outline they want instead
    // of overriding after Apply, which made the value flip every frame and re-shape the text (issue #31).
    // The font Apply uses when the caller passes none (null until one is found).
    public static Font? DefaultFont => _font;

    public static void Apply(Label lbl, int fontSize, Color color, Font? font = null, Color? outlineColor = null, int? outlineSize = null)
    {
        var f = font ?? _font;
        if (f != null) Th.Font(lbl, "font", f);
        Th.FontSize(lbl, "font_size", Math.Max(1, fontSize));
        Th.Color(lbl, "font_color", color);
        Th.Color(lbl, "font_outline_color", outlineColor ?? Outline);
        Th.Const(lbl, "outline_size", Math.Max(0, outlineSize ?? 4));
    }

    // For a RichTextLabel driven by BBCode [color] tags, so a single line can mix per-value colors.
    public static void Apply(RichTextLabel rtl, int fontSize, Color defaultColor, Font? font = null, Color? outlineColor = null, int? outlineSize = null)
    {
        var f = font ?? _font;
        if (f != null) Th.Font(rtl, "normal_font", f);
        Th.FontSize(rtl, "normal_font_size", Math.Max(1, fontSize));
        Th.Color(rtl, "default_color", defaultColor);
        Th.Color(rtl, "font_outline_color", outlineColor ?? Outline);
        Th.Const(rtl, "outline_size", Math.Max(0, outlineSize ?? 4));
    }

    private static T? FindFirst<T>(Node start) where T : Node
    {
        try
        {
            if (start is T t) return t;
            foreach (var c in start.GetChildren())
            {
                var r = FindFirst<T>(c);
                if (r != null) return r;
            }
        }
        catch { }
        return null;
    }
}
