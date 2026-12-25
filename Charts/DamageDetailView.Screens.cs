using System;
using System.Collections.Generic;
using Godot;
using STS2_DamageCharts.Tracking;
using STS2_DamageCharts.Common;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Charts;

// The full view's two screens (the recap redesign; mockups on the "Damage Charts run recap redesign" canvas):
//  - The fight screen, shared by the in-combat breakdown (live, follows the newest rounds) and the run recap's
//    click-through (one stored fight): a sidebar of per-player taken|dealt split bars and the per-round chart, then
//    the combat log (FightLog): one column, a collapsible block per round in order (a summary row with the round's
//    taken|dealt split bar, the cards played and the enemy hits; open, one line per merged hit: who, ability, target
//    and a split bar on the same centre line), ending with the outcome. Hovering a line shows its hits.
//  - The run recap: one card per player (stat tiles, top 4 dealt and taken + "Everything else", bars sized by
//    share of the player's total) and the act chart (one slot per floor; fights dealt above, taken below). Rows and fights have
//    hover cards; clicking a fight opens its fight screen.
// Sizes are the mockup's px (1440x810) times k; labels take sizes in the same px (_fontScale = k while drawing).
// Hover and click regions are recorded while drawing and read by UpdateMouse / TryGetHover.
internal sealed partial class DamageDetailView
{
    // Set by the mod before a recap render: the run's per-fight data (hits, columns, per-source breakdown).
    public RunAggregate? Run;

    private readonly List<(Rect2 R, int Round)> _chartHits = new();   // last frame's chart cells (round under the mouse)
    private int _openFight;             // recap: the fight whose screen is open (1-based); 0 = the recap itself
    private bool _screenFull;           // the last full render drew one of these screens (regions are live)

    // Recap model, rebuilt when the run snapshot changes (RunAggregate caches it until the next fight).
    private SourceSnapshot? _recapSnap;
    private List<FightColumn> _cols = new();
    private readonly List<ShareRow>[,] _recapRows = new List<ShareRow>[8, 2];
    private readonly List<SourceEntry>[,] _recapRest = new List<SourceEntry>[8, 2];

    private enum Hot { Row, Source, Rest, Fight, RoundToggle, ExpandAll, OpenFight, BackToRecap, FightPrev, FightNext, RoundCell,
                       SummarySource, SummaryPotion, RecapPotion }
    private readonly record struct HotRegion(Rect2 R, Hot Kind, int A, int B, int C);
    private readonly List<HotRegion> _hot = new();
    private Vector2 _mouse = new(-1e6f, -1e6f);
    private GroupDetail? _hoverDetail;
    private (Hot, int, int, int)? _hoverKey;

    // Colours: Design tokens (Ui/Design.cs), named for their use here.
    private static Color SPanel => Design.Button;
    private static Color SEdge => Design.Edge;
    private static Color SInk => Design.Ink;
    private static Color SMuted => Design.Muted;
    private static Color SGold => Design.Gold;
    private static Color SHp => Design.TakenText;
    private static Color SDealt => Design.Dealt;
    private static Color STaken => Design.Taken;
    private static Color STrack => Design.Inset;
    private static Color SCard => Design.Panel;
    private static Color SCardEdge => Design.Rule;
    private static Color SLine => Design.Axis;
    private static Color SFoe => Design.FoeFill;
    private static Color SBossTint => Design.Alpha(Design.Gold, 0.08f);
    private static Color SRestBar => Design.Rest;
    private static readonly (string Label, Color Bg, Color Value)[] STiles =
    {
        ("DEALT", Design.TileDealt, Design.Dealt),   // drawn in the player's class colour (C1): see RenderPlayerCard
        ("TAKEN", Design.TileTaken, Design.TakenText),
        ("HEALED", Design.TileHealed, Design.Healed),
        ("SAVED", Design.TileSaved, Design.Saved),
    };

    // ===== Input =====

    // Called from UpdateMouse with the cursor (local) and a fresh left press.
    private void ScreenMouse(Vector2 m, bool pressed)
    {
        _mouse = m;
        if (!pressed || !HotLive) return;
        for (int i = _hot.Count - 1; i >= 0; i--)
        {
            var h = _hot[i];
            if (!h.R.HasPoint(m)) continue;
            switch (h.Kind)
            {
                case Hot.RoundToggle:
                    _fold.Toggle(h.A);
                    if (_fold.IsOpen(h.A) && _fv != null) _revealRound = RoundIndex(_fv, h.A);   // show the lines it opened
                    return;
                case Hot.ExpandAll:
                    if (_fv != null)
                    {
                        var rounds = RoundNumbers(_fv);
                        if (_fold.AllOpen(rounds)) _fold.CollapseAll(rounds); else _fold.ExpandAll(rounds);
                    }
                    return;
                case Hot.RoundCell:   // a round in the per-round chart: open and highlight it in the log, and show it
                    _fold.Open(h.A);
                    _fold.Highlight = h.A;
                    _revealRound = _fv != null ? RoundIndex(_fv, h.A) : -1;
                    return;
                case Hot.Fight:
                case Hot.OpenFight: OpenFight(h.A); return;
                case Hot.FightPrev: OpenFight(Math.Max(1, _openFight - 1)); return;
                case Hot.FightNext: OpenFight(_openFight + 1); return;
                case Hot.BackToRecap: _openFight = 0; return;
            }
        }
    }

    // The wheel scrolls the combat log, two items a notch, when it is taller than its panel. False when no fight
    // screen is up (the caller scrolls the log as before).
    private bool WheelLog(int delta)
    {
        if (SummaryMode && !_summaryLog) return false;
        if (!SummaryMode && !HotLive) return false;
        if (RecapMode && _openFight <= 0 && !_summaryLog) return true;   // the recap has nothing to scroll
        if (!_logScrollable) return true;
        _logFirst = Math.Max(0, _logFirst + 2 * Math.Sign(delta));
        _logFollow = false;   // back at the bottom, a live log follows again (clamped on the next render)
        return true;
    }

