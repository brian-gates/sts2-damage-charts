using System;
using System.Collections.Generic;
using Godot;
using STS2_DamageCharts.Common;
using STS2_DamageCharts.Forecast;
using STS2_DamageCharts.Overlay;
using STS2_DamageCharts.Tracking;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Charts;

// Compact, always-on, draggable, resolution-scaled "Damage / Round" chart. Dealt bars rise above a baseline,
// stacked one segment per source (repeats combined → "xN", icon-badged); taken is a single red bar hanging
// below it, at the same damage per pixel (ChartScale.Baseline). Native nodes
// only; poll-based mouse (UpdateMouse / TryGetHover from the tick). Position persists as a viewport
// fraction so it stays put across resolutions.
internal sealed class DamageChartView
{
    private const float BaseWidth = 340f;
    private const float BaseHeight = 168f;
    private const float BaseMargin = 14f;
    // Compact: the always-on strip. Forecast-panel width, no axis labels; source icons only on segments big
    // enough to hold one (solo fights; co-op cells are too narrow). Hover still breaks it down.
    private const float CompactWidth = 216f;
    private const float CompactHeight = 92f;

    private readonly OverlayMount _mount;
    private readonly Control _container;
    private readonly Panel _bg;           // the shared flat frame (PanelFrame), standalone only
    private readonly bool _native = false; // the game's fonts on chart text: off, the flat look throughout (P1)
    private readonly Control _gridLayer;
    private readonly Control _barLayer;
    private readonly Control _iconLayer;
    private readonly Label _title;
    // Resize grip: a few diagonal strokes in the bottom-right corner, shown while the panel is hovered.
    private readonly Control _grip;
    private readonly Line2D[] _gripLines = new Line2D[3];
    private readonly List<ColorRect> _bars = new();
    private readonly List<ColorRect> _grid = new();
    private readonly List<Label> _labels = new();
    private readonly List<TextureRect> _icons = new();
    private readonly LiveCache<Texture2D> _texCache = new(GodotObject.IsInstanceValid);

    private readonly List<(Rect2 Rect, int Round, int Slot)> _cellRects = new();
    private ChartSnapshot? _lastSnap;

    // User multiplier from config (ui_scale): enlarges the whole widget (panel + text) on top of the
    // automatic resolution scale, for legibility.
    public float UiScaleMul = 1f;
    // The player's own size for this chart (config bars_scale, ChartScale range), set by dragging the grip.
    public float ScaleMul { get; set; } = ChartScale.Default;
    public bool Compact { get; set; }
    // Docked mode: stack directly above this rect (the forecast panel, viewport coords; null = free).
    // A drag undocks it, like the forecast's own player anchor.
    public bool Docked { get; set; }
    public Rect2? DockRect { get; set; }

    // Embedded (the compact style, option B): no frame or title of its own; drawn into the in-combat panel's chart
    // column (DamageForecastView frames it) at EmbedOrigin (the panel's top-left, viewport), per EmbedPlan, ending
    // with the coming enemy turn (Ghost: its round, the forecast loss and the local player's slot; null when the
    // forecast is off). The panel moves it; a click on it still toggles the detail view.
    public bool Embedded { get; set; }
    public Vector2 EmbedOrigin { get; set; }
    public CombatPanelPlan EmbedPlan { get; set; }
    public (int Round, long Loss, int Slot)? Ghost { get; set; }
    private ChartBox? _ghostCell;
    private readonly List<ColorRect> _ghostRects = new();

    private Vector2 _posFrac;     // top-left as fraction of viewport
    private bool _posFracInit;
    private readonly PanelDrag _drag = new();   // press anywhere moves (past 5 px) or clicks; the grip resizes
    private bool _leftLast;
    private bool _clicked;

    // cached each render for UpdateMouse/hover
    private Vector2 _vp = new(1920, 1080);
    private float _w = BaseWidth, _h = BaseHeight;
    private float _topInset;
    private float _baseSc = 1f;               // resolution scale x ui_scale, before ScaleMul
    private float _effMul = ChartScale.Default; // ScaleMul as drawn (shrunk when the window is too small)
    private (float Sc, float Ix, float Iy, float W, float H) _gripKey;
    private float _gripSize;

