using Xunit;
using STS2_DamageCharts.Overlay;

public class PanelDragTests
{
    private static PanelDrag PressAt(float x, float y, bool overPanel = true, bool overGrip = false)
    {
        var d = new PanelDrag();
        d.Press(x, y, overPanel, overGrip, panelX: 100f, panelY: 200f, panelW: 200f, panelH: 100f, scale: 1f);
        return d;
    }

    [Fact]
    public void PressAnywhere_ThenMoveBeyondThreshold_Drags()
    {
        var d = PressAt(250f, 280f);              // the body, well below any header strip
        Assert.False(d.IsMoving);
        d.Move(253f, 283f);                       // ~4.2 px: still a potential click
        Assert.False(d.IsMoving);
        d.Move(260f, 280f);                       // 10 px: a drag
        Assert.True(d.IsMoving);
        var (x, y) = d.DragTopLeft(260f, 280f);   // the panel follows the cursor from where it was grabbed
        Assert.Equal((110f, 200f), (x, y));
        Assert.Equal(PanelRelease.Moved, d.Release(260f, 280f));
        Assert.False(d.IsActive);
    }

    [Fact]
    public void PressAndReleaseWithinThreshold_Clicks()
    {
        var d = PressAt(250f, 280f);
        d.Move(252f, 283f);
        Assert.Equal(PanelRelease.Click, d.Release(253f, 284f));
        Assert.False(d.IsMoving);
    }

    [Fact]
    public void ReleaseFarAwayWithoutMoveEvents_IsADragNotAClick()
    {
        var d = PressAt(250f, 280f);
        Assert.Equal(PanelRelease.Moved, d.Release(270f, 280f));
    }

    [Fact]
    public void PressOffPanel_DoesNothing()
    {
        var d = PressAt(10f, 10f, overPanel: false);
        d.Move(100f, 100f);
        Assert.False(d.IsActive);
        Assert.Equal(PanelRelease.None, d.Release(100f, 100f));
    }

    [Fact]
    public void PressOnGrip_ResizesAndNeverClicks()
    {
        var d = PressAt(295f, 295f, overGrip: true);
        Assert.True(d.IsResizing);
        Assert.False(d.IsMoving);
        Assert.Equal(PanelRelease.Resized, d.Release(295f, 295f));   // no movement still isn't a click

        d = PressAt(295f, 295f, overGrip: true);
        d.Move(400f, 400f);
        Assert.False(d.IsMoving);                                    // a grip press never moves the panel
        Assert.Equal(PanelRelease.Resized, d.Release(400f, 400f));
    }

    [Fact]
    public void ResizeScale_FollowsTheDiagonal()
    {
        var d = PressAt(300f, 300f, overGrip: true);   // bottom-right corner of the 200x100 panel
        Assert.Equal(1f, d.ResizeScale(300f, 300f), 3);
        Assert.Equal(1.5f, d.ResizeScale(400f, 350f), 3);  // corner dragged to 1.5x the size
        Assert.Equal(0.5f, d.ResizeScale(200f, 250f), 3);  // unclamped here; ChartScale clamps
    }

    // The in-combat panel: a left click opens combat stats, a drag moves it. The threshold scales with the panel.
    [Theory]
    [InlineData(1f)]
    [InlineData(2f)]
    public void TheClickThresholdScalesWithThePanel(float scale)
    {
        float t = PanelDrag.MoveThreshold * scale;
        var d = new PanelDrag();
        d.Press(250f, 280f, true, false, 100f, 200f, 200f, 100f, 1f, scale);
        d.Move(250f + t - 0.5f, 280f);              // just under the threshold: still a click
        Assert.False(d.IsMoving);
        Assert.Equal(PanelRelease.Click, d.Release(250f + t - 0.5f, 280f));

        d.Press(250f, 280f, true, false, 100f, 200f, 200f, 100f, 1f, scale);
        d.Move(250f + t + 0.5f, 280f);              // past it: a drag, and a drag never clicks
        Assert.True(d.IsMoving);
        d.Move(250f, 280f);                          // even back where it started
        Assert.Equal(PanelRelease.Moved, d.Release(250f, 280f));
    }

    [Fact]
    public void AQuickFlickPastTheThresholdIsADragNotAClick()
    {
        var d = new PanelDrag();
        d.Press(250f, 280f, true, false, 100f, 200f, 200f, 100f, 1f, 1.5f);
        Assert.Equal(PanelRelease.Moved, d.Release(260f, 280f));   // no Move poll in between
    }

