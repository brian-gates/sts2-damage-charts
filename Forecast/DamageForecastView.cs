using System;
using Godot;
using STS2_DamageCharts.Charts;
using STS2_DamageCharts.Common;
using STS2_DamageCharts.Overlay;
using STS2_DamageCharts.Share;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Forecast;

// Always-on, draggable incoming-damage readout, mostly one number: the HP the coming enemy turn takes (a min–max range
// when uncertain, "+?" when an intent is hidden; "0 safe" in green). Under it the HP bar: what survives in green,
// guaranteed loss in solid red, the uncertain tail in faint red. Under that a gold chip names what last moved the
// number ("▼6" with the player's class ring and the card or power art), fading after a few seconds or at turn end.
// A turn that could kill you gets a red border; a revive (Fairy, Lizard Tail) is named. Laid out by
// ForecastLayout.Panel; hovering it opens ForecastLedgerView with the whole turn.
internal sealed class DamageForecastView
{
    private readonly OverlayMount _mount;
    private readonly Control _container;
    private readonly Panel _bg;
    private readonly StyleBoxFlat _bgStyle = new();
    private readonly Label _number, _unit, _chipText, _revive;
    private readonly ColorRect _hpTrack, _hpLeft, _hpLoss, _hpLossRange;
    private readonly Control _chip;
    private readonly Panel _ring;
    private readonly StyleBoxFlat _ringStyle = new();
    private readonly TextureRect _ringIcon, _art;

    public float UiScaleMul = 1f;
    public ForecastResult? LastResult { get; private set; }

    private Vector2 _posFrac;
    private bool _posFracInit;
    private readonly PanelDrag _drag = new();   // press anywhere on the panel; a move past 5 px drags it
    private bool _leftLast;

    private Vector2 _vp = new(1920, 1080);
    private float _w = ForecastLayout.PanelW, _h = ForecastLayout.PanelW * 0.5f;
    private float _topInset;

    public DamageForecastView(Node root, Vector2? savedPosFrac)
    {
        var layer = new CanvasLayer { Layer = 129, Name = "Sts2DamageChartsForecast" };
        root.AddChild(layer);
        // Content mounts beneath the game's hover tips so potion/relic/power tips draw over the panel.
        _mount = new OverlayMount(root, layer, "Sts2DamageChartsForecastMount", belowGameUi: true);

        _container = new Control { Name = "Forecast", MouseFilter = Control.MouseFilterEnum.Ignore };
        _mount.Holder.AddChild(_container);

        _bg = new Panel { MouseFilter = Control.MouseFilterEnum.Stop };
        Th.Stylebox(_bg, "panel", _bgStyle);
        _container.AddChild(_bg);

        _number = NewLabel(); _unit = NewLabel(); _revive = NewLabel();
        _hpTrack = NewRect(); _hpLeft = NewRect(); _hpLoss = NewRect(); _hpLossRange = NewRect();   // filled by LayoutHpBar

        _chip = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _container.AddChild(_chip);
        _chipText = UiTheme.MakeLabel(Design.Type.Body, Design.Gold);
        _chip.AddChild(_chipText);
        _ring = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
        Th.Stylebox(_ring, "panel", _ringStyle);
        _chip.AddChild(_ring);
        _ringIcon = NewIcon(_chip);
        _art = NewIcon(_chip);

        if (savedPosFrac.HasValue) { _posFrac = savedPosFrac.Value; _posFracInit = true; }
    }

    private Label NewLabel()
    {
        var l = UiTheme.MakeLabel(Design.Type.Body, Design.Ink);
        l.MouseFilter = Control.MouseFilterEnum.Ignore;
        _container.AddChild(l);
        return l;
    }