    public DamageChartView(Node root, Vector2? savedPosFrac)
    {
        // Over the forecast panel (129): embedded, the chart draws on that panel's surface.
        var layer = new CanvasLayer { Layer = 130, Name = "Sts2DamageChartsBars" };
        root.AddChild(layer);
        // Content mounts beneath the game's hover tips so potion/relic/power tips draw over the chart.
        _mount = new OverlayMount(root, layer, "Sts2DamageChartsBarsMount", belowGameUi: true);

        _container = new Control { Name = "Bars", MouseFilter = Control.MouseFilterEnum.Ignore };
        _mount.Holder.AddChild(_container);

        _bg = PanelFrame.Make();   // blocks click-through over the panel
        _bg.SetPosition(Vector2.Zero);
        _container.AddChild(_bg);

        // Gridlines sit just above the bg and below the bars.
        _gridLayer = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _gridLayer.SetPosition(Vector2.Zero);
        _container.AddChild(_gridLayer);

        // Dedicated layers so icons always paint above bars regardless of pool growth order:
        // bg < grid < bars < icons < labels (labels are added to _container later, i.e. on top).
        _barLayer = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _barLayer.SetPosition(Vector2.Zero);
        _container.AddChild(_barLayer);
        _iconLayer = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
        _iconLayer.SetPosition(Vector2.Zero);
        _container.AddChild(_iconLayer);

        _title = UiTheme.MakeLabel(11, new Color(UiTheme.Cream.R, UiTheme.Cream.G, UiTheme.Cream.B, 0.85f));
        _title.Text = "Damage";
        _container.AddChild(_title);

        _grip = new Control { MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
        for (int i = 0; i < _gripLines.Length; i++)
        {
            _gripLines[i] = new Line2D { Antialiased = true, DefaultColor = new Color(UiTheme.Cream.R, UiTheme.Cream.G, UiTheme.Cream.B, 0.55f) };
            _grip.AddChild(_gripLines[i]);
        }
        _container.AddChild(_grip);   // kept the last child (NextLabel re-raises it) so it draws over the chart

        if (savedPosFrac.HasValue) { _posFrac = savedPosFrac.Value; _posFracInit = true; }
    }

    public bool IsValid() => _mount.IsValid && GodotObject.IsInstanceValid(_container);
    public void Show() { _mount.Visible = true; }
    public void Hide() { _mount.Visible = false; }
    public void Dispose() => _mount.Dispose();
    public Vector2 PositionFraction => _posFrac;
    // Moving or resizing: hover tooltips stay hidden meanwhile.
    public bool IsDragging => _drag.IsMoving || _drag.IsResizing;
    public bool TakeClick() { var c = _clicked; _clicked = false; return c; }

    public bool UpdateMouse(bool leftDown)
    {
        if (!IsValid()) return false;
        bool savedNow = false;
        try
        {
            Vector2 local = _container.GetLocalMousePosition();
            Vector2 global = _container.GetViewport().GetMousePosition();   // viewport coords, like _posFrac * _vp
            bool overPanel = _mount.Visible && local.X >= 0 && local.X <= _w && local.Y >= 0 && local.Y <= _h;
            bool overGrip = overPanel && local.X >= _w - _gripSize && local.Y >= _h - _gripSize;
            if (Embedded)
            {
                // The panel (DamageForecastView) moves; here only a click on the chart column counts.
                var c = EmbedPlan.Chart;
                bool overChart = _mount.Visible && local.X >= c.X && local.X <= c.Right && local.Y >= c.Y && local.Y <= c.Bottom;
                if (leftDown && !_leftLast) _drag.Press(global.X, global.Y, overChart, false, 0f, 0f, _w, _h, 1f);
                else if (leftDown && _drag.IsActive) _drag.Move(global.X, global.Y);
                else if (!leftDown && _leftLast && _drag.Release(global.X, global.Y) == PanelRelease.Click) _clicked = true;
                _leftLast = leftDown;
                _grip.Visible = false;
                return false;
            }

            if (leftDown && !_leftLast) // press
            {
                Vector2 at = _container.Position;   // where the chart is drawn, so the grab point stays put
                _drag.Press(global.X, global.Y, overPanel, overGrip, at.X, at.Y, _w, _h, _effMul);   // _w/_h are at _effMul
            }
            else if (leftDown && _drag.IsResizing) // dragging the corner grip: top-left stays, size follows
            {
                ScaleMul = ChartScale.Clamp(_drag.ResizeScale(global.X, global.Y), ResizeFit());
            }
            else if (leftDown && _drag.IsActive) // pressed on the panel: a move once past the threshold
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
            else if (!leftDown && _leftLast) // release
            {
                switch (_drag.Release(global.X, global.Y))
                {
                    case PanelRelease.Moved: savedNow = true; Docked = false; break;
                    case PanelRelease.Resized: savedNow = true; break;
                    case PanelRelease.Click: _clicked = true; break; // click on the panel → toggle details
                }
            }
            _leftLast = leftDown;
            _grip.Visible = overPanel || _drag.IsResizing;
        }
        catch { }
        return savedNow;
    }

    private float UnitW => (Compact ? CompactWidth : BaseWidth) * _baseSc;
    private float UnitH => (Compact ? CompactHeight : BaseHeight) * _baseSc;

    // The largest ScaleMul a resize may reach: docked, the room between the top inset and the forecast (the
    // dock grows it upward); free, the room right of and below where it is drawn (top-left stays put).
    private float ResizeFit()
    {
        if (Docked && DockRect is Rect2 dock)
            return ChartScale.DockedFitMax(UnitW, UnitH, DockGap * _baseSc, _vp.X, dock.Position.Y, _topInset);
        Vector2 at = _container.Position;
        return ChartScale.FitMax(UnitW, UnitH, _vp.X - at.X, _vp.Y - at.Y);
    }

    private const float DockGap = 6f;   // between a docked chart and the forecast, at scale 1

    // Over the coming enemy turn's column (embedded): the panel shows the forecast card there.
    public bool GhostHovered()
    {
        if (!IsValid() || !Embedded || _ghostCell is not { } g || !_mount.Visible) return false;
        try { var m = _container.GetLocalMousePosition(); return g.Contains(m.X, m.Y); }
        catch { return false; }
    }

    public bool TryGetHover(out GroupDetail info)
    {
        info = null!;
        if (!IsValid() || IsDragging || _lastSnap == null) return false;
        try
        {
            Vector2 local = _container.GetLocalMousePosition();
            if (_ghostCell is { } gc && gc.Contains(local.X, local.Y)) return false;   // the forecast card instead
            foreach (var c in _cellRects)
            {
                if (!c.Rect.HasPoint(local)) continue;
                var built = BuildHover(c.Round, c.Slot);
                if (built == null) return false;
                info = built;
                return true;
            }
        }
        catch { }
        return false;
    }

    // Rebuilt only when the hovered cell or its data changes; the tooltip keeps the same object otherwise.
    private (int Round, int Slot, int Dealt, int Taken, int Hits) _hoverKey = (int.MinValue, -1, 0, 0, 0);
    private GroupDetail? _hoverDetail;

    private GroupDetail? BuildHover(int round, int slot)
    {
        var snap = _lastSnap;
        if (snap == null) return null;
        foreach (var row in snap.Rows)
        {
            if (row.Round != round) continue;
            if (slot < 0 || slot >= row.DealtSegs.Length) return null;
            var key = (round, slot, row.Dealt[slot], row.Taken[slot], row.DealtSegs[slot].Count);
            if (_hoverDetail != null && key == _hoverKey) return _hoverDetail;
            _hoverKey = key;
            _hoverDetail = GroupDetails.ForRound(row, snap.Labels, snap.PlayerCount, slot, showPct: false, maxRows: 8);
            return _hoverDetail;
        }
        return null;
    }

    public void Render(ChartSnapshot snap, Color[] palette)
    {
        if (!IsValid()) return;
        try
        {
            _mount.Place();
            _mount.Visible = true;
            _lastSnap = snap;
            _cellRects.Clear();
            _ghostCell = null;
            if (Embedded) { RenderEmbedded(snap, palette); return; }
            HideRest(_ghostRects, 0);

            _vp = _container.GetViewportRect().Size;
            // Below the top bar and relic row (PanelTop), measured each frame so it follows a wrapped row.
            float inset = RelicRow.TopInset(_container, _vp);
            _topInset = inset;
            _baseSc = UiTheme.Scale(_vp) * Math.Clamp(UiScaleMul, 0.5f, 4f);
            // The player's size, shrunk (not saved) when the window is too small to show it whole.
            _effMul = ChartScale.Clamp(ScaleMul, ChartScale.FitMax(UnitW, UnitH, _vp.X, _vp.Y - inset));
            float sc = _baseSc * _effMul;
            _w = (Compact ? CompactWidth : BaseWidth) * sc; _h = (Compact ? CompactHeight : BaseHeight) * sc;
            float margin = BaseMargin * sc;
            int maxGroups = Compact ? RoundChart.CompactMaxGroups : RoundChart.MaxGroups;

            _container.SetSize(new Vector2(_w, _h));
            _bg.SetSize(new Vector2(_w, _h));
            _gridLayer.SetSize(new Vector2(_w, _h));
            _barLayer.SetSize(new Vector2(_w, _h));
            _iconLayer.SetSize(new Vector2(_w, _h));
            _bg.Visible = true;
            PanelFrame.Apply(_bg, sc);
            float ix = 0f, iy = 0f;

            if (!_posFracInit)
            {
                _posFrac = new Vector2(_vp.X > 0 ? (_vp.X - _w - margin) / _vp.X : 0.7f, _vp.Y > 0 ? Math.Max(margin, inset) / _vp.Y : 0.02f);
                _posFracInit = true;
            }
            if (Docked && !_drag.IsMoving && DockRect is Rect2 dock && _vp.X > 0 && _vp.Y > 0)
            {
                // Above the forecast, left edges aligned; below it if there's no room under the top bar.
                float gap = DockGap * sc;
                float dy = dock.Position.Y - gap - _h;
                if (dy < inset) dy = dock.End.Y + gap;
                _posFrac = new Vector2(dock.Position.X / _vp.X, dy / _vp.Y);
            }
            float px = Math.Clamp(_posFrac.X * _vp.X, 0f, Math.Max(0f, _vp.X - _w));
            float py = Math.Clamp(_posFrac.Y * _vp.Y, inset, Math.Max(inset, _vp.Y - _h));
            _container.SetPosition(new Vector2(px, py));

            // Title, legend, gridlines, bars and round numbers: the shared per-round chart (RoundChart layout,
            // RoundChartPainter look), the same as the fight screen's sidebar chart. The legacy _title node stays hidden.
            _title.Visible = false;
            int total = snap.Rows.Count;
            if (total == 0)
            {
                // Nothing to show yet — hide the whole widget rather than render an empty box.
                HideRest(_labels, 0); HideRest(_bars, 0); HideRest(_icons, 0); HideRest(_grid, 0);
                _mount.Visible = false;
                return;
            }
            var cv = new Canvas(this, sc);
            var outColor = snap.PlayerCount == 1 ? palette[0] : UiTheme.Cream;
            RoundChartPainter.Title(cv, (Compact ? 14 : 8) * sc + ix, (Compact ? 2 : 4) * sc + iy, Compact, _native, outColor);
            bool legend = snap.PlayerCount > 1 && !Compact;
            if (legend) RoundChartPainter.Legend(cv, snap.Labels, snap.PlayerCount, palette, 8 * sc + ix, 20 * sc + iy, _w - 16 * sc - 2 * ix, sc);

            var plot = RoundChart.PlotRect(_w, _h, sc, ix, iy, Compact, legend);
            int start = Math.Max(0, total - maxGroups);
            var layout = RoundChart.Build(snap.Rows, snap.PlayerCount, plot, sc, Compact, start, total - start, maxGroups);
            foreach (var c in layout.Cells) _cellRects.Add((new Rect2(c.Box.X, c.Box.Y, c.Box.W, c.Box.H), c.Round, c.Slot));
            ChartCell? hover = null;
            if (!IsDragging)
            {
                try { var m = _container.GetLocalMousePosition(); hover = layout.CellAt(m.X, m.Y); } catch { }
            }
            RoundChartPainter.Paint(cv, layout, palette, sc, hover);
            int labelCur = cv.LabelCur, barCur = cv.BarCur, iconCur = cv.IconCur, gridCur = cv.GridCur;

            LayoutGrip(sc, ix, iy);
            HideRest(_labels, labelCur);
            HideRest(_bars, barCur);
            HideRest(_icons, iconCur);
            HideRest(_grid, gridCur);
        }
        catch (Exception ex)
        {
            // Never leave a half-drawn frame's stale bars/icons up (they may be from an earlier fight).
            try { HideRest(_labels, 0); HideRest(_bars, 0); HideRest(_icons, 0); HideRest(_grid, 0); } catch { }
            ErrorLog.Once("bars render", ex);
        }
    }

    // The embedded chart (option B): the most recent rounds that fit the panel's chart column, then the coming enemy
    // turn (RoundChart.BuildCombat), on the panel's surface; no frame, title or grip.
    private void RenderEmbedded(ChartSnapshot snap, Color[] palette)
    {
        var plan = EmbedPlan;
        float sc = plan.Scale;
        _vp = _container.GetViewportRect().Size;
        _w = plan.Chart.Right; _h = plan.Chart.Bottom;
        _container.SetPosition(EmbedOrigin);
        _container.SetSize(new Vector2(_w, _h));
        foreach (var l in new Control[] { _gridLayer, _barLayer, _iconLayer }) l.SetSize(new Vector2(_w, _h));
        _bg.Visible = false;   // the forecast panel's frame is under it
        _title.Visible = false;
        _grip.Visible = false;

        var plot = new ChartBox(plan.Plot.X, plan.Plot.Y, plan.Plot.W, plan.Plot.H);
        var g = Ghost;
        var cc = RoundChart.BuildCombat(snap.Rows, snap.PlayerCount, plot, plan.LabelsY, sc, plan.Capacity,
            g?.Round, g?.Loss ?? 0, g?.Slot ?? 0);
        foreach (var c in cc.Bars.Cells) _cellRects.Add((new Rect2(c.Box.X, c.Box.Y, c.Box.W, c.Box.H), c.Round, c.Slot));
        _ghostCell = g != null ? cc.GhostCell : null;
        ChartCell? hover = null;
        try { var m = _container.GetLocalMousePosition(); hover = cc.Bars.CellAt(m.X, m.Y); } catch { }
        if (hover is { } hv && _ghostCell is { } gcell && gcell.Contains(hv.Box.X + 1f, hv.Box.Y + 1f)) hover = null;
        var cv = new Canvas(this, sc);
        RoundChartPainter.Paint(cv, cc.Bars, palette, sc, hover);
        int labelCur = cv.LabelCur;

        // The coming enemy turn: a lightly hatched taken bar with a dashed outline, its round number in gold.
        int gr = 0;
        if (cc.Ghost is { } bar)
        {
            var fill = NextGhost(ref gr);
            fill.Color = TakenFill.Paint(fill, Design.Taken, bar.W, bar.H, sc);
            fill.Modulate = Design.Alpha(Colors.White, 0.4f);   // lightly hatched: the stripe shader at 40%
            fill.SetPosition(new Vector2(bar.X, bar.Y)); fill.SetSize(new Vector2(bar.W, bar.H));
            float dash = Design.Dashes.Dash * sc, gap = Design.Dashes.Gap * sc, t = Math.Max(1f, Design.Dashes.Width * sc);
            void D(float x, float y, float w, float h)
            {
                var d = NextGhost(ref gr);
                d.Color = Design.TakenText;
                d.SetPosition(new Vector2(x, y)); d.SetSize(new Vector2(w, h));
            }
            for (float x = bar.X; x < bar.X + bar.W; x += dash + gap)
            {
                float w = Math.Min(dash, bar.X + bar.W - x);
                D(x, bar.Y, w, t); D(x, bar.Y + bar.H - t, w, t);
            }
            for (float y = bar.Y; y < bar.Y + bar.H; y += dash + gap)
            {
                float h = Math.Min(dash, bar.Y + bar.H - y);
                D(bar.X, y, t, h); D(bar.X + bar.W - t, y, t, h);
            }
        }
        if (cc.GhostLabel is { } gl)
        {
            cv.LabelCur = labelCur;
            cv.Text(gl.Round.ToString(), gl.X, gl.Y, Design.Type.Small, Design.Gold, ChartText.Value, gl.W, center: true);
            labelCur = cv.LabelCur;
        }
        HideRest(_ghostRects, gr);
        HideRest(_labels, labelCur);
        HideRest(_bars, cv.BarCur);
        HideRest(_icons, cv.IconCur);
        HideRest(_grid, cv.GridCur);
    }

    private ColorRect NextGhost(ref int cursor)
    {
        ColorRect r;
        if (cursor < _ghostRects.Count) r = _ghostRects[cursor];
        else { r = new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore }; _barLayer.AddChild(r); _ghostRects.Add(r); }
        r.Visible = true;
        if (r.Material != null) r.Material = null;
        r.Modulate = Colors.White;
        cursor++;
        return r;
    }