    private void OpenFight(int fight)
    {
        int n = Run?.FightCount ?? 0;
        if (n <= 0) return;
        _openFight = Math.Clamp(fight, 1, n);
    }

    // Leaving the recap (closing the view) returns it to the overview next time.
    public void ResetScreens()
    {
        _openFight = 0; _hoverDetail = null; _hoverKey = null; _mouse = new Vector2(-1e6f, -1e6f);
        _foldKey = (LogMode.Stored, -1);   // the next fight screen starts with fresh fold state and scroll
        _chartHits.Clear();
    }

    // The hover card for whatever the cursor is over (a round row, a source row, "Everything else", a fight
    // column), as of the last UpdateMouse. The same GroupDetail is returned while the cursor stays on one thing,
    // so the tooltip only lays out once.
    public bool TryGetHover(out GroupDetail detail)
    {
        detail = null!;
        if (!Visible || !HotLive) return false;
        for (int i = _hot.Count - 1; i >= 0; i--)
        {
            var h = _hot[i];
            if (h.Kind is not (Hot.Row or Hot.Source or Hot.Rest or Hot.Fight or Hot.RoundCell or Hot.SummarySource or Hot.SummaryPotion
                    or Hot.RecapPotion)
                || !h.R.HasPoint(_mouse)) continue;
            var key = (h.Kind, h.A, h.B, h.C);
            if (_hoverKey != key || _hoverDetail == null)
            {
                _hoverDetail = BuildHover(h);
                _hoverKey = key;
            }
            if (_hoverDetail == null) return false;
            detail = _hoverDetail;
            return true;
        }
        _hoverKey = null;
        return false;
    }

    private GroupDetail? BuildHover(HotRegion h)
    {
        try
        {
            switch (h.Kind)
            {
                case Hot.Row when _fv != null && h.A < _fv.Rounds.Count && h.B < _fv.Rounds[h.A].Rows.Count:
                    return FightRounds.RowDetail(_fv.Rounds[h.A].Rows[h.B], _fv.Rounds[h.A].Round, PlayerName);
                case Hot.Source when Run != null && _recapRows[h.A, h.B] is { } rows && h.C < rows.Count:
                    return RecapRows.SourceDetail(PlayerName(h.A), h.B == 1, rows[h.C], Run.SourceByFight(h.A, h.B == 1, rows[h.C].Name));
                case Hot.Rest when _recapRest[h.A, h.B] is { } rest && _recapSnap != null:
                    var ps = _recapSnap.PerPlayer[h.A];
                    return RecapRows.RestDetail(PlayerName(h.A), h.B == 1, rest, h.B == 1 ? ps.TakenTotal : ps.DealtTotal);
                case Hot.RoundCell when h.C >= 0 && h.C < _chartRows.Count:
                    // The in-combat chart's card for this player's round.
                    return GroupDetails.ForRound(_chartRows[h.C], _labelsNow, Math.Max(1, _fvPlayers), h.B, showPct: false, maxRows: 8);
                case Hot.SummarySource when _summarySnap != null:
                    return SummaryDetail(_summarySnap, h.A == 1, h.B);
                case Hot.SummaryPotion when _summarySnap != null:
                    return SummaryDetail(_summarySnap, null, h.A);
                case Hot.RecapPotion when _recapSnap != null && h.A < _recapSnap.PerPlayer.Length && h.B < _recapSnap.PerPlayer[h.A].Potions.Count:
                    return RecapRows.SummarySourceDetail(PlayerName(h.A), null, _recapSnap.PerPlayer[h.A].Potions[h.B], 0);
                case Hot.Fight when h.A - 1 < _cols.Count && Run != null:
                    return RecapRows.FightDetail(_cols[h.A - 1], Run.Labels, Run.PlayerCount);
            }
        }
        catch (Exception ex) { ErrorLog.Once("screen hover", ex); }
        return null;
    }

    private string[] _labelsNow = Array.Empty<string>();
    private string PlayerName(int slot) => GroupDetails.PlayerLabel(_labelsNow, slot);

    private void AddHot(Hot kind, float x, float y, float w, float h, int a = 0, int b = 0, int c = 0) =>
        _hot.Add(new HotRegion(new Rect2(x, y, w, h), kind, a, b, c));

    // ===== Shared drawing =====

    private Label Text(ref int cur, string text, float x, float y, int size, Color color, FontRole role = FontRole.Body,
                       float width = 0f, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        var l = width > 0f ? Next(ref cur, size, color, role, text, width) : Next(ref cur, size, color, role);
        if (width <= 0f) l.Text = text;
        l.HorizontalAlignment = align;
        l.SetPosition(new Vector2(x, y));
        if (width > 0f) l.SetSize(new Vector2(width, 0f));
        return l;
    }

    // A pill button (text centred) that records a click region.
    private void Button(ref int cur, ref int boxCur, string text, STS2_DamageCharts.Share.Box b, float k, Hot kind, int a = 0, int c = 0)
    {
        Box(ref boxCur, b.X, b.Y, b.W, b.H, Design.Button, Design.Edge, 1f, Design.Space.S * k);
        var l = Text(ref cur, text, b.X, b.Y + (b.H - LineHeight(Design.Type.Body)) * 0.5f, Design.Type.Body, Design.Ink, FontRole.Bold, b.W,
            HorizontalAlignment.Center);
        AddHot(kind, b.X, b.Y, b.W, b.H, a, c);
    }

    // Set by the mod: each player's class icon (res://, GameArt.ClassIconPath) and, in combat, this fight's meta (for
    // the enemy badge's art). Null entries / fields draw the fallbacks.
    public string?[] PlayerIcons = Array.Empty<string?>();
    public FightMeta? LiveFight;

    // A player's class badge: the character's own class icon inside a ring in the class colour, else a plain disc in
    // the class colour (R2: no letters).
    private void PlayerBadge(ref int cur, ref int boxCur, ref int iconCur, int slot, float x, float y, float d, Color[] palette)
    {
        var c = palette[Math.Clamp(slot, 0, palette.Length - 1)];
        string? path = slot >= 0 && slot < PlayerIcons.Length ? PlayerIcons[slot] : null;
        var cv = new LogCanvas(this, cur, boxCur, iconCur);
        LogRowPainter.PlayerBadge(cv, path != null ? LoadTex(path) : null, c, x, y, d);
        cv.Done(ref cur, ref boxCur, ref iconCur);
    }

