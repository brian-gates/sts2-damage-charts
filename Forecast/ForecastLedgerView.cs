using System;
using System.Collections.Generic;
using Godot;
using STS2_DamageCharts.Charts;
using STS2_DamageCharts.Common;
using STS2_DamageCharts.Share;
using STS2_DamageCharts.Tracking;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Forecast;

// Who is in the fight, for the forecast's badges: names, class icons and colours by player slot.
internal sealed class ForecastPeople
{
    public Func<int, string> Name = s => $"P{s + 1}";
    public string?[] Icons = Array.Empty<string?>();
    public Color[] Colors = Design.Seats;
    public int LocalSlot;

    public string? Icon(int slot) => slot >= 0 && slot < Icons.Length ? Icons[slot] : null;
    public Color Color(int slot) => Colors.Length == 0 ? Design.Gold : Colors[Math.Clamp(slot, 0, Colors.Length - 1)];
}

// The forecast hover: the coming enemy turn drawn as one round of the combat log (ForecastLedger, laid out by
// ForecastLayout.Hover, rows by LogRowPainter). Title, a pinned gold "Changed" line naming what last moved the
// number, INCOMING AT YOU rows (left, red), PREVENTED rows (right, Saved), and the total. Follows the cursor.
// Hidden when the ledger has nothing to itemize (PR #81).
internal sealed class ForecastLedgerView
{
    private readonly CanvasLayer _layer;
    public float UiScaleMul = 1f;   // config ui_scale, like the other views
    private readonly Control _container;
    private readonly Panel _bg;
    private readonly Control _boxLayer, _iconLayer, _textLayer;
    private readonly List<Panel> _boxes = new();
    private readonly List<TextureRect> _icons = new();
    private readonly List<Label> _labels = new();
    private int _boxCur, _iconCur, _labelCur;
    private float _scale = 1f;

    public ForecastLedgerView(Node root)
    {
        _layer = new CanvasLayer { Layer = 132, Name = "Sts2DamageChartsForecastLedger", Visible = false };
        root.AddChild(_layer);
        _container = new Control { Name = "ForecastLedger", MouseFilter = Control.MouseFilterEnum.Ignore };
        _layer.AddChild(_container);
        _bg = PanelFrame.Make();   // the shared flat frame (P1)
        _bg.MouseFilter = Control.MouseFilterEnum.Ignore;
        _container.AddChild(_bg);
        _boxLayer = Layer("Boxes"); _iconLayer = Layer("Icons"); _textLayer = Layer("Text");
    }

    private Control Layer(string name)
    {
        var c = new Control { Name = name, MouseFilter = Control.MouseFilterEnum.Ignore };
        _container.AddChild(c);
        return c;
    }

    public bool IsValid() => GodotObject.IsInstanceValid(_layer);
    public void Hide() { if (IsValid()) _layer.Visible = false; }
    public void Dispose() { if (IsValid()) _layer.QueueFree(); }

    // A muted hint in the footer (the panel's right-click toggle), or null.
    public string? Hint { get; set; }

    public void Render(ForecastLedger ledger, ForecastChangeInfo? change, int round, ForecastPeople people, Vector2 mouse)
    {
        if (!IsValid()) return;
        if (ledger.IsEmpty) { Hide(); return; }
        try
        {
            var vp = _container.GetViewportRect().Size;
            var plan = ForecastLayout.Hover(vp.X, vp.Y, Math.Clamp(UiScaleMul, 0.5f, 4f), ledger.Incoming.Count, ledger.Prevented.Count,
                change is { Cause: not null }, ledger.Osty.Count);
            _scale = plan.Scale;
            var at = ForecastLayout.PlaceHover(plan.Frame, mouse.X, mouse.Y, vp.X, vp.Y, plan.Scale);
            _container.SetPosition(new Vector2(at.X, at.Y));
            _container.SetSize(new Vector2(at.W, at.H));
            _bg.SetPosition(Vector2.Zero);
            _bg.SetSize(new Vector2(at.W, at.H));
            PanelFrame.Apply(_bg, plan.Scale, alert: ledger.Lethal);

            _boxCur = _iconCur = _labelCur = 0;
            Draw(plan, ledger, change, round, people);
            for (int i = _boxCur; i < _boxes.Count; i++) _boxes[i].Visible = false;
            for (int i = _iconCur; i < _icons.Count; i++) _icons[i].Visible = false;
            for (int i = _labelCur; i < _labels.Count; i++) _labels[i].Visible = false;
            _layer.Visible = true;
        }
        catch (Exception ex) { ErrorLog.Once("forecast hover", ex); }
    }

