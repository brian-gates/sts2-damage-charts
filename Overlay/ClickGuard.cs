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

    // Whether the game acts on a click on the hovered control. `chain` is the hovered control, then its Control
    // ancestors, in the order Godot hands a click up: a Pass control hands it on, a Stop control keeps it, an
    // Ignore control never sees it. The game acts on it only if a control that reacts to clicks (a button,
    // NClickableControl, its own _GuiInput or a gui_input handler) sees it on that way. A Stop control that does
    // nothing with it is not the game's click: every combat room has a full-screen Stop
    // BackCombatVfxContainer over our panels in GUI order, and counting it killed every press on them in 1.8.0
    // and 1.8.1 (drag, left click, right-click toggle). Game screens with Stop backdrops (map, deck, menus)
    // hide our panels anyway (IsBlockingUiOpen).
    public static bool GameTakes(IEnumerable<GuiLink> chain)
    {
        foreach (var l in chain)
        {
            if (l.Filter == MouseStop.Ignore) continue;
            if (l.Clickable) return true;
            if (l.Filter == MouseStop.Stop) return false;   // kept here, by a control that does nothing with it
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