    // An enemy's square badge, dark red with an HP-red edge. The game has no per-monster portraits, so it shows the
    // fight's room art (GameArt.EnemyIconCandidates: the boss's map icon, the elite or monster room icon), else the
    // attack intent's sword.
    private void FoeBadge(ref int cur, ref int boxCur, ref int iconCur, string? name, float x, float y, float d)
    {
        var cv = new LogCanvas(this, cur, boxCur, iconCur);
        LogRowPainter.FoeBadge(cv, _foeTex ?? GameAssets.IntentAttackIcon(10), x, y, d);
        cv.Done(ref cur, ref boxCur, ref iconCur);
    }

    // The enemy badge art for the fight on screen, resolved once per meta (paths existence-checked by LoadTex).
    private Texture2D? _foeTex;
    private FightMeta? _foeTexMeta;
    private bool _foeTexResolved;
    private void ResolveFoeArt(FightMeta? meta)
    {
        if (_foeTexResolved && ReferenceEquals(meta, _foeTexMeta)) return;
        _foeTexMeta = meta; _foeTexResolved = true; _foeTex = null;
        try
        {
            // No meta (a fight stored before it was captured): the plain monster room icon, never initials if it loads.
            var candidates = meta == null
                ? GameArt.EnemyIconCandidates(FightKind.Unknown, null, null)
                : GameArt.EnemyIconCandidates(meta.Kind, meta.EncounterId, meta.BossNodePath);
            foreach (var p in candidates)
                if (LoadTex(p) is { } t) { _foeTex = t; break; }
        }
        catch { _foeTex = null; }
    }

    // A recap fight's footer marker (boss icon / elite room icon), cached per fight meta; null = draw the letter.
    private readonly Dictionary<FightMeta, Texture2D?> _markerTex = new();
    private Texture2D? MarkerTex(FightMeta meta)
    {
        if (_markerTex.TryGetValue(meta, out var t)) return t;
        t = null;
        try
        {
            foreach (var p in GameArt.MarkerCandidates(meta))
                if (LoadTex(p) is { } x) { t = x; break; }
        }
        catch { }
        if (_markerTex.Count > 256) _markerTex.Clear();
        _markerTex[meta] = t;
        return t;
    }

    // The ability slot's art: the hit's own (a card portrait, a power / relic / potion icon, an orb) when it has one,
    // the Buffer or heal icon, a name lookup, else the attack intent for a monster's plain attack. `cover` = a card
    // portrait, cropped to fill the square slot.
    private Texture2D? AbilityIcon(RoundRow row, out bool cover)
    {
        cover = false;
        try
        {
            // A heal shows what healed (Burning Blood's icon, a potion, a card); the generic + only when unknown.
            if (row.Kind == HitKind.Healed)
            {
                if (row.Icon != null && LoadTex(row.Icon) is { } src) { cover = GameArt.IsCardPortrait(row.Icon); return src; }
                return HealIcon();
            }
            if (row.Kind == HitKind.Buffered && GameAssets.Enabled) return LoadTex(EBufferIcon);
            if (row.Icon != null && LoadTex(row.Icon) is { } own) { cover = GameArt.IsCardPortrait(row.Icon); return own; }
            if (row.Ability != null && FallbackIcon(row.Ability, row.Amount, false) is { } byName) return byName;
            if (row.IsTaken || row.Ability == null) return GameAssets.IntentAttackIcon((int)Math.Min(row.Amount, int.MaxValue));
        }
        catch { }
        return null;
    }

    // ===== Fight screen =====