    private void Draw(ForecastHoverPlan p, ForecastLedger L, ForecastChangeInfo? change, int round, ForecastPeople people)
    {
        var cv = new Canvas(this);
        float s = p.Scale;
        Text(p.Title, L.Viewing != null ? $"Enemy turn {round} · {L.Viewing}" : $"Enemy turn {round} · forecast", Design.Type.Title, Design.Gold, LogTextRole.Bold);
        Text(p.Legend, "taken │ prevented", Design.Type.Small, Design.Muted, LogTextRole.Body, HorizontalAlignment.Right);

        string? highlight = null;
        if (change is { Cause: { } cause } ch)
        {
            highlight = cause.Key;
            cv.Box(p.Changed.X, p.Changed.Y, p.Changed.W, p.Changed.H, Design.Alpha(Design.Gold, 0.10f), Design.Alpha(Design.Gold, 0.5f), 1f,
                Design.Space.XS * s);
            Text(p.ChangedLabel, "Changed", Design.Type.Body, Design.Gold, LogTextRole.Bold);
            Who(cv, cause, people, p.ChangedRing.X, p.ChangedRing.Y, p.ChangedRing.W);
            var tex = ForecastIcons.For(cause.Art, cause.Label, out bool cover);
            LogRowPainter.Ability(cv, tex, cover, 0, p.ChangedArt.X, p.ChangedArt.Y, p.ChangedArt.W, Design.Gold);
            Text(p.ChangedText, ForecastChangeTracker.Describe(cause, ch, people.LocalSlot, people.Name), Design.Type.Body, Design.Ink, LogTextRole.Body);
        }

        long maxL = 1, maxR = 1;
        foreach (var r in L.Incoming) maxL = Math.Max(maxL, r.Amount);
        foreach (var r in L.Prevented) maxR = Math.Max(maxR, r.Amount);
        foreach (var r in L.Osty) maxL = Math.Max(maxL, r.Amount);
        var c = p.Columns;
        float px = FightLog.PxPerDamage(c.TakenRoom, c.DealtRoom, maxL, maxR, c.NumberSlot, c.Gap);

        if (!p.IncomingLabel.IsEmpty) Text(p.IncomingLabel, L.Viewing != null ? $"INCOMING AT {L.Viewing.ToUpperInvariant()}" : "INCOMING AT YOU", Design.Type.Small, Design.Muted, LogTextRole.Bold);
        for (int i = 0; i < p.IncomingShown; i++) Row(cv, p, p.Incoming[i], L.Incoming[i], px, people, highlight);
        if (!p.IncomingMore.IsEmpty) Text(p.IncomingMore, $"+ {L.Incoming.Count - p.IncomingShown} more", Design.Type.Small, Design.Muted, LogTextRole.Body);
        if (!p.PreventedLabel.IsEmpty) Text(p.PreventedLabel, "PREVENTED", Design.Type.Small, Design.Muted, LogTextRole.Bold);
        for (int i = 0; i < p.PreventedShown; i++) Row(cv, p, p.Prevented[i], L.Prevented[i], px, people, highlight);
        if (!p.PreventedMore.IsEmpty) Text(p.PreventedMore, $"+ {L.Prevented.Count - p.PreventedShown} more", Design.Type.Small, Design.Muted, LogTextRole.Body);

        // Total: what you lose (a range when uncertain, "+?" when an intent is hidden), what was prevented, HP a to b.
        var t = p.Total;
        cv.Rect(t.X, t.Y, t.W, Math.Max(1f, s), Design.Rule);
        Text(p.TotalLabel, L.Viewing != null ? $"{L.Viewing} loses" : "You lose", Design.Type.Heading, Design.Ink, LogTextRole.Bold);
        string loss = (L.MinLoss == L.MaxLoss ? L.MinLoss.ToString() : $"{L.MinLoss}–{L.MaxLoss}") + (L.Hidden ? " +?" : "");
        LogRowPainter.Split(cv, c, t.Y, t.H, Design.Space.S * s, L.MaxLoss, L.PreventedTotal, px,
            Design.Taken, Design.TakenText, Design.Saved, Design.Saved, showZero: true, loss, L.PreventedTotal.ToString());
        string hp = L.HpTo == L.HpToWorst ? $"HP {L.HpFrom} to {L.HpTo}" : $"HP {L.HpFrom} to {L.HpToWorst}–{L.HpTo}";
        if (L.Revive != null) hp += $", {L.Revive} revives {(L.Viewing ?? "you")}";
        Text(p.TotalHp, hp, Design.Type.Body, L.HpToWorst <= 0 && L.Revive == null ? Design.TakenText : Design.Ink, LogTextRole.Numeric);

        // At Osty: each attack's share on his HP, then what the turn costs him ("dies" in red when it kills him).
        if (!p.OstyLabel.IsEmpty && p.Osty is { } os)
        {
            Text(p.OstyLabel, "AT OSTY", Design.Type.Small, Design.Muted, LogTextRole.Bold);
            for (int i = 0; i < p.OstyShown && i < L.Osty.Count; i++) Row(cv, p, os[i], L.Osty[i], px, people, highlight, atOsty: true);
            if (!p.OstyMore.IsEmpty) Text(p.OstyMore, $"+ {L.Osty.Count - p.OstyShown} more", Design.Type.Small, Design.Muted, LogTextRole.Body);
            var ot = p.OstyTotal;
            cv.Rect(ot.X, ot.Y, ot.W, Math.Max(1f, s), Design.Rule);
            Text(p.OstyTotalLabel, "Osty loses", Design.Type.Heading, Design.Ink, LogTextRole.Bold);
            string olose = L.OstyLossMin == L.OstyLoss ? L.OstyLoss.ToString() : $"{L.OstyLossMin}–{L.OstyLoss}";
            LogRowPainter.Split(cv, c, ot.Y, ot.H, Design.Space.S * s, L.OstyLoss, 0, px,
                Design.Taken, Design.TakenText, Design.Saved, Design.Saved, showZero: false, olose, null);
            int left = Math.Max(0, L.OstyHp - L.OstyLoss);
            string ohp = L.OstyDies ? $"HP {L.OstyHp} to 0, dies" : $"HP {L.OstyHp} to {left}";
            Text(p.OstyTotalHp, ohp, Design.Type.Body, L.OstyDies ? Design.TakenText : Design.Ink, LogTextRole.Numeric);
        }
        if (!string.IsNullOrEmpty(Hint)) Text(p.Footer, Hint, Design.Type.Small, Design.Muted, LogTextRole.Body);
    }