    [Fact]
    public void AScaleUnderOneKeepsTheBaseThreshold()
    {
        var d = new PanelDrag();
        d.Press(250f, 280f, true, false, 100f, 200f, 200f, 100f, 1f, 0.75f);
        Assert.Equal(PanelRelease.Click, d.Release(250f + PanelDrag.MoveThreshold - 0.5f, 280f));
    }

    // ----- Only clicks the game didn't take (a potion's Drink / Discard popup over the panel, etc.) -----

    [Fact]
    public void APressWithAGameControlHoveredIsIgnored()
    {
        Assert.False(ClickGuard.Owns(true, HoverOwner.Game));
        Assert.True(ClickGuard.Owns(true, HoverOwner.Ours));
        Assert.True(ClickGuard.Owns(true, HoverOwner.None));
        Assert.False(ClickGuard.Owns(false, HoverOwner.Ours));
        Assert.False(ClickGuard.Owns(false, HoverOwner.None));
    }

    // ----- What counts as the game taking the click (hovered control first, then its ancestors) -----

    private static GuiLink L(MouseStop f, bool clickable = false) => new(clickable, f);

    [Fact]
    public void ThePotionPopupsButtonTakesTheClick()
    {
        // Drink button (a clickable that stops the mouse) inside the popup.
        Assert.True(ClickGuard.GameTakes(new[] { L(MouseStop.Stop, clickable: true), L(MouseStop.Pass) }));
        // A Pass child of a button: the click goes up to the button.
        Assert.True(ClickGuard.GameTakes(new[] { L(MouseStop.Pass), L(MouseStop.Pass, clickable: true) }));
    }

    [Fact]
    public void AStopControlThatDoesNothingDoesNotTakeTheClick()
    {
        // BackCombatVfxContainer (full-screen, Stop, not clickable) < NCombatSceneContainer (Ignore) < NCombatRoom (Stop).
        Assert.False(ClickGuard.GameTakes(new[] { L(MouseStop.Stop), L(MouseStop.Ignore), L(MouseStop.Stop), L(MouseStop.Stop) }));
        // The click stops there: a clickable further up never sees it.
        Assert.False(ClickGuard.GameTakes(new[] { L(MouseStop.Stop), L(MouseStop.Pass, clickable: true) }));
    }

    [Fact]
    public void AFullScreenPassLayerOverThePanelTakesNothing()
    {
        // Co-op's layer over the combat screen: Pass all the way up, no clickable. The panel keeps its clicks.
        Assert.False(ClickGuard.GameTakes(new[] { L(MouseStop.Pass), L(MouseStop.Pass), L(MouseStop.Ignore) }));
        Assert.False(ClickGuard.GameTakes(System.Array.Empty<GuiLink>()));
    }

    [Fact]
    public void AnIgnoredClickableNeverSeesTheClick()
    {
        Assert.False(ClickGuard.GameTakes(new[] { L(MouseStop.Pass), L(MouseStop.Ignore, clickable: true) }));
    }

    // The 1.8.0/1.8.1 bug: the combat room's BackCombatVfxContainer is hovered over the panel. Every press path
    // (drag, left click for combat stats, right-click toggle) must still work there.
    private static HoverOwner OverVfxContainer() =>
        ClickGuard.GameTakes(new[] { L(MouseStop.Stop), L(MouseStop.Ignore), L(MouseStop.Stop) }) ? HoverOwner.Game : HoverOwner.None;

    [Fact]
    public void UnderTheCombatVfxContainerThePanelDrags()
    {
        var d = new PanelDrag();
        d.Press(250f, 280f, ClickGuard.Owns(true, OverVfxContainer()), false, 100f, 200f, 200f, 100f, 1f);
        d.Move(300f, 300f);
        Assert.True(d.IsMoving);
        Assert.Equal(PanelRelease.Moved, d.Release(300f, 300f, ClickGuard.Owns(true, OverVfxContainer())));
    }

    [Fact]
    public void UnderTheCombatVfxContainerALeftClickOpensStats()
    {
        var d = new PanelDrag();
        d.Press(250f, 280f, ClickGuard.Owns(true, OverVfxContainer()), false, 100f, 200f, 200f, 100f, 1f);
        Assert.Equal(PanelRelease.Click, d.Release(250f, 280f, ClickGuard.Owns(true, OverVfxContainer())));
    }

