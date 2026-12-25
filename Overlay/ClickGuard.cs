using System.Collections.Generic;

namespace STS2_DamageCharts.Overlay;

// Who owns the GUI control under the cursor: nothing, one of our panels, or the game (a potion's Drink /
// Discard popup, card selection, the map, the pause menu, the deck view, a tip with buttons...).
internal enum HoverOwner { None, Ours, Game }

// Pure (unit-tested): whether a poll-based mouse press or release is ours to act on. The game handles its own
// clicks through GUI input, which our polling can't see, so a press counts only when the cursor is over our
// panel and the control under it is ours (or nothing). The release must land on the panel too.
internal static class ClickGuard
{
    public static bool Owns(bool overPanel, HoverOwner hovered) => overPanel && hovered != HoverOwner.Game;

    // Whether the game takes a click on the hovered control. `chain` is the hovered control, then its Control
    // ancestors, in the order Godot hands a click up: a Stop control keeps it, a Pass control handles it and hands
    // it on, an Ignore control never sees it. So the game took it when a Stop control is met, or a clickable
    // (a button, NClickableControl) sees it on the way. A full-screen Pass layer over us (co-op's) with no
    // clickable above it takes nothing, and must not swallow our panel's clicks (1.8.1 bug).
    public static bool GameTakes(IEnumerable<GuiLink> chain)
    {
        foreach (var l in chain)
        {
            if (l.Filter == MouseStop.Ignore) continue;
            if (l.Clickable || l.Filter == MouseStop.Stop) return true;
        }
        return false;
    }
}

// Godot's Control.MouseFilter, mirrored so the rule above stays testable without Godot.
internal enum MouseStop { Stop, Pass, Ignore }

// One control on the hovered control's way up: whether it acts on clicks, and its mouse filter.
internal readonly record struct GuiLink(bool Clickable, MouseStop Filter);

// A press/release pair (the right-click toggle): it fires on a release that we own, after a press we owned.
// A press the game took (or one off the panel) never fires, whatever the release does.
internal sealed class GuardedClick
{
    private bool _down, _ownedPress;

    public bool Update(bool down, bool overPanel, HoverOwner hovered)
    {
        bool fired = false;
        if (down && !_down) _ownedPress = ClickGuard.Owns(overPanel, hovered);
        else if (!down && _down) { fired = _ownedPress && ClickGuard.Owns(overPanel, hovered); _ownedPress = false; }
        _down = down;
        return fired;
    }
}