    private void RenderFightScreen(ref int cur, ref int barCur, ref int iconCur, ref int boxCur, IReadOnlyList<Hit> hits,
                                   int playerCount, Color[] palette, float top, string title, string? subtitle, bool live,
                                   FightMeta? meta)
    {
        float k = _fontScale;
        ResolveFoeArt(meta);
        var fv = EnsureFight(hits, playerCount);
        int fights = Run?.FightCount ?? 0;
        var P = ScreenLayout.Fight(_w, _h, UiScaleMul, playerCount, live, !live && _openFight > 1, !live && _openFight < fights);

        // Header: [‹ Run recap] title / subtitle  ...  [‹ Fight n-1] [Fight n+1 ›]
        if (!live)
        {
            Button(ref cur, ref boxCur, "‹ Run recap", P.Back, k, Hot.BackToRecap);
            if (!P.Next.IsEmpty) Button(ref cur, ref boxCur, $"Fight {_openFight + 1} ›", P.Next, k, Hot.FightNext);
            if (!P.Prev.IsEmpty) Button(ref cur, ref boxCur, $"‹ Fight {_openFight - 1}", P.Prev, k, Hot.FightPrev);
        }
        Text(ref cur, title, P.Title.X, P.Title.Y, Design.Type.Title, Design.Gold, FontRole.Bold, P.Title.W);
        string sub = subtitle ?? $"{RecapRows.Count(fv.Rounds.Count, "round")} · {fv.TotalDealt} dealt · {fv.TotalTaken} taken";
        // A fight read back from the runs file after Continue: its totals are there, its art is not, and maybe no log.
        if (meta is { Restored: true }) sub += hits.Count == 0 ? " · from the runs file, no combat log kept" : " · from the runs file";
        Text(ref cur, sub, P.Subtitle.X, P.Subtitle.Y, Design.Type.Body, Design.Muted, width: P.Subtitle.W);

        // ----- Sidebar: this fight per player (one split bar each, one scale), then damage per round -----
        var tb = P.Totals;
        PanelBg(ref boxCur, tb.X, tb.Y, tb.W, tb.H, k);
        float ix = tb.X + Design.Space.M * k, iw = tb.W - 2f * Design.Space.M * k;
        Text(ref cur, "This fight", ix, tb.Y + Design.Space.M * k, Design.Type.Heading, Design.Gold, FontRole.Bold, iw);
        float capY = tb.Y + (Design.Space.M + ScreenLayout.LineH(Design.Type.Heading) + Design.Space.XS) * k;
        Text(ref cur, "TAKEN", ix, capY, Design.Type.Small, Design.Muted, width: iw * 0.5f);
        Text(ref cur, "DEALT", ix + iw * 0.5f, capY, Design.Type.Small, Design.Muted, width: iw * 0.5f, align: HorizontalAlignment.Right);
        float ry = P.TotalsRowsY, nameH = LineHeight(Design.Type.Body), dot = Design.Space.S * k;
        for (int s = 0; s < playerCount; s++)
        {
            var name = Text(ref cur, PlayerName(s), ix + dot + Design.Space.XS * k, ry, Design.Type.Body, s == LocalSlotNow ? Design.Gold : Design.Ink,
                FontRole.Body, iw - 2f * (dot + Design.Space.XS * k), HorizontalAlignment.Center);
            float nameW = Math.Min(MeasureLabel(name), iw - 2f * (dot + Design.Space.XS * k));
            Box(ref boxCur, ix + iw * 0.5f - nameW * 0.5f - dot - Design.Space.XS * k, ry + (nameH - dot) * 0.5f, dot, dot,
                palette[Math.Clamp(s, 0, palette.Length - 1)], default, 0f, dot * 0.5f);
            SplitBar(ref cur, ref boxCur, ref barCur, ix, ry + nameH, iw, P.TotalsPitch - nameH - Design.Space.XS * k,
                s < fv.Taken.Length ? fv.Taken[s] : 0, s < fv.Dealt.Length ? fv.Dealt[s] : 0, fv.MaxPlayer, k,
                palette[Math.Clamp(s, 0, palette.Length - 1)]);
            ry += P.TotalsPitch;
        }

        // ----- Combat log: fresh per fight (L2: stored fights open collapsed; live, the newest round open at the bottom) -----
        var mode = live ? LogMode.Live : LogMode.Stored;
        // A round hovered in the per-round chart (last frame's cells) shows open and highlighted, scrolled into view.
        int peek = int.MinValue;
        foreach (var (r, round) in _chartHits) if (r.HasPoint(_mouse)) { peek = round; break; }
        if (peek != _fold.Peek && peek != int.MinValue) _revealRound = RoundIndex(fv, peek);
        _fold.Peek = peek;

        // The log's window is worked out before the chart, which dims the rounds the log isn't showing.
        float gx = P.Log.X, gw = P.Log.W, listTop = P.Log.Y, viewH = Math.Max(FightLog.SummaryH, P.Log.H / k);
        var (items, shown) = PrepareLog(fv, mode, FightKey(mode, _openFight, meta), hits.Count, viewH);
        var inView = new HashSet<int>();
        for (int i = _logFirst; i < _logFirst + shown; i++) if (items[i].RoundIndex >= 0) inView.Add(fv.Rounds[items[i].RoundIndex].Round);

        // The per-round chart: the in-combat chart's algorithm and look (RoundChart + RoundChartPainter, full style)
        // over every round of the fight. Rounds the log has scrolled away from are dimmed; the highlighted round gets
        // a gold band. Hover a player's cell for that round's card (as in combat) and to preview the round in the log;
        // click it to open the round there.
        bool legend = P.ChartLegend;
        _chartHits.Clear();
        if (!P.Chart.IsEmpty)
        {
            float x0 = P.Chart.X, py = P.Chart.Y, sideW = P.Chart.W, p2H = P.Chart.H;
            PanelBg(ref boxCur, x0, py, sideW, p2H, k);
            float cix = 6f * k, ciy = 5f * k;
            var cv = new ChartCanvas(this, cur, barCur, iconCur);
            RoundChartPainter.Title(cv, x0 + 8f * k + cix, py + 4f * k + ciy, false, _eNative,
                playerCount == 1 ? palette[0] : UiTheme.Cream);
            if (legend) RoundChartPainter.Legend(cv, _labelsNow, playerCount, palette, x0 + 8f * k + cix, py + 20f * k + ciy, sideW - 16f * k - 2f * cix, k);
            var pr = RoundChart.PlotRect(sideW, p2H, k, cix, ciy, false, legend);
            var plot = new ChartBox(x0 + pr.X, py + pr.Y, pr.W, pr.H);
            var rows = _chartRows;
            bool dimOut = _logScrollable;
            var layout = RoundChart.Build(rows, playerCount, plot, k, false, 0, rows.Count, RoundChart.MaxGroups,
                i => dimOut && !inView.Contains(rows[i].Round));
            RoundChartPainter.Paint(cv, layout, palette, k, layout.CellAt(_mouse.X, _mouse.Y));
            cur = cv.Cur; barCur = cv.BarCur; iconCur = cv.IconCur;
            float hx0 = float.MaxValue, hx1 = float.MinValue;
            foreach (var c in layout.Cells)
            {
                AddHot(Hot.RoundCell, c.Box.X, c.Box.Y, c.Box.W, c.Box.H, c.Round, c.Slot, c.RowIndex);
                _chartHits.Add((new Rect2(c.Box.X, c.Box.Y, c.Box.W, c.Box.H), c.Round));
                if (_fold.IsHighlighted(c.Round)) { hx0 = Math.Min(hx0, c.Box.X); hx1 = Math.Max(hx1, c.Box.X + c.Box.W); }
            }
            if (hx1 > hx0)
                Box(ref boxCur, hx0, plot.Y, hx1 - hx0, plot.H, Design.Alpha(Design.Gold, 0.07f), SGold, 1f, Design.Space.XS * k);
        }

        RenderCombatLog(ref cur, ref barCur, ref iconCur, ref boxCur, fv, items, shown, CombatLogLayout.Columns(gx, gw, k),
            P.LogHeader.Y + Design.Space.XS * k, listTop, palette, k, mode, hits, meta);
    }

    private int LocalSlotNow;

