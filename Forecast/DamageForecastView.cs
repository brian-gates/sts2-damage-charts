using System;
using Godot;
using STS2_DamageCharts.Charts;
using STS2_DamageCharts.Common;
using STS2_DamageCharts.Overlay;
using STS2_DamageCharts.Share;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Forecast;

// Always-on, draggable incoming-damage readout, mostly one number: the HP the coming enemy turn takes (a min–max range
// when uncertain, "+?" when an intent is hidden; a green heart when nothing can be lost). Under it the HP bar: what survives in green,
// guaranteed loss in solid red, the uncertain tail in faint red. Under that a gold chip names what last moved the
// number ("▼6" with the player's class ring and the card or power art), fading after a few seconds or at turn end.
// A turn that could kill you gets a red border; a revive (Fairy, Lizard Tail) is named.
//
// It is also the in-combat panel's frame (option B): with the round chart on, the panel widens and the chart
// (DamageChartView in embedded mode, drawn over this frame) takes the right-hand column, ending with the coming enemy
// turn; the HP bar runs under both. With the forecast off it frames the chart alone. Laid out by ForecastLayout.Combat;
// hovering the forecast column (or the chart's forecast column) opens ForecastLedgerView with the whole turn.
internal sealed class DamageForecastView
{
    private readonly OverlayMount _mount;
    private readonly Control _container;
    private readonly Panel _bg;
    private readonly Label _number, _unit, _range, _chipText, _revive;
    private readonly ColorRect _hpTrack, _hpLeft, _hpLoss, _hpLossRange;
    private readonly Control _chip;
    private readonly Panel _ring;
    private readonly StyleBoxFlat _ringStyle = new();
    private readonly TextureRect _ringIcon, _art;

    public float UiScaleMul = 1f;
    public ForecastResult? LastResult { get; private set; }
    // The round chart's column (config show_bars, compact style) and how many player rows it has.
    public bool ShowChart { get; set; }
    public int ChartPlayers { get; set; } = 1;
    // The last plan drawn and where the panel is (viewport): the embedded chart draws into Plan.Chart from here.
    public CombatPanelPlan Plan { get; private set; }
    public Vector2 Origin => IsValid() ? _container.Position : Vector2.Zero;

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

        _bg = PanelFrame.Make();
        _container.AddChild(_bg);

        _number = NewLabel(); _unit = NewLabel(); _range = NewLabel(); _revive = NewLabel();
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

        // A safe turn: the game's HP heart recoloured to Healed (its shading kept), else a drawn heart in Healed.
        _heart = NewIcon(_container);
        _heart.Material = HeartTint();
        _heartShape = new Polygon2D { Color = Design.Healed, Visible = false };
        _container.AddChild(_heartShape);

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

    private readonly TextureRect _heart;
    private readonly Polygon2D _heartShape;
    private static ShaderMaterial? _heartTint;