    private ColorRect NewRect()
    {
        var r = new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore };
        _container.AddChild(r);
        return r;
    }

    private static TextureRect NewIcon(Control parent)
    {
        var t = new TextureRect
        {
            MouseFilter = Control.MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        };
        parent.AddChild(t);
        return t;
    }

    public bool IsValid() => _mount.IsValid && GodotObject.IsInstanceValid(_container);
    public void Hide() { _mount.Visible = false; }
    public void Dispose() => _mount.Dispose();
    public Vector2 PositionFraction => _posFrac;
    public bool IsDragging => _drag.IsMoving;
    // The panel's drawn rect (viewport coords) while it's showing; the compact chart stacks against it.
    public Rect2? PanelRect => IsValid() && _mount.Visible ? new Rect2(_container.Position, new Vector2(_w, _h)) : null;
    // Docked mode: sit beside the local player's creature (AnchorRect, viewport coords; null = not found,
    // fall back to the saved fraction). A drag that moves the panel turns docking off.
    public bool AnchorToPlayer { get; set; } = true;
    public Rect2? AnchorRect { get; set; }

    public bool IsHovered()
    {
        if (!IsValid() || _drag.IsMoving) return false;
        try
        {
            Vector2 local = _container.GetLocalMousePosition();
            return local.X >= 0 && local.X <= _w && local.Y >= 0 && local.Y <= _h;
        }
        catch { return false; }
    }

    public bool UpdateMouse(bool leftDown)
    {
        if (!IsValid()) return false;
        bool savedNow = false;
        try
        {
            Vector2 global = _container.GetViewport().GetMousePosition();   // viewport coords, like _posFrac * _vp
            Vector2 local = _container.GetLocalMousePosition();
            bool overPanel = _mount.Visible && local.X >= 0 && local.X <= _w && local.Y >= 0 && local.Y <= _h;

            if (leftDown && !_leftLast)
            {
                Vector2 at = _container.Position;   // where the panel is drawn, so the grab point stays put
                _drag.Press(global.X, global.Y, overPanel, overGrip: false, at.X, at.Y, _w, _h, 1f);
            }
            else if (leftDown && _drag.IsActive)
            {
                _drag.Move(global.X, global.Y);
                if (_drag.IsMoving)
                {
                    var (ax, ay) = _drag.DragTopLeft(global.X, global.Y);
                    float yMin = _vp.Y > 0 ? _topInset / _vp.Y : 0f;
                    float x = _vp.X > 0 ? Math.Clamp(ax / _vp.X, 0f, Math.Max(0f, 1f - _w / _vp.X)) : 0f;
                    float y = _vp.Y > 0 ? Math.Clamp(ay / _vp.Y, yMin, Math.Max(yMin, 1f - _h / _vp.Y)) : 0f;
                    _posFrac = new Vector2(x, y);
                }
            }
            else if (!leftDown && _leftLast)
            {
                if (_drag.Release(global.X, global.Y) == PanelRelease.Moved) { savedNow = true; AnchorToPlayer = false; }
            }
            _leftLast = leftDown;
        }
        catch { }
        return savedNow;
    }

    // What the chip shows: the change in the headline loss and who / what caused it, at an opacity (fade).
    internal readonly record struct Chip(int Delta, string? ClassIcon, Color Ring, Texture2D? Art, bool Cover, float Alpha);

    public void Render(ForecastResult r) => Render(r, null);

    public void Render(ForecastResult r, Chip? chip)
    {
        if (!IsValid()) return;
        try
        {
            _mount.Place();
            _mount.Visible = true;
            LastResult = r;
            _vp = _container.GetViewportRect().Size;

            bool showChip = chip is { Alpha: > 0.01f, Delta: not 0 };
            bool revive = r.Revived && r.Revive != null;
            var p = ForecastLayout.Panel(_vp.X, _vp.Y, Math.Clamp(UiScaleMul, 0.5f, 4f), showChip, revive);
            float sc = p.Scale;
            _w = p.Frame.W; _h = p.Frame.H;
            _container.SetSize(new Vector2(_w, _h));
            _bg.SetPosition(Vector2.Zero);
            _bg.SetSize(new Vector2(_w, _h));
            _bgStyle.BgColor = Design.Panel;
            _bgStyle.BorderColor = r.IsLethal ? Design.Taken : Design.Edge;
            _bgStyle.SetBorderWidthAll(r.IsLethal ? Math.Max(2, (int)Math.Round(2 * sc)) : 1);
            _bgStyle.SetCornerRadiusAll((int)Math.Round(Design.Space.S * sc));

            Place(sc);

            // The number: loss (range, "+?"), or "0" + "safe".
            string num = r.IsSafe ? "0" : (r.MinLoss == r.MaxLoss ? r.MinLoss.ToString() : $"{r.MinLoss}–{r.MaxLoss}") + (r.HasHidden ? " +?" : "");
            var numColor = r.IsSafe ? Design.Healed : Design.TakenText;
            SetLabel(_number, p.Number, num, Design.Type.Display, numColor, GameAssets.NumericFont ?? GameAssets.KreonBold, sc);
            SetLabel(_unit, p.Unit, r.IsSafe ? "safe" : "HP", Design.Type.Heading, r.IsSafe ? Design.Healed : Design.Muted, GameAssets.KreonBold, sc);

            LayoutHpBar(r, p.Bar, sc);

            _chip.Visible = showChip;
            if (showChip && chip is { } c)
            {
                _chip.Modulate = Design.Alpha(Colors.White, c.Alpha);
                // ▼ the loss went down (good), ▲ it went up; gold either way, the arrow carries the direction.
                SetLabel(_chipText, p.ChipText, c.Delta < 0 ? $"▼{-c.Delta}" : $"▲{c.Delta}", Design.Type.Body, Design.Gold, GameAssets.KreonBold, sc);
                var tex = c.ClassIcon != null ? GameAssets.Texture(c.ClassIcon) : null;
                float ringW = Math.Max(1.5f, p.ChipRing.W * 0.09f);
                _ringStyle.BgColor = tex != null ? Design.Inset : c.Ring;
                _ringStyle.BorderColor = c.Ring;
                _ringStyle.SetBorderWidthAll((int)Math.Ceiling(ringW));
                _ringStyle.SetCornerRadiusAll((int)Math.Round(p.ChipRing.W * 0.5f));
                Put(_ring, p.ChipRing);
                _ringIcon.Visible = tex != null;
                _ringIcon.Texture = tex;
                float inset = ringW + p.ChipRing.W * 0.04f;
                _ringIcon.SetPosition(new Vector2(p.ChipRing.X + inset, p.ChipRing.Y + inset));
                _ringIcon.SetSize(new Vector2(p.ChipRing.W - 2f * inset, p.ChipRing.H - 2f * inset));
                _art.Visible = c.Art != null;
                _art.Texture = c.Art;
                _art.StretchMode = c.Cover ? TextureRect.StretchModeEnum.KeepAspectCovered : TextureRect.StretchModeEnum.KeepAspectCentered;
                Put(_art, p.ChipArt);
            }

            _revive.Visible = revive;
            if (revive) SetLabel(_revive, p.Revive, $"{r.Revive} revives you", Design.Type.Small, Design.Gold, null, sc);
        }
        catch (Exception ex) { ErrorLog.Once("forecast render", ex); }
    }

    // Docked beside the player's hitbox, else the saved spot; below the relic row and inside the window.
    private void Place(float sc)
    {
        float inset = RelicRow.TopInset(_container, _vp);
        _topInset = inset;
        float margin = ForecastLayout.Margin * sc;
        if (!_posFracInit)
        {
            _posFrac = new Vector2(_vp.X > 0 ? margin / _vp.X : 0.02f, _vp.Y > 0 ? Math.Max(margin, inset) / _vp.Y : 0.02f);
            _posFracInit = true;
        }
        if (AnchorToPlayer && !_drag.IsMoving && AnchorRect is Rect2 hb && _vp.X > 0 && _vp.Y > 0)
        {
            // Left of the player's hitbox, bottom-aligned with it (the HP bar sits just below); flip to the right
            // if the player stands too close to the left edge. Kept as the fraction so a drag starts from here.
            float gap = Design.Space.L * sc;
            float ax = hb.Position.X - gap - _w;
            if (ax < margin) ax = hb.End.X + gap;
            _posFrac = new Vector2(ax / _vp.X, (hb.End.Y - _h) / _vp.Y);
        }
        float px = Math.Clamp(_posFrac.X * _vp.X, 0f, Math.Max(0f, _vp.X - _w));
        float py = Math.Clamp(_posFrac.Y * _vp.Y, inset, Math.Max(inset, _vp.Y - _h));
        _container.SetPosition(new Vector2(px, py));
    }

    private static void Put(Control c, Box b)
    {
        c.SetPosition(new Vector2(b.X, b.Y));
        c.SetSize(new Vector2(b.W, b.H));
    }

    private static void SetLabel(Label l, Box b, string text, int size, Color color, Font? font, float sc)
    {
        UiTheme.Apply(l, (int)Math.Round(ForecastLayout.Px(size, sc)), color, font);
        if (l.Text != text) l.Text = text;
        l.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        l.ClipText = true;
        l.VerticalAlignment = VerticalAlignment.Center;
        Put(l, b);
        l.Visible = true;
    }

    // Scaled to max HP like the game's health bar: what survives the worst case, then the uncertain tail, then the
    // guaranteed loss ending at current HP.
    private void LayoutHpBar(ForecastResult r, Box bar, float sc)
    {
        Put(_hpTrack, bar);
        _hpTrack.Color = Design.HpTrack;
        float max = Math.Max(1, Math.Max(r.MaxHp, r.HpBeforeLoss));
        float Px(int hp) => bar.W * Math.Clamp(hp, 0, (int)max) / max;
        int cur = Math.Max(0, r.HpBeforeLoss);
        int certain = Math.Min(cur, Math.Max(0, r.MinLoss));
        int worst = Math.Min(cur, Math.Max(0, r.MaxLoss));
        float leftW = Px(cur - worst), certainW = Px(cur) - Px(cur - certain), rangeW = Px(cur - certain) - Px(cur - worst);
        Segment(_hpLeft, Design.Healed, bar.X, bar.Y, leftW, bar.H, sc);
        Segment(_hpLossRange, Design.Alpha(Design.Taken, 0.35f), bar.X + leftW, bar.Y, rangeW, bar.H, sc);
        Segment(_hpLoss, Design.Taken, bar.X + leftW + rangeW, bar.Y, certainW, bar.H, sc);
    }

    private static void Segment(ColorRect r, Color fill, float x, float y, float w, float h, float sc)
    {
        r.Color = TakenFill.Paint(r, fill, w, h, sc);
        r.SetPosition(new Vector2(x, y));
        r.SetSize(new Vector2(w, h));
        r.Visible = w > 0.5f;
    }
}