    // The shared chart painter's canvas over this view's pools. Translucent text (dimmed rounds, the faint value
    // labels) fades through SelfModulate, since the takeover draws its labels opaque.
    private sealed class ChartCanvas : IRoundChartCanvas
    {
        private readonly DamageDetailView _v;
        public int Cur, BarCur, IconCur;
        public ChartCanvas(DamageDetailView v, int cur, int barCur, int iconCur) { _v = v; Cur = cur; BarCur = barCur; IconCur = iconCur; }

        public void Rect(ChartBox b, Color c, bool under)
        {
            var r = _v.NextBar(ref BarCur);
            r.Color = TakenFill.Paint(r, c, b.W, b.H, _v._fontScale);
            r.SetPosition(new Vector2(b.X, b.Y));
            r.SetSize(new Vector2(b.W, b.H));
        }

        public void Icon(ChartBox b, string path, float alpha)
        {
            var tex = _v.LoadTex(path);
            if (tex == null) return;
            var ic = _v.NextIcon(ref IconCur);
            ic.Texture = tex;
            if (GameArt.IsCardPortrait(path)) ic.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;
            ic.Modulate = Design.Alpha(Colors.White, alpha);
            ic.SetPosition(new Vector2(b.X, b.Y));
            ic.SetSize(new Vector2(b.W, b.H));
        }

        public float Text(string text, float x, float y, int size, Color c, ChartText role, float width = 0f, bool center = false)
        {
            var fr = role == ChartText.Legend ? FontRole.Bold : FontRole.Numeric;
            var l = _v.Text(ref Cur, text, x, y, size, c, fr, width, center ? HorizontalAlignment.Center : HorizontalAlignment.Left);
            if (c.A < 0.999f) l.SelfModulate = Design.Alpha(Colors.White, c.A);
            return width > 0f ? width : MeasureLabel(l);
        }
    }

    // ===== Run recap =====

    private void RenderRecapScreen(ref int cur, ref int barCur, ref int iconCur, ref int boxCur, SourceSnapshot snap,
                                   Color[] palette, float top)
    {
        float k = _fontScale;
        int players = Math.Clamp(snap.PlayerCount, 1, 8);
        if ((Run?.FightCount ?? 0) == 0) { RenderEmptyRecap(ref cur, ref barCur, ref iconCur, ref boxCur, palette); return; }

        // Cards are sized to their content (RecapRows.FitCards): top 8 sources with one or two players, top 4 with
        // more, and the act chart sits right below them (ScreenLayout.Recap).
        var dc = new int[players]; var tc = new int[players];
        bool anyPotions = false;
        for (int s = 0; s < players && s < snap.PerPlayer.Length; s++)
        {
            dc[s] = snap.PerPlayer[s].Dealt.Count; tc[s] = snap.PerPlayer[s].Taken.Count;
            anyPotions |= snap.PerPlayer[s].Potions.Count > 0;
        }
        // The recap shrinks when its cards at their smallest and the chart don't fit at the screens' scale (G3).
        k = ScreenLayout.RecapK(_w, _h, UiScaleMul, RecapRows.FitCards(players, dc, tc, anyPotions, 0f).Height);
        _fontScale = k;   // restored by RenderScreens
        float availCards = ScreenLayout.RecapCardsRoom(_h, k);
        var fit = RecapRows.FitCards(players, dc, tc, anyPotions, availCards);
        if (!ReferenceEquals(snap, _recapSnap) || fit.Top != _recapTop)
        {
            _recapSnap = snap;
            _recapTop = fit.Top;
            _cols = Run?.FightColumns() ?? new List<FightColumn>();
            for (int s = 0; s < players; s++)
            {
                var ps = s < snap.PerPlayer.Length ? snap.PerPlayer[s] : new PlayerSources();
                _recapRows[s, 0] = RecapRows.Top(ps.Dealt, ps.DealtTotal, fit.Top, out var rd);
                _recapRest[s, 0] = rd;
                _recapRows[s, 1] = RecapRows.Top(ps.Taken, ps.TakenTotal, fit.Top, out var rt);
                _recapRest[s, 1] = rt;
            }
            _hoverKey = null;
        }

        long allDealt = 0, allTaken = 0;
        for (int s = 0; s < players && s < snap.PerPlayer.Length; s++) { allDealt += snap.PerPlayer[s].DealtTotal; allTaken += snap.PerPlayer[s].TakenTotal; }
        var R = ScreenLayout.Recap(_w, _h, UiScaleMul, players, fit.Height * k, k);
        Text(ref cur, "Run Recap", R.Title.X, R.Title.Y, Design.Type.Title, SGold, FontRole.Bold, R.Title.W);
        Text(ref cur, $"{RecapRows.Count(_cols.Count, "fight")} · {allDealt} dealt · {allTaken} taken", R.Subtitle.X, R.Subtitle.Y,
            Design.Type.Body, SMuted, width: R.Subtitle.W);

        // ----- Player cards -----
        float cardH = fit.Height * k;
        for (int s = 0; s < players; s++)
        {
            var ps = s < snap.PerPlayer.Length ? snap.PerPlayer[s] : new PlayerSources();
            var cb = R.Cards[s];
            RenderPlayerCard(ref cur, ref barCur, ref iconCur, ref boxCur, s, ps, cb.X, cb.Y, cb.W, cb.H,
                fit.RowH * k, anyPotions, palette, k);
        }
        float chartY = R.Chart.Y, chartH = R.Chart.H;

        // ----- Damage per floor of the act (clear of the back button at the bottom left) -----
        PanelBg(ref boxCur, R.Chart.X, chartY, R.Chart.W, chartH, k);
        RenderActChart(ref cur, ref barCur, ref iconCur, ref boxCur, R.Chart, players, palette, k);
    }