    // Recolours the (red) top-bar heart to Design.Healed: each pixel's brightest channel scales the tint, so the art's
    // shading and outline survive the colour change.
    private static ShaderMaterial? HeartTint()
    {
        try
        {
            if (_heartTint != null) return _heartTint;
            var sh = new Shader
            {
                Code = "shader_type canvas_item;\nuniform vec4 tint : source_color;\n" +
                       "void fragment() { vec4 t = texture(TEXTURE, UV); float v = max(t.r, max(t.g, t.b));" +
                       " COLOR = vec4(tint.rgb * v, t.a * tint.a); }",
            };
            _heartTint = new ShaderMaterial { Shader = sh };
            _heartTint.SetShaderParameter("tint", Design.Healed);
            return _heartTint;
        }
        catch { return null; }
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

    // Over the forecast part of the panel (not the chart column, whose past rounds have their own cards).
    public bool IsHovered()
    {
        if (!IsValid() || _drag.IsMoving || !_mount.Visible || !Plan.HasForecast) return false;
        try
        {
            Vector2 local = _container.GetLocalMousePosition();
            bool over = local.X >= 0 && local.X <= _w && local.Y >= 0 && local.Y <= _h;
            var c = Plan.Chart;
            bool overChart = Plan.HasChart && local.X >= c.X && local.X <= c.Right && local.Y >= c.Y && local.Y <= c.Bottom;
            return over && !overChart;
        }
        catch { return false; }
    }

    // A right-click released over the panel (combat_panel's in-game toggle); poll once a tick. Right-click because
    // a left click anywhere on the panel opens combat stats and a left drag moves it.
    // Press and release both on the panel with no game control over it (ClickGuard), so a right-click the game
    // handled (a potion's popup over us) never toggles.
    private readonly GuardedClick _right = new();
    private bool _rightLast;
    private static bool _notedPressOff;
    public bool TakeRightClick(bool rightDown)
    {
        try
        {
            bool over = false;
            if (IsValid() && _mount.Visible && !_drag.IsActive)
            {
                var m = _container.GetLocalMousePosition();
                over = m.X >= 0 && m.X <= _w && m.Y >= 0 && m.Y <= _h;
            }
            // The owner matters only on a press or release edge: look it up then, not every tick.
            bool edge = rightDown != _rightLast;
            _rightLast = rightDown;
            var owner = over && edge ? Hovered() : HoverOwner.None;
            if (edge && over && owner == HoverOwner.Game && rightDown) GuiOwner.NoteRefused(_container);
            return _right.Update(rightDown, over, owner);
        }
        catch { return false; }
    }

    // Our holders: this panel's, and the embedded chart's (drawn in the same frame).
    public Control? ChartHolder;
    private HoverOwner Hovered() => GuiOwner.Of(_container, _mount.Holder, ChartHolder);

    // A left click (press and release without a drag) on the panel: the caller toggles combat stats.
    private bool _clicked;
    public bool TakeClick() { var c = _clicked; _clicked = false; return c; }

    public bool UpdateMouse(bool leftDown)
    {
        if (!IsValid()) return false;
        bool savedNow = false;
        try
        {
            Vector2 global = _container.GetViewport().GetMousePosition();   // viewport coords, like _posFrac * _vp
            Vector2 local = _container.GetLocalMousePosition();
            bool overPanel = _mount.Visible && (Plan.Frame.W > 0f ? ForecastLayout.OpensStats(Plan, local.X, local.Y)
                : local.X >= 0 && local.X <= _w && local.Y >= 0 && local.Y <= _h);

            if (leftDown && !_leftLast)
            {
                Vector2 at = _container.Position;   // where the panel is drawn, so the grab point stays put
                // Past PanelDrag's threshold (scaled with the panel) it's a move; released before that, a click.
                // Only a press the game didn't take: no popup (Drink / Discard, card selection, the map...) over us.
                var owner = overPanel ? Hovered() : HoverOwner.None;
                bool ours = ClickGuard.Owns(overPanel, owner);
                if (overPanel) Common.ErrorLog.NoteOnce($"forecast panel: first press over it, owner {owner}");
                else if (!_notedPressOff)
                {
                    _notedPressOff = true;   // once: the message varies with the cursor, so NoteOnce alone won't dedupe it
                    Common.ErrorLog.NoteOnce($"forecast panel: first press off it, local {local}, panel {_w}x{_h}, scale {Plan.Scale}, viewport {_vp}");
                }
                if (overPanel && !ours) GuiOwner.NoteRefused(_container);
                _drag.Press(global.X, global.Y, ours, overGrip: false, at.X, at.Y, _w, _h, 1f, Plan.Scale);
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
                bool ownRelease = overPanel && ClickGuard.Owns(overPanel, Hovered());
                if (overPanel && !ownRelease) GuiOwner.NoteRefused(_container);
                switch (_drag.Release(global.X, global.Y, ownRelease))
                {
                    case PanelRelease.Moved: savedNow = true; AnchorToPlayer = false; break;
                    case PanelRelease.Click: _clicked = true; break;   // never after a drag
                }
            }
            _leftLast = leftDown;
        }
        catch { }
        return savedNow;
    }

    // What the chip shows: the change in the headline loss and who / what caused it, at an opacity (fade).
    internal readonly record struct Chip(int Delta, string? ClassIcon, Color Ring, Texture2D? Art, bool Cover, float Alpha);

    public void Render(ForecastResult r) => Render(r, null);

    // r null: the forecast is off, so the panel frames the chart alone.
    public void Render(ForecastResult? maybe, Chip? chip)
    {
        bool has = maybe.HasValue;
        var r = maybe.GetValueOrDefault();
        if (!IsValid()) return;
        try
        {
            _mount.Place();
            _mount.Visible = true;
            LastResult = maybe;
            _vp = _container.GetViewportRect().Size;

            bool showChip = has && chip is { Alpha: > 0.01f, Delta: not 0 };
            bool revive = has && r.Revived && r.Revive != null;
            // Compact (no chart) shows neither the change chip nor a revive; both stay in the hover card.
            // The plan never depends on the chip, a revive or "safe": those fill reserved slots (no layout shift).
            var p = ForecastLayout.Combat(_vp.X, _vp.Y, Math.Clamp(UiScaleMul, 0.5f, 4f), has, ShowChart, ChartPlayers);
            Plan = p;
            if (p.Chip.IsEmpty) showChip = false;
            if (p.Revive.IsEmpty) revive = false;
            float sc = p.Scale;
            _w = p.Frame.W; _h = p.Frame.H;
            _container.SetSize(new Vector2(_w, _h));
            _bg.SetPosition(Vector2.Zero);
            _bg.SetSize(new Vector2(_w, _h));
            PanelFrame.Apply(_bg, sc, alert: has && r.IsLethal);

            Place(sc);
            if (!has)
            {
                foreach (var item in new CanvasItem[] { _number, _unit, _range, _revive, _chip, _hpTrack, _hpLeft, _hpLoss, _hpLossRange, _heart, _heartShape })
                    item.Visible = false;
                return;
            }

            // A safe turn: a green heart in the number's slot, no number and no unit (the hover card says it in words).
            bool heart = ForecastLayout.ShowsHeart(r.MaxLoss, r.HasHidden);
            var hb = ForecastLayout.Heart(p.Number, sc);
            var heartTex = heart ? GameAssets.HeartIcon : null;
            _heart.Visible = heartTex != null;
            if (heartTex != null) { _heart.Texture = heartTex; Put(_heart, hb); }
            _heartShape.Visible = heart && heartTex == null;
            if (_heartShape.Visible)
            {
                var pts = ForecastLayout.HeartShape(hb);
                var poly = new Vector2[pts.Length];
                for (int i = 0; i < pts.Length; i++) poly[i] = new Vector2(pts[i].X, pts[i].Y);
                _heartShape.Polygon = poly;
            }
            if (heart) { _number.Visible = false; _unit.Visible = false; }

            // The number: loss (range, "+?").
            // A loss reads as one: "−9 HP", "−12–18 HP", "−12–18 +?"; the true minus when the font has it, else "-".
            var numFont = GameAssets.NumericFont ?? GameAssets.KreonBold;
            string minus = ForecastLayout.Minus;
            try { var f = numFont ?? ThemeDB.FallbackFont; if (f != null && !f.HasChar(0x2212)) minus = "-"; } catch { }
            string num = ForecastLayout.LossText(r.MinLoss, r.MaxLoss, r.HasHidden, minus);
            var numColor = Design.TakenText;
            if (!heart) SetLabel(_number, p.Number, num, Design.Type.Display, numColor, GameAssets.NumericFont ?? GameAssets.KreonBold, sc);
            // The unit follows the number's text on its baseline ("−12 HP"), inside the number's row.
            float numW = p.Number.W;
            try
            {
                var font = _number.GetThemeFont("font");
                int fs = _number.GetThemeFontSize("font_size");
                if (font != null) numW = Math.Min(p.Number.W, font.GetStringSize(num, HorizontalAlignment.Left, -1, fs).X);
            }
            catch { }
            var unitBox = new Box(p.Number.X + numW + Design.Space.XS * sc, p.Unit.Y, p.Unit.W, p.Unit.H);
            if (!heart) SetLabel(_unit, unitBox, "HP", Design.Type.Heading, Design.Muted, GameAssets.KreonBold, sc);
            int now = Math.Max(0, r.HpBeforeLoss), after = Math.Max(0, now - Math.Max(0, r.MaxLoss));
            // Merged: the HP line, or (same row) the revive that saves you. Compact has neither.
            if (revive) SetLabel(_range, p.Revive, $"{r.Revive} revives you", Design.Type.Small, Design.Gold, null, sc);
            else if (!p.Range.IsEmpty) SetLabel(_range, p.Range, after == now ? $"HP {now}" : $"HP {now} to {after}", Design.Type.Small, Design.Muted, null, sc);
            else _range.Visible = false;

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

            _revive.Visible = false;   // the revive is drawn on the HP line's row (_range)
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
        // Left of the player's hitbox, bottom-aligned with it (the HP bar sits just below), flipped right near the left
        // edge; else the saved spot. Never over the game's watermark (ForecastLayout.PlaceDocked). Kept as the fraction
        // so a drag starts from here.
        Box? hitbox = AnchorToPlayer && !_drag.IsMoving && AnchorRect is Rect2 hb
            ? new Box(hb.Position.X, hb.Position.Y, hb.Size.X, hb.Size.Y) : null;
        var placed = ForecastLayout.PlaceDocked(_w, _h, hitbox, (_posFrac.X, _posFrac.Y), _vp.X, _vp.Y, sc, inset);
        if (hitbox != null && _vp.X > 0 && _vp.Y > 0) _posFrac = new Vector2(placed.X / _vp.X, placed.Y / _vp.Y);
        _container.SetPosition(new Vector2(placed.X, placed.Y));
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
        _hpTrack.Visible = true;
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
