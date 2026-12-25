using System;
using System.Collections.Generic;
using Godot;
using STS2_DamageCharts.Common;

namespace STS2_DamageCharts.Overlay;

internal static class GuiOwner
{
    // The owner of the control under the mouse: Ours when it sits under one of `holders` (our mounts' holders),
    // Game when the game takes a click there (ClickGuard.GameTakes: a Stop control or a clickable on the click's
    // way up), else None. Our panels' backgrounds stop the mouse, so over our panel the hovered control is ours
    // unless something of the game's is drawn over it; a Pass layer that takes no clicks (co-op adds one) is None.
    public static HoverOwner Of(Control anchor, params Control?[] holders)
    {
        try
        {
            var hovered = anchor.GetViewport()?.GuiGetHoveredControl();
            if (hovered == null) return HoverOwner.None;
            foreach (var h in holders)
                if (h != null && GodotObject.IsInstanceValid(h) && (hovered == h || h.IsAncestorOf(hovered))) return HoverOwner.Ours;
            if (ClickGuard.GameTakes(Chain(hovered))) return HoverOwner.Game;
            if (_passedThrough.Add(hovered.GetInstanceId()) && _passedThrough.Count <= 20)
                ErrorLog.NoteOnce("click guard: game control over a panel takes no clicks, panel keeps them: " + Describe(hovered));
            return HoverOwner.None;
        }
        catch { return HoverOwner.None; }
    }

    // A press over a panel the game took: say once per control what it was, so a wrong refusal can be traced.
    public static void NoteRefused(Control anchor)
    {
        try
        {
            var hovered = anchor.GetViewport()?.GuiGetHoveredControl();
            if (hovered != null && _refused.Add(hovered.GetInstanceId()) && _refused.Count <= 20)
                ErrorLog.NoteOnce("click guard: press over a panel left to the game: " + Describe(hovered));
        }
        catch { }
    }

    private static IEnumerable<GuiLink> Chain(Control hovered)
    {
        for (Node? n = hovered; n is Control c; n = c.GetParent())
            yield return new GuiLink(IsClickable(c), c.MouseFilter switch
            {
                Control.MouseFilterEnum.Pass => MouseStop.Pass,
                Control.MouseFilterEnum.Ignore => MouseStop.Ignore,
                _ => MouseStop.Stop,
            });
    }

    // Logged once per control (by instance), at most 20 each, before any string is built.
    private static readonly HashSet<ulong> _passedThrough = new(), _refused = new();
    private static readonly Dictionary<Type, bool> _clickable = new();

    // A control that acts on clicks: a button, one of the game's NClickableControl (by name, so no game type is
    // bound at compile time), a game type with its own _GuiInput, or one with a gui_input handler connected
    // (a dismiss backdrop, a map node...).
    private static bool IsClickable(Control c)
    {
        if (c is BaseButton) return true;
        var t = c.GetType();
        if (!_clickable.TryGetValue(t, out var v))
        {
            v = false;
            for (var b = t; b != null && b != typeof(Control); b = b.BaseType)
                if (b.Name == "NClickableControl") { v = true; break; }
            if (!v)
            {
                var m = t.GetMethod("_GuiInput", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                    | System.Reflection.BindingFlags.NonPublic, null, new[] { typeof(InputEvent) }, null);
                v = m != null && m.DeclaringType != null && m.DeclaringType.Assembly != typeof(Control).Assembly;
            }
            _clickable[t] = v;
        }
        if (v) return true;
        try { return c.GetSignalConnectionList(Control.SignalName.GuiInput).Count > 0; } catch { return false; }
    }

    private static string Describe(Control c)
    {
        var parts = new List<string>();
        for (Node? n = c; n is Control k && parts.Count < 6; n = k.GetParent())
            parts.Add($"{k.GetType().Name}'{k.Name}'({k.MouseFilter}{(IsClickable(k) ? ",clickable" : "")})");
        return string.Join(" < ", parts) + $" rect={c.GetGlobalRect()}";   // logged once per control, so rect may vary
    }
}