    // No fight recorded yet: the title, one line where the player cards go, and the act chart (all floors dashed or
    // "no data", with its floor caption), so C always shows something out of combat.
    private void RenderEmptyRecap(ref int cur, ref int barCur, ref int iconCur, ref int boxCur, Color[] palette)
    {
        var (R, msg) = ScreenLayout.RecapEmpty(_w, _h, UiScaleMul);
        float k = R.K;
        _fontScale = k;   // restored by RenderScreens
        _cols = new List<FightColumn>();
        _recapSnap = null;
        Text(ref cur, "Run Recap", R.Title.X, R.Title.Y, Design.Type.Title, SGold, FontRole.Bold, R.Title.W);
        Text(ref cur, "0 fights", R.Subtitle.X, R.Subtitle.Y, Design.Type.Body, SMuted, width: R.Subtitle.W);
        var panel = R.Cards[0];
        PanelBg(ref boxCur, panel.X, panel.Y, panel.W, panel.H, k);
        Text(ref cur, ScreenLayout.EmptyRecapLine, msg.X, msg.Y, Design.Type.Body, SMuted, width: msg.W, align: HorizontalAlignment.Center);
        PanelBg(ref boxCur, R.Chart.X, R.Chart.Y, R.Chart.W, R.Chart.H, k);
        RenderActChart(ref cur, ref barCur, ref iconCur, ref boxCur, R.Chart, players: 1, palette, k);
    }

    // The current act, the acts seen this run (by index) and where tracking began: set by the mod; ActChart.Pick
    // chooses the act to chart from them.
    public ActInfo Act { get; set; } = new(0, 1, 0, false);
    public IReadOnlyDictionary<int, ActInfo> ActsSeen { get; set; } = new Dictionary<int, ActInfo>();
    public TrackStart? TrackStart { get; set; }

    // One slot per floor of the act (ScreenLayout.ActChart): a fight's floor gets its players' bars on the centre line
    // (dealt above in the class colour, taken below, striped), the boss / elite marker under it, and the fight's hover
    // card and click; a floor passed without a fight and a floor ahead get a dashed slot (ahead fainter).
    private void RenderActChart(ref int cur, ref int barCur, ref int iconCur, ref int boxCur, STS2_DamageCharts.Share.Box chart, int players,
                                Color[] palette, float k)
    {
        var act = ActChart.Pick(Act, ActsSeen, _cols, TrackStart);
        var (kinds, fightAt) = ActChart.Slots(act, _cols);
        long maxD = 0, maxT = 0;
        foreach (int j in fightAt)
        {
            if (j < 0) continue;
            var c = _cols[j];
            for (int s = 0; s < players; s++)
            {
                if (s < c.Dealt.Length) maxD = Math.Max(maxD, c.Dealt[s]);
                if (s < c.Taken.Length) maxT = Math.Max(maxT, c.Taken[s]);
            }
        }
        var P = ScreenLayout.ActChart(chart, k, act.Floors, maxD, maxT);
        Text(ref cur, ActChart.Title(act), P.Title.X, P.Title.Y, Design.Type.Heading, SInk, FontRole.Bold, P.Title.W);
        Text(ref cur, ActChart.Caption(act), P.Caption.X, P.Caption.Y, Design.Type.Small, SMuted, width: P.Caption.W,
            align: HorizontalAlignment.Right);
        string note = ActChart.Note(Array.IndexOf(kinds, FloorSlot.Unknown) >= 0);
        Text(ref cur, note, P.Note.X, P.Note.Y, Design.Type.Small, SMuted, width: P.Note.W);

        for (int i = 0; i < P.Slots.Length; i++)
        {
            var slot = P.Slots[i];
            var lb = P.Labels[i];
            int floor = i + 1;
            if (kinds[i] == FloorSlot.Fight && fightAt[i] >= 0)
            {
                var c = _cols[fightAt[i]];
                var hot = new Rect2(slot.X, slot.Y, slot.W, lb.Bottom - slot.Y);
                if (c.Meta.Kind == FightKind.Boss) Box(ref boxCur, slot.X, slot.Y, slot.W, slot.H, SBossTint, default, 0f, Design.Space.XS * k);
                if (hot.HasPoint(_mouse)) Box(ref boxCur, slot.X, slot.Y, slot.W, slot.H, Design.Hover, default, 0f, Design.Space.XS * k);
                float pg = Math.Max(1f, ScreenLayout.ActSlotGap * k);
                float barW = Math.Max(1f, Math.Min((slot.W * ScreenLayout.GhostShare - pg * (players - 1)) / players, Design.Icon.Small * k));
                float group = players * barW + (players - 1) * pg, bx = slot.X + (slot.W - group) * 0.5f;
                for (int s = 0; s < players; s++)
                {
                    float dh = (float)((s < c.Dealt.Length ? c.Dealt[s] : 0) * P.PxPerDamage);
                    float th = (float)((s < c.Taken.Length ? c.Taken[s] : 0) * P.PxPerDamage);
                    var pc = palette[Math.Clamp(s, 0, palette.Length - 1)];
                    if (dh > 0.5f) Box(ref boxCur, bx, P.LineY - dh, barW, dh, pc, default, 0f, Design.Space.XS * k * 0.5f, true, true);
                    if (th > 0.5f) Box(ref boxCur, bx, P.LineY + Math.Max(1f, k), barW, th, STaken, default, 0f, Design.Space.XS * k * 0.5f, true, true);
                    bx += barW + pg;
                }
                var marker = c.Meta.Kind is FightKind.Boss or FightKind.Elite ? MarkerTex(c.Meta) : null;
                if (marker != null)
                {
                    float ms = Math.Min(Design.Icon.Small * k, Math.Min(lb.W, lb.H + Design.Space.XS * k));
                    var ic = NextIcon(ref iconCur);
                    ic.Texture = marker;
                    ic.SetPosition(new Vector2(lb.X + (lb.W - ms) * 0.5f, lb.Y)); ic.SetSize(new Vector2(ms, ms));
                }
                else FloorLabel(ref cur, lb, floor, act, c.Meta.Kind, P.LabelEvery, true);
                AddHot(Hot.Fight, hot.Position.X, hot.Position.Y, hot.Size.X, hot.Size.Y, c.Fight);
            }
            else if (kinds[i] == FloorSlot.Unknown)
            {
                // No data: a solid line on the centre line instead of a dashed slot (different shape, own token).
                var g = P.Ghosts[i];
                float t = Math.Max(1f, Design.Dashes.Width * k * 2f);
                Dash(ref barCur, g.X, P.LineY - t, g.W, t, Design.SlotUnknown);
                FloorLabel(ref cur, lb, floor, act, FightKind.Unknown, P.LabelEvery, false);
            }
            else
            {
                DashedSlot(ref barCur, P.Ghosts[i], kinds[i] == FloorSlot.Ahead ? Design.SlotAhead : Design.SlotPassed, k);
                FloorLabel(ref cur, lb, floor, act, FightKind.Unknown, P.LabelEvery, false);
            }
        }
        var axis = NextBar(ref barCur);
        axis.Color = SLine;
        axis.SetPosition(new Vector2(P.Plot.X, P.LineY)); axis.SetSize(new Vector2(P.Plot.W, Math.Max(1f, k)));
    }