    // Three short diagonal strokes tucked into the bottom-right corner.
    // The grab area (_gripSize) is a little larger than the strokes so it's easy to hit.
    private void LayoutGrip(float sc, float ix, float iy)
    {
        var key = (sc, ix, iy, _w, _h);
        if (key == _gripKey) return;   // unchanged size: keep the strokes as they are
        _gripKey = key;
        float g = 10f * sc;
        _gripSize = Math.Max(12f, g + Math.Max(ix, iy) + 4f * sc);
        _grip.SetPosition(new Vector2(_w - g - ix - 3f * sc, _h - g - iy - 3f * sc));
        _grip.SetSize(new Vector2(g, g));
        float width = Math.Max(1f, 1.2f * sc);
        for (int i = 0; i < _gripLines.Length; i++)
        {
            float k = g * (i + 1) / _gripLines.Length;   // 1/3, 2/3, full: shortest stroke nearest the corner
            var line = _gripLines[i];
            line.Width = width;
            line.Points = new[] { new Vector2(g, g - k), new Vector2(g - k, g) };
        }
    }

    // T1: never below the Small type size after scaling.
    private static int F(int baseSize, float sc) => Math.Max(Design.Type.Small, (int)Math.Round(baseSize * sc));

    // The shared chart painter's canvas over this view's pools (grid layer under the bar layer, icons above).
    private sealed class Canvas : IRoundChartCanvas
    {
        private readonly DamageChartView _v;
        private readonly float _sc;
        public int LabelCur, BarCur, IconCur, GridCur;
        public Canvas(DamageChartView v, float sc) { _v = v; _sc = sc; }