    private void Row(Canvas cv, ForecastHoverPlan p, Box b, LedgerRow r, float px, ForecastPeople people, string? highlight,
                     bool atOsty = false)
    {
        float s = p.Scale, med = Design.Icon.Medium * s, small = Design.Icon.Small * s;
        var c = p.Columns;
        bool hot = r.Key == highlight;
        if (hot) cv.Box(b.X, b.Y, b.W, b.H, Design.Alpha(Design.Gold, 0.10f), Design.Alpha(Design.Gold, 0.6f), 1f, Design.Space.XS * s);

        float by = b.Y + (b.H - med) * 0.5f;
        Who(cv, r, people, c.WhoX, by, med);
        var tex = ForecastIcons.For(r.Art, r.Label, out bool cover);
        LogRowPainter.Ability(cv, tex, cover, r.Hits, c.AbilityX, by, med, hot ? Design.Gold : null);
        // Target: you, or Osty in the AT OSTY rows.
        if (atOsty) LogRowPainter.PlayerBadge(cv, GameAssets.OstyIcon, Design.OstyRing, c.TargetX, b.Y + (b.H - small) * 0.5f, small);
        else LogRowPainter.PlayerBadge(cv, Tex(people.Icon(people.LocalSlot)), people.Color(people.LocalSlot),
            c.TargetX, b.Y + (b.H - small) * 0.5f, small);

        bool incoming = r.Side == LedgerSide.Incoming;
        bool dim = !r.InTotal;   // "if played", hidden, Regen: shown, not counted
        var bar = incoming ? Design.Taken : Design.Saved;
        var num = incoming ? Design.TakenText : Design.Saved;
        if (dim) { bar = Design.Alpha(bar, 0.45f); num = Design.Muted; }
        bool hidden = r.Art.Kind == LedgerArtKind.Hidden;
        LogRowPainter.Split(cv, c, b.Y, b.H, Design.Space.S * s * 0.75f, incoming ? r.Amount : 0, incoming ? 0 : r.Amount, px,
            bar, num, bar, num, leftText: hidden ? "?" : null);

        var note = p.Note(b);
        float lh = ForecastLayout.Line(Design.Type.Body, s), th = ForecastLayout.Line(Design.Type.Small, s);
        float ny = r.Tag != null ? b.Y + (b.H - lh - th) * 0.5f : b.Y + (b.H - lh) * 0.5f;
        Text(new Box(note.X, ny, note.W, lh), r.Label, Design.Type.Body, hot ? Design.Gold : Design.Ink, LogTextRole.Body);
        if (r.Tag != null) Text(new Box(note.X, ny + lh, note.W, th), r.Tag, Design.Type.Small, Design.Muted, LogTextRole.Body);
    }

    // The row's actor: a player's class ring, an enemy's badge, or nothing for a DoT ticking on you.
    private void Who(Canvas cv, LedgerRow r, ForecastPeople people, float x, float y, float d)
    {
        if (r.WhoSlot >= 0)
            LogRowPainter.PlayerBadge(cv, Tex(people.Icon(r.WhoSlot)), people.Color(r.WhoSlot), x, y, d);
        else if (r.WhoName != null)
            LogRowPainter.FoeBadge(cv, GameAssets.IntentAttackIcon(10), x, y, d);
    }