    // A floor's number under its slot: gold for the floor reached, faint for floors ahead; elites "E" and bosses "B"
    // when their marker art is missing. With narrow slots only every LabelEvery-th floor (and the current one).
    private void FloorLabel(ref int cur, STS2_DamageCharts.Share.Box lb, int floor, ActInfo act, FightKind kind, int every, bool fight)
    {
        bool current = floor == act.Floor;
        if (!current && kind == FightKind.Unknown && (floor - 1) % every != 0 && floor != act.Floors) return;
        // Always the floor number (R2: no letters); an elite's number is red text, a boss's bold gold.
        string text = floor.ToString();
        // Text tokens (C3): the floor reached gold, floors behind ink, floors ahead muted (fainter).
        var color = current || kind == FightKind.Boss ? SGold : floor > act.Floor ? SMuted : kind == FightKind.Elite ? Design.TakenText : SInk;
        Text(ref cur, text, lb.X, lb.Y, Design.Type.Small, color, fight ? FontRole.Bold : FontRole.Body, lb.W, HorizontalAlignment.Center);
    }

    // A dashed placeholder: the top and both sides of the box (open at the bottom, standing on the centre line).
    private void DashedSlot(ref int barCur, STS2_DamageCharts.Share.Box g, Color color, float k)
    {
        if (g.IsEmpty) return;
        float dash = Design.Dashes.Dash * k, gap = Design.Dashes.Gap * k, t = Math.Max(1f, Design.Dashes.Width * k);
        for (float x = g.X; x < g.Right; x += dash + gap) Dash(ref barCur, x, g.Y, Math.Min(dash, g.Right - x), t, color);
        for (float y = g.Y; y < g.Bottom; y += dash + gap)
        {
            float h = Math.Min(dash, g.Bottom - y);
            Dash(ref barCur, g.X, y, t, h, color);
            Dash(ref barCur, g.Right - t, y, t, h, color);
        }
    }

    private void Dash(ref int barCur, float x, float y, float w, float h, Color color)
    {
        var r = NextBar(ref barCur);
        r.Color = TakenFill.Paint(r, color, w, h, _fontScale);
        r.SetPosition(new Vector2(x, y)); r.SetSize(new Vector2(w, h));
    }

    private int _recapTop = RecapRows.TopSources;

    // One player's card, laid out to RecapRows.CardBase: badge row 40, tiles 46 + 8, block line 22, an optional potions
    // line 20 (kept on every card when anyone used a potion, so cards line up), then the two source lists.
    private void RenderPlayerCard(ref int cur, ref int barCur, ref int iconCur, ref int boxCur, int slot, PlayerSources ps,
                                  float x, float y, float w, float h, float rowH, bool potionsLine, Color[] palette, float k)
    {
        PanelBg(ref boxCur, x, y, w, h, k);
        float p = 14f * k, ix = x + p, iw = w - 2f * p, cy = y + 12f * k;
        PlayerBadge(ref cur, ref boxCur, ref iconCur, slot, ix, cy, 30f * k, palette);
        Text(ref cur, PlayerName(slot), ix + 40f * k, cy + 4f * k, Design.Type.Title, slot == LocalSlotNow ? SGold : SInk, FontRole.Bold, iw - 40f * k);
        cy += 40f * k;

        // Tiles: Dealt, Taken, Healed, Saved.
        float tg = 6f * k, tw = (iw - 3f * tg) / 4f, th = 46f * k;
        long[] vals = { ps.DealtTotal, ps.TakenTotal, ps.HealTotal, ps.BufferedTotal };
        Color dealer = palette.Length > 0 ? palette[Math.Clamp(slot, 0, palette.Length - 1)] : Design.Dealt;
        for (int i = 0; i < 4; i++)
        {
            float tx = ix + i * (tw + tg);
            // DEALT is the player's class colour (C1); the others keep their tokens.
            Color bg = i == 0 ? Design.TileOf(dealer) : STiles[i].Bg, value = i == 0 ? dealer : STiles[i].Value;
            Box(ref boxCur, tx, cy, tw, th, bg, default, 0f, Design.Space.S * k);
            Text(ref cur, STiles[i].Label, tx + 7f * k, cy + 5f * k, Design.Type.Small, SMuted, width: tw - 10f * k);
            Text(ref cur, CountText(vals[i], 2), tx + 7f * k, cy + 18f * k, Design.Type.Title, value, FontRole.Numeric, tw - 10f * k);
        }
        cy += th + 8f * k;
        Text(ref cur, BlockText(ps.BlockTotal, ps.AbsorbedTotal), ix, cy, Design.Type.Small, SMuted, width: iw);
        cy += 22f * k;
        if (potionsLine)
        {
            // The potions used: their icons (game art, R2), "×N" when more than once, "+N" past the card's width;
            // hover one for its name. Nothing for a player who used none (the row stays so cards line up).
            float potH = RecapRows.PotionsLine * k, icon = Design.Icon.Small * k, mid = cy + potH * 0.5f, px = ix;
            var (shown, more) = RecapRows.PotionFit(ps.Potions.Count, iw, k);
            float step = RecapRows.PotionStep(k), smallH = LineHeight(Design.Type.Small);
            for (int i = 0; i < shown; i++)
            {
                var e = ps.Potions[i];
                if ((e.Icon != null ? LoadTex(e.Icon) : null) is { } tex)
                {
                    var ic = NextIcon(ref iconCur);
                    ic.Texture = tex;
                    ic.SetPosition(new Vector2(px, mid - icon * 0.5f)); ic.SetSize(new Vector2(icon, icon));
                }
                else Box(ref boxCur, px, mid - icon * 0.5f, icon, icon, SPanel, SEdge, 1f, Design.Space.XS * k);
                if (e.Total > 1)
                    Text(ref cur, $"×{e.Total}", px + icon + Design.Space.XS * k, mid - smallH * 0.5f, Design.Type.Small, SMuted, FontRole.Numeric);
                AddHot(Hot.RecapPotion, px, cy, step - Design.Space.S * k, potH, slot, i);
                px += step;
            }
            if (more) Text(ref cur, $"+{ps.Potions.Count - shown}", px, mid - smallH * 0.5f, Design.Type.Small, SMuted, FontRole.Numeric);
            cy += potH;
        }

        cy = SourceList(ref cur, ref boxCur, ref iconCur, slot, 0, "TOP DAMAGE DEALT", _recapRows[slot, 0], palette[Math.Clamp(slot, 0, palette.Length - 1)], ix, cy, iw, rowH, k);
        cy += 6f * k;
        SourceList(ref cur, ref boxCur, ref iconCur, slot, 1, "TOP DAMAGE TAKEN", _recapRows[slot, 1], SHp, ix, cy, iw, rowH, k);
    }