        public void Rect(ChartBox b, Color c, bool under)
        {
            var r = under ? _v.NextGrid(ref GridCur) : _v.NextBar(ref BarCur);
            r.Color = TakenFill.Paint(r, c, b.W, b.H, _sc);   // taken bars are striped (C2)
            r.SetPosition(new Vector2(b.X, b.Y));
            r.SetSize(new Vector2(b.W, b.H));
        }

        public void Icon(ChartBox b, string path, float alpha)
        {
            var tex = _v._native ? NativeLook.Icon(path) : _v.LoadTex(path);
            if (tex == null) return;
            var ic = _v.NextIcon(ref IconCur);
            ic.Texture = tex;
            ic.Modulate = Design.Alpha(Colors.White, alpha);
            ic.SetPosition(new Vector2(b.X, b.Y));
            ic.SetSize(new Vector2(b.W, b.H));
        }

        public float Text(string text, float x, float y, int size, Color c, ChartText role, float width = 0f, bool center = false)
        {
            Font? font = !_v._native ? null : role == ChartText.Legend ? GameAssets.KreonBold : GameAssets.NumericFont;
            var lbl = _v.NextLabel(ref LabelCur, F(size, _sc), c, font, onBar: role == ChartText.OnBar);
            Th.Text(lbl, text);
            lbl.SetPosition(new Vector2(x, y));
            if (width > 0f)
            {
                lbl.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
                lbl.HorizontalAlignment = center ? HorizontalAlignment.Center : HorizontalAlignment.Left;
                lbl.SetSize(new Vector2(width, 0f));
                return width;
            }
            return lbl.GetMinimumSize().X;
        }
    }