    [Fact]
    public void UnderTheCombatVfxContainerARightClickToggles()
    {
        var r = new GuardedClick();
        Assert.False(r.Update(true, true, OverVfxContainer()));
        Assert.True(r.Update(false, true, OverVfxContainer()));
    }

    [Fact]
    public void ThePotionPopupStillBlocksAllThree()
    {
        var popup = ClickGuard.GameTakes(new[] { L(MouseStop.Stop, clickable: true) }) ? HoverOwner.Game : HoverOwner.None;
        Assert.Equal(HoverOwner.Game, popup);
        var d = new PanelDrag();
        d.Press(250f, 280f, ClickGuard.Owns(true, popup), false, 100f, 200f, 200f, 100f, 1f);
        d.Move(300f, 300f);
        Assert.False(d.IsMoving);
        Assert.Equal(PanelRelease.None, d.Release(250f, 280f, ClickGuard.Owns(true, popup)));
        var r = new GuardedClick();
        Assert.False(r.Update(true, true, popup));
        Assert.False(r.Update(false, true, popup));
    }

    [Fact]
    public void APassLayerOverThePanelLetsItClickAndDrag()
    {
        var d = new PanelDrag();
        var owner = ClickGuard.GameTakes(new[] { L(MouseStop.Pass) }) ? HoverOwner.Game : HoverOwner.None;
        d.Press(250f, 280f, ClickGuard.Owns(true, owner), false, 100f, 200f, 200f, 100f, 1f);
        Assert.Equal(PanelRelease.Click, d.Release(250f, 280f, ClickGuard.Owns(true, owner)));
        d.Press(250f, 280f, ClickGuard.Owns(true, owner), false, 100f, 200f, 200f, 100f, 1f);
        d.Move(300f, 300f);
        Assert.True(d.IsMoving);
    }

    [Fact]
    public void ADrinkClickOverThePanelNeitherClicksNorDrags()
    {
        var d = new PanelDrag();
        bool ours = ClickGuard.Owns(true, HoverOwner.Game);   // the popup's button is under the cursor
        d.Press(250f, 280f, ours, false, 100f, 200f, 200f, 100f, 1f);
        d.Move(300f, 300f);
        Assert.False(d.IsMoving);
        Assert.Equal(PanelRelease.None, d.Release(250f, 280f, true));
    }

    [Fact]
    public void APressElsewhereReleasedOnThePanelIsIgnored()
    {
        var d = new PanelDrag();
        d.Press(10f, 10f, false, false, 100f, 200f, 200f, 100f, 1f);
        Assert.Equal(PanelRelease.None, d.Release(250f, 280f, true));
    }

    [Fact]
    public void APressOnThePanelReleasedOffItIsNotAClick()
    {
        var d = new PanelDrag();
        d.Press(250f, 280f, true, false, 100f, 200f, 200f, 100f, 1f);
        Assert.Equal(PanelRelease.None, d.Release(251f, 280f, false));   // a popup opened under the release
        d.Press(250f, 280f, true, false, 100f, 200f, 200f, 100f, 1f);
        Assert.Equal(PanelRelease.Click, d.Release(251f, 280f, true));
    }

    [Fact]
    public void ADrinkClickNeverResizes()
    {
        var d = new PanelDrag();
        d.Press(295f, 295f, ClickGuard.Owns(true, HoverOwner.Game), true, 100f, 200f, 200f, 100f, 1f);
        Assert.False(d.IsResizing);
    }

    [Fact]
    public void TheRightClickToggleNeedsAnOwnedPressAndRelease()
    {
        var r = new GuardedClick();
        // Ours, press and release on the panel: fires once, on the release.
        Assert.False(r.Update(true, true, HoverOwner.Ours));
        Assert.True(r.Update(false, true, HoverOwner.Ours));
        // The game's popup under the press: never fires, even if the release is ours.
        Assert.False(r.Update(true, true, HoverOwner.Game));
        Assert.False(r.Update(false, true, HoverOwner.Ours));
        // Pressed elsewhere, released on the panel.
        Assert.False(r.Update(true, false, HoverOwner.None));
        Assert.False(r.Update(false, true, HoverOwner.Ours));
        // Pressed on the panel, a game control under the release.
        Assert.False(r.Update(true, true, HoverOwner.Ours));
        Assert.False(r.Update(false, true, HoverOwner.Game));
        // Held: no repeat.
        Assert.False(r.Update(true, true, HoverOwner.Ours));
        Assert.False(r.Update(true, true, HoverOwner.Ours));
        Assert.True(r.Update(false, true, HoverOwner.Ours));
    }
}