    private float SourceList(ref int cur, ref int boxCur, ref int iconCur, int slot, int side, string heading, List<ShareRow>? rows,
                             Color fill, float x, float y, float w, float rowH, float k)
    {
        Text(ref cur, heading, x, y, Design.Type.Small, SMuted);
        y += 20f * k;
        if (rows == null || rows.Count == 0) { Text(ref cur, "—", x, y, Design.Type.Body, SMuted); return y + rowH; }
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            bool hovered = new Rect2(x - 6f * k, y, w + 12f * k, rowH).HasPoint(_mouse);
            if (hovered) Box(ref boxCur, x - 6f * k, y, w + 12f * k, rowH, Design.Hover, default, 0f, Design.Space.XS * k);
            AddHot(r.IsRest ? Hot.Rest : Hot.Source, x - 6f * k, y, w + 12f * k, rowH, slot, side, i);
            float isz = 18f * k, nx = x + isz + 7f * k;
            Texture2D? tex = r.IsRest ? null : (r.Icon != null ? LoadTex(r.Icon) : null) ?? FallbackIcon(r.Name, r.Amount, side == 1);
            if (tex != null)
            {
                var ic = NextIcon(ref iconCur);
                ic.Texture = tex;
                ic.SetPosition(new Vector2(x, y + 2f * k)); ic.SetSize(new Vector2(isz, isz));
            }
            else Box(ref boxCur, x, y + 2f * k, isz, isz, r.IsRest ? SRestBar : SPanel, SEdge, 1f, Design.Space.XS * k);
            float pctW = 32f * k, amtW = 52f * k;
            Text(ref cur, r.Name, nx, y + 1f * k, Design.Type.Body, r.IsRest ? SMuted : SInk, FontRole.Body, Math.Max(10f * k, w - (nx - x) - pctW - amtW - 6f * k));
            Text(ref cur, CountText(r.Amount, 2), x + w - pctW - amtW, y, Design.Type.Body, SInk, FontRole.Numeric, amtW, HorizontalAlignment.Right);
            Text(ref cur, $"{r.Pct}%", x + w - pctW, y + 2f * k, Design.Type.Small, SMuted, width: pctW, align: HorizontalAlignment.Right);
            float by = y + Math.Min(21f * k, rowH - 4f * k), track = w - (nx - x);
            Box(ref boxCur, nx, by, track, 4f * k, STrack, default, 0f, 4f * k * 0.5f);   // a pill: half its height
            float bw = RecapRows.BarWidth(r.Share, track, 2f * k);
            if (bw > 0f) Box(ref boxCur, nx, by, bw, 4f * k, r.IsRest ? SRestBar : fill, default, 0f, 4f * k * 0.5f);
            y += rowH;
        }
        return y;
    }

    // ===== Dispatch (from Render, full view only) =====

    private void RenderScreens(ref int cur, ref int barCur, ref int iconCur, ref int boxCur, SourceSnapshot snap, Color[] palette, float top)
    {
        _hot.Clear();
        _screenFull = true;
                _labelsNow = snap.Labels;
        LocalSlotNow = snap.PlayerCount > 1 ? snap.LocalSlot : -1;
        _eNative = EnsureFrameStyles();
        // Mockup px (1440x810) to screen, times the UI scale; labels are sized in the same px.
        float saved = _fontScale;
        _fontScale = Math.Min(_w / 1440f, _h / 810f) * Math.Clamp(UiScaleMul, 0.5f, 4f);
        try
        {
            // Nothing scrolls on these screens.
            _maxOffset = 0; _visible = 1; _logOffset = 0;
            RenderScrollbar(true, 0f, 0f, -100f, 0f, 0);
            if (RecapMode && _openFight > 0 && Run != null && _openFight <= Run.FightCount)
            {
                Run.TryGetFight(_openFight, out var meta, out _);
                string title = RecapRows.FightLabel(_openFight, meta);
                var hits = Run.FightHits(_openFight);
                RenderFightScreen(ref cur, ref barCur, ref iconCur, ref boxCur, hits, Run.PlayerCount, palette, top,
                    title, null, live: false, meta);
            }
            else if (RecapMode)
            {
                if (_openFight > 0) _openFight = 0;
                RenderRecapScreen(ref cur, ref barCur, ref iconCur, ref boxCur, snap, palette, top);
            }
            else
            {
                RenderFightScreen(ref cur, ref barCur, ref iconCur, ref boxCur, snap.FightHits, snap.PlayerCount, palette, top,
                    "Combat Stats", null, live: true, LiveFight);
            }
        }
        finally { _fontScale = saved; }
    }
}