    // nativeFont/onBar only matter in native mode: the game's font for this role (null keeps UiTheme's) and
    // whether the text sits on a coloured bar (keeps a dark outline there; panel text uses the hover-tip shadow).
    private Label NextLabel(ref int cursor, int fontSize, Color color, Font? nativeFont = null, bool onBar = false)
    {
        Label lbl;
        if (cursor < _labels.Count) lbl = _labels[cursor];
        else { lbl = UiTheme.MakeLabel(fontSize, color); _container.AddChild(lbl); _labels.Add(lbl); _container.MoveChild(_grip, _container.GetChildCount() - 1); }
        if (_native) NativeLook.Style(lbl, fontSize, color, nativeFont, onBar ? 4 : 0);
        else { NativeLook.Reset(lbl); UiTheme.Apply(lbl, fontSize, color); }
        // A pooled label may have been a bounded / centred one last frame.
        if (lbl.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming) lbl.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
        if (lbl.HorizontalAlignment != HorizontalAlignment.Left) lbl.HorizontalAlignment = HorizontalAlignment.Left;
        lbl.Size = Vector2.Zero;
        lbl.Visible = true;
        cursor++;
        return lbl;
    }

    private ColorRect NextBar(ref int cursor)
    {
        ColorRect bar;
        if (cursor < _bars.Count) bar = _bars[cursor];
        else { bar = new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore }; _barLayer.AddChild(bar); _bars.Add(bar); }
        bar.Visible = true;
        if (bar.Material != null) bar.Material = null;
        cursor++;
        return bar;
    }

    private ColorRect NextGrid(ref int cursor)
    {
        ColorRect g;
        if (cursor < _grid.Count) g = _grid[cursor];
        else { g = new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore }; _gridLayer.AddChild(g); _grid.Add(g); }
        g.Visible = true;
        if (g.Material != null) g.Material = null;
        cursor++;
        return g;
    }

    private TextureRect NextIcon(ref int cursor)
    {
        TextureRect ic;
        if (cursor < _icons.Count) ic = _icons[cursor];
        else
        {
            ic = new TextureRect
            {
                MouseFilter = Control.MouseFilterEnum.Ignore,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            };
            _iconLayer.AddChild(ic);
            _icons.Add(ic);
        }
        ic.Visible = true;
        cursor++;
        return ic;
    }

    private Texture2D? LoadTex(string path) => _texCache.Get(path, DamageDetailView.ProbeTex);

    private static void HideRest<T>(List<T> nodes, int from) where T : CanvasItem
    {
        for (int i = from; i < nodes.Count; i++) nodes[i].Visible = false;
    }
}