    private static Texture2D? Tex(string? path) => path != null ? GameAssets.Texture(path) : null;

    private void Text(Box b, string text, int size, Color color, LogTextRole role, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        if (b.IsEmpty) return;
        DrawText(text, b.X, b.Y, size, color, role, b.W, align);
    }

    // ---- pools ----

    private float DrawText(string text, float x, float y, int size, Color color, LogTextRole role, float width, HorizontalAlignment align)
    {
        int fs = (int)Math.Round(ForecastLayout.Px(size, _scale));
        Label l;
        if (_labelCur < _labels.Count) l = _labels[_labelCur];
        else { l = UiTheme.MakeLabel(fs, color); l.MouseFilter = Control.MouseFilterEnum.Ignore; _textLayer.AddChild(l); _labels.Add(l); }
        _labelCur++;
        Font? font = role switch { LogTextRole.Bold => GameAssets.KreonBold, LogTextRole.Numeric => GameAssets.NumericFont, _ => null };
        UiTheme.Apply(l, fs, color, font);
        if (l.Text != text) l.Text = text;
        l.HorizontalAlignment = align;
        l.TextOverrunBehavior = width > 0f ? TextServer.OverrunBehavior.TrimEllipsis : TextServer.OverrunBehavior.NoTrimming;
        l.ClipText = width > 0f;
        l.SetPosition(new Vector2(x, y));
        l.SetSize(new Vector2(Math.Max(0f, width), 0f));
        l.Visible = true;
        try
        {
            var f = l.GetThemeFont("font");
            return f != null ? Math.Min(width > 0f ? width : float.MaxValue, f.GetStringSize(text, HorizontalAlignment.Left, -1, fs).X) : 0f;
        }
        catch { return 0f; }
    }

    private void DrawBox(float x, float y, float w, float h, Color bg, Color border, float borderW, float radius, bool left, bool right)
    {
        if (w <= 0f || h <= 0f) return;
        Panel p;
        if (_boxCur < _boxes.Count) p = _boxes[_boxCur];
        else
        {
            p = new Panel { MouseFilter = Control.MouseFilterEnum.Ignore };
            Th.Stylebox(p, "panel", new StyleBoxFlat());
            _boxLayer.AddChild(p);
            _boxes.Add(p);
        }
        _boxCur++;
        bg = TakenFill.Paint(p, bg, w, h, _scale);   // incoming bars are striped (C2)
        if (p.GetThemeStylebox("panel") is StyleBoxFlat sb)
        {
            sb.BgColor = bg;
            sb.BorderColor = border;
            sb.SetBorderWidthAll((int)Math.Round(borderW));
            int r = (int)Math.Round(radius);
            sb.CornerRadiusTopLeft = sb.CornerRadiusBottomLeft = left ? r : 0;
            sb.CornerRadiusTopRight = sb.CornerRadiusBottomRight = right ? r : 0;
        }
        p.SetPosition(new Vector2(x, y));
        p.SetSize(new Vector2(w, h));
        p.Visible = true;
    }

    private void DrawIcon(Texture2D tex, float x, float y, float w, float h, bool cover)
    {
        TextureRect ic;
        if (_iconCur < _icons.Count) ic = _icons[_iconCur];
        else
        {
            ic = new TextureRect { MouseFilter = Control.MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize };
            _iconLayer.AddChild(ic);
            _icons.Add(ic);
        }
        _iconCur++;
        ic.Texture = tex;
        ic.StretchMode = cover ? TextureRect.StretchModeEnum.KeepAspectCovered : TextureRect.StretchModeEnum.KeepAspectCentered;
        ic.SetPosition(new Vector2(x, y));
        ic.SetSize(new Vector2(w, h));
        ic.Visible = true;
    }

    private sealed class Canvas : ILogCanvas
    {
        private readonly ForecastLedgerView _v;
        public Canvas(ForecastLedgerView v) { _v = v; }
        public float K => _v._scale;
        public void Box(float x, float y, float w, float h, Color bg, Color border, float borderW, float radius, bool left = true, bool right = true) =>
            _v.DrawBox(x, y, w, h, bg, border, borderW, radius, left, right);
        public void Rect(float x, float y, float w, float h, Color c) => _v.DrawBox(x, y, w, h, c, default, 0f, 0f, true, true);
        public void Icon(Texture2D tex, float x, float y, float w, float h, bool cover) => _v.DrawIcon(tex, x, y, w, h, cover);
        public float Text(string text, float x, float y, int size, Color color, LogTextRole role, float width = 0f,
                          HorizontalAlignment align = HorizontalAlignment.Left) => _v.DrawText(text, x, y, size, color, role, width, align);
        public float LineHeight(int size) => ForecastLayout.Line(size, _v._scale);
    }
}
