using Godot;

namespace STS2_DamageCharts.Overlay;

internal static class GuiOwner
{
    // The owner of the control under the mouse: Ours when it sits under one of `holders` (our mounts' holders),
    // None when nothing is hovered, else Game. Our panels' backgrounds stop the mouse, so over our panel the
    // hovered control is ours unless a game popup is drawn over it.
    public static HoverOwner Of(Control anchor, params Control?[] holders)
    {
        try
        {
            var hovered = anchor.GetViewport()?.GuiGetHoveredControl();
            if (hovered == null) return HoverOwner.None;
            foreach (var h in holders)
                if (h != null && GodotObject.IsInstanceValid(h) && (hovered == h || h.IsAncestorOf(hovered))) return HoverOwner.Ours;
            return HoverOwner.Game;
        }
        catch { return HoverOwner.None; }
    }
}