// The game's hover-tip text look (scenes/ui/hover_tip.tscn): its fonts, insets and source icons. Panels no longer
// draw its 9-slice bevel; every frame is the flat PanelFrame (P1).
//
// Why reproduce instead of instantiating hover_tip.tscn: its labels are the game's MegaLabel /
// MegaRichTextLabel scripts, whose _Ready asserts theme overrides, applies the locale font substitution
// and auto-sizes; and the scene is one Title + one Description, while we need icon/name/amount rows that
// re-layout every frame. Copying its texture, 9-slice, insets, fonts and colours gives the same look with
// plain Godot nodes and no game code running on our side.
internal static class NativeLook
{
    // images/ui/hover_tip.png is 320x96 but hover_tip.tscn samples a 339x107 region, so the frame's right
    // 19px / bottom 11px are transparent (room for its +8px shadow). Oversize the frame by that much so the
    // VISIBLE box lines up with our rect.
    public const float OverhangX = 19f, OverhangY = 11f;
    // Text insets from the visible box: hover_tip.tscn's TextContainer (L22 T16 R45 B28) minus the overhang.
    public const float InsetL = 22f, InsetT = 16f, InsetR = 26f, InsetB = 17f;
    // hover_tip.tscn Title/Description: font_shadow_color (0,0,0,0.25098), shadow offset (3,2) at size 22.
    private static Color ShadowColor => Design.Shadow;
    private const string MetaKey = "sts2dc_native";

    // UiTheme.Apply plus the hover-tip treatment: the game font for this role, a soft drop shadow, and an
    // outline only where asked (text over bars).
    public static void Style(Label lbl, int fontSize, Color color, Font? font, int outlineSize)
    {
        UiTheme.Apply(lbl, fontSize, color, font, outlineSize: outlineSize);
        Th.Color(lbl, "font_shadow_color", ShadowColor);
        Th.Const(lbl, "shadow_offset_x", Math.Max(1, (int)Math.Round(fontSize * 3f / 22f)));
        Th.Const(lbl, "shadow_offset_y", Math.Max(1, (int)Math.Round(fontSize * 2f / 22f)));
        lbl.SetMeta(MetaKey, true);
    }

    // Undo Style (and any alignment/sizing the native layout set) so a pooled label renders exactly as the
    // fallback look expects. No-op for labels that were never native-styled.
    public static void Reset(Label lbl)
    {
        if (!lbl.HasMeta(MetaKey)) return;
        lbl.RemoveMeta(MetaKey);
        Th.RemoveFont(lbl, "font");
        Th.RemoveColor(lbl, "font_shadow_color");
        Th.RemoveConst(lbl, "shadow_offset_x");
        Th.RemoveConst(lbl, "shadow_offset_y");
        lbl.HorizontalAlignment = HorizontalAlignment.Left;
        lbl.VerticalAlignment = VerticalAlignment.Top;
        lbl.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
        lbl.Size = Vector2.Zero; // shrink back to the text's minimum size
    }

    // Source icons are res:// paths captured from the game's own models (PackedIconPath / PortraitPath).
    public static Texture2D? Icon(string? path) => string.IsNullOrEmpty(path) ? null : GameAssets.Texture(path);
}
