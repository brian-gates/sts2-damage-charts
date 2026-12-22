using System;
using System.Collections.Generic;
using Godot;
using STS2_DamageCharts.Tracking;
using STS2_DamageCharts.Common;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Charts;

// The full view's two screens (the recap redesign; mockups on the "Damage Charts run recap redesign" canvas):
//  - The fight screen, shared by the in-combat breakdown (live, follows the newest rounds) and the run recap's
//    click-through (one stored fight): a sidebar of per-player taken|dealt split bars and a per-round chart, then
//    a 3x2 grid of round cards, paged by six (no scrolling). Each card shows the round's split bar, then one icon
//    row per merged hit (FightRounds): who, ability, target, bar and amount; hovering a row shows its hits.
//  - The run recap: one card per player (stat tiles, top 4 dealt and taken + "Everything else", bars sized by
//    share of the player's total) and a per-fight chart (dealt above, taken below). Rows and fight columns have
//    hover cards; clicking a fight opens its fight screen.
// Sizes are the mockup's px (1440x810) times k; labels take sizes in the same px (_fontScale = k while drawing).
// Hover and click regions are recorded while drawing and read by UpdateMouse / TryGetHover.
internal sealed partial class DamageDetailView
{
    // Set by the mod before a recap render: the run's per-fight data (hits, columns, per-source breakdown).
    public RunAggregate? Run;

    private int _fightPage = -1;        // the fight screen's round page; -1 = follow the last page
    private int _openFight;             // recap: the fight whose screen is open (1-based); 0 = the recap itself
    private bool _screenFull;           // the last full render drew one of these screens (regions are live)

    // Fight screen model, rebuilt only when the hits change (count or list identity).
    private FightRoundsView? _fv;
    private IReadOnlyList<Hit>? _fvSource;
    private int _fvCount = -1, _fvPlayers;

    // Recap model, rebuilt when the run snapshot changes (RunAggregate caches it until the next fight).
    private SourceSnapshot? _recapSnap;
    private List<FightColumn> _cols = new();
    private readonly List<ShareRow>[,] _recapRows = new List<ShareRow>[8, 2];
    private readonly List<SourceEntry>[,] _recapRest = new List<SourceEntry>[8, 2];

    private enum Hot { Row, Source, Rest, Fight, PagePrev, PageNext, OpenFight, BackToRecap, FightPrev, FightNext, RoundCell }
    private readonly record struct HotRegion(Rect2 R, Hot Kind, int A, int B, int C);
    private readonly List<HotRegion> _hot = new();
    private Vector2 _mouse = new(-1e6f, -1e6f);
    private GroupDetail? _hoverDetail;
    private (Hot, int, int, int)? _hoverKey;

    private static readonly Color SPanel = new("18262d"), SEdge = new("3b5560"), SInk = new("f3e9d2"), SMuted = new("a9b8b8");
    private static readonly Color SGold = new("f0c75e"), SHp = new("ff8a7d"), SDealt = new("7fc4ef");
    private static Color STaken => RoundChartPainter.TakenColor;   // #FF5555, the per-round chart's taken red
    private static readonly Color STrack = new("0a1115"), SCard = new("12222a"), SCardEdge = new("24363d"), SLine = new("6f8488");
    private static readonly Color SFoe = new("4a2620"), SBossTint = new(0.94f, 0.78f, 0.37f, 0.08f), SRestBar = new("4a5f66");
    private static readonly (string Label, Color Bg, Color Value)[] STiles =
    {
        ("DEALT", new("1d3440"), new("7fc4ef")),
        ("TAKEN", new("33242a"), new("ef6a62")),
        ("HEALED", new("1f3328"), new("7fd47c")),
        ("SAVED", new("1e3142"), new("8cc8ff")),
    };

    // ===== Input =====

    // Called from UpdateMouse with the cursor (local) and a fresh left press.
    private void ScreenMouse(Vector2 m, bool pressed)
    {
        _mouse = m;
        if (!pressed || !_screenFull) return;
        for (int i = _hot.Count - 1; i >= 0; i--)
        {
            var h = _hot[i];
            if (!h.R.HasPoint(m)) continue;
            switch (h.Kind)
            {
                case Hot.PagePrev: _fightPage = Math.Max(0, h.A - 1); return;
                case Hot.PageNext: _fightPage = h.A + 1 >= h.B ? -1 : h.A + 1; return;
                case Hot.RoundCell: _fightPage = h.A >= _pagesNow - 1 ? -1 : h.A; return;
                case Hot.Fight:
                case Hot.OpenFight: OpenFight(h.A); return;
                case Hot.FightPrev: OpenFight(Math.Max(1, _openFight - 1)); return;
                case Hot.FightNext: OpenFight(_openFight + 1); return;
                case Hot.BackToRecap: _openFight = 0; _fightPage = -1; return;
            }
        }
    }

    // The wheel turns the fight screen's round pages (at most one per 200 ms, so a trackpad flick is one page).
    // False when no fight screen is up (the caller scrolls the log as before).
    private int _pageNow, _pagesNow;
    private ulong _lastWheelPage;
    private bool WheelPage(int delta)
    {
        if (!_screenFull || _pagesNow <= 0 || SummaryMode) return false;
        if (RecapMode && _openFight <= 0) return true;   // the recap has nothing to scroll
        ulong now = Time.GetTicksMsec();
        if (now - _lastWheelPage < 200) return true;
        _lastWheelPage = now;
        int next = Math.Clamp(_pageNow + Math.Sign(delta), 0, _pagesNow - 1);
        _fightPage = next >= _pagesNow - 1 ? -1 : next;
        return true;
    }

    private void OpenFight(int fight)
    {
        int n = Run?.FightCount ?? 0;
        if (n <= 0) return;
        _openFight = Math.Clamp(fight, 1, n);
        _fightPage = 0;   // a stored fight opens on its first rounds
    }

    // Leaving the recap (closing the view) returns it to the overview next time.
    public void ResetScreens() { _openFight = 0; _fightPage = -1; _hoverDetail = null; _hoverKey = null; _mouse = new Vector2(-1e6f, -1e6f); }

    // The hover card for whatever the cursor is over (a round row, a source row, "Everything else", a fight
    // column), as of the last UpdateMouse. The same GroupDetail is returned while the cursor stays on one thing,
    // so the tooltip only lays out once.
    public bool TryGetHover(out GroupDetail detail)
    {
        detail = null!;
        if (!Visible || SummaryMode || !_screenFull) return false;
        for (int i = _hot.Count - 1; i >= 0; i--)
        {
            var h = _hot[i];
            if (h.Kind is not (Hot.Row or Hot.Source or Hot.Rest or Hot.Fight or Hot.RoundCell) || !h.R.HasPoint(_mouse)) continue;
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
    private void Button(ref int cur, ref int boxCur, string text, float x, float y, float w, float h, float k, Hot kind, int a = 0, int b = 0)
    {
        Box(ref boxCur, x, y, w, h, SPanel, SEdge, 1f, 8f * k);
        var l = Text(ref cur, text, x, y + (h - 20f * k) * 0.5f, 14, SInk, FontRole.Bold, w, HorizontalAlignment.Center);
        l.TextOverrunBehavior = TextServer.OverrunBehavior.NoTrimming;
        AddHot(kind, x, y, w, h, a, b);
    }

    // Taken grows left of a centre line and dealt right, each number beside the line (the mockup's split bar).
    private void SplitBar(ref int cur, ref int boxCur, ref int barCur, float x, float y, float w, float barH, long taken, long dealt,
                          long scale, float k, int size)
    {
        // The numbers sit against the centre line; each bar starts right where its number ends and grows outward.
        // Bar lengths share one scale (the side's room minus the widest number slot), so bars compare across rows.
        float numW = 34f * k, gap = 5f * k;
        float mid = x + w * 0.5f;
        var tl = Text(ref cur, CountText(taken, 2), 0f, y - 1f * k, size, new Color(LogPalette.Taken), FontRole.Numeric);
        var dl = Text(ref cur, CountText(dealt, 2), 0f, y - 1f * k, size, SDealt, FontRole.Numeric);
        float tW = MeasureLabel(tl), dW = MeasureLabel(dl);
        tl.SetPosition(new Vector2(mid - gap - tW, y - 1f * k));
        dl.SetPosition(new Vector2(mid + gap, y - 1f * k));
        float half = Math.Max(0f, w * 0.5f - numW - gap * 2f);
        float tw = scale > 0 ? half * taken / scale : 0f, dw = scale > 0 ? half * dealt / scale : 0f;
        float by = y + (16f * k - barH) * 0.5f;
        if (tw > 0f) Box(ref boxCur, mid - gap - tW - gap - tw, by, tw, barH, STaken, default, 0f, barH * 0.5f, right: false);
        if (dw > 0f) Box(ref boxCur, mid + gap + dW + gap, by, dw, barH, SDealt, default, 0f, barH * 0.5f, left: false);
        var line = NextBar(ref barCur);
        line.Color = SLine;
        line.SetPosition(new Vector2(mid - 0.5f * k, y + 1f * k));
        line.SetSize(new Vector2(Math.Max(1f, k), 14f * k));
    }

    // Set by the mod: each player's class icon (res://, GameArt.ClassIconPath) and, in combat, this fight's meta (for
    // the enemy badge's art). Null entries / fields draw the fallbacks.
    public string?[] PlayerIcons = Array.Empty<string?>();
    public FightMeta? LiveFight;

    // A player's class badge: the character's own class icon inside a ring in the class colour, else a circle in the
    // class colour with the class's initial.
    private void PlayerBadge(ref int cur, ref int boxCur, ref int iconCur, int slot, float x, float y, float d, Color[] palette)
    {
        var c = palette[Math.Clamp(slot, 0, palette.Length - 1)];
        string? path = slot >= 0 && slot < PlayerIcons.Length ? PlayerIcons[slot] : null;
        if (path != null && LoadTex(path) is { } tex)
        {
            float ring = Math.Max(1.5f, d * 0.09f);
            Box(ref boxCur, x, y, d, d, STrack, c, ring, d * 0.5f);
            var ic = NextIcon(ref iconCur);
            ic.Texture = tex;
            float inset = ring + d * 0.04f;
            ic.SetPosition(new Vector2(x + inset, y + inset)); ic.SetSize(new Vector2(d - 2f * inset, d - 2f * inset));
            return;
        }
        Box(ref boxCur, x, y, d, d, c, default, 0f, d * 0.5f);
        Text(ref cur, FightRounds.Initial(PlayerName(slot)), x, y + d * 0.12f, (int)Math.Max(6, d * 0.55f / Math.Max(0.01f, _fontScale)),
            STrack, FontRole.Bold, d, HorizontalAlignment.Center);
    }

    // An enemy's square badge, dark red with an HP-red edge. The game has no per-monster portraits, so it shows the
    // fight's room art (GameArt.EnemyIconCandidates: the boss's map icon, the elite or monster room icon), else the
    // enemy's initials.
    private void FoeBadge(ref int cur, ref int boxCur, ref int iconCur, string? name, float x, float y, float d)
    {
        Box(ref boxCur, x, y, d, d, SFoe, SHp, 1f, d * 0.22f);
        if (_foeTex != null)
        {
            var ic = NextIcon(ref iconCur);
            ic.Texture = _foeTex;
            float inset = d * 0.1f;
            ic.SetPosition(new Vector2(x + inset, y + inset)); ic.SetSize(new Vector2(d - 2f * inset, d - 2f * inset));
            return;
        }
        Text(ref cur, FightRounds.Initials(name), x, y + d * 0.2f, (int)Math.Max(5, d * 0.42f / Math.Max(0.01f, _fontScale)),
            SInk, FontRole.Bold, d, HorizontalAlignment.Center);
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
            if (row.Kind == HitKind.Healed) return HealIcon();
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
        if (!ReferenceEquals(hits, _fvSource) || hits.Count != _fvCount || playerCount != _fvPlayers || _fv == null)
        {
            _fv = FightRounds.Build(hits, playerCount);
            _chartRows = FightRounds.ToChartRows(hits, playerCount);
            _fvSource = hits; _fvCount = hits.Count; _fvPlayers = playerCount;
            _hoverKey = null;
        }
        var fv = _fv;
        float pad = 40f * k, x0 = pad, right = _w - pad;

        // Header: [‹ Run recap] title / subtitle  ...  [‹ Fight n-1] [Fight n+1 ›]
        float hy = top + 12f * k;
        float tx = x0;
        if (!live)
        {
            Button(ref cur, ref boxCur, "‹ Run recap", x0, hy + 4f * k, 118f * k, 40f * k, k, Hot.BackToRecap);
            tx += 132f * k;
            int n = Run?.FightCount ?? 0;
            float bw = 104f * k;
            if (_openFight < n) Button(ref cur, ref boxCur, $"Fight {_openFight + 1} ›", right - bw, hy + 4f * k, bw, 40f * k, k, Hot.FightNext);
            if (_openFight > 1) Button(ref cur, ref boxCur, $"‹ Fight {_openFight - 1}", right - 2f * bw - 8f * k, hy + 4f * k, bw, 40f * k, k, Hot.FightPrev);
        }
        Text(ref cur, title, tx, hy - 2f * k, 26, SGold, FontRole.Bold, right - tx - 230f * k);
        Text(ref cur, subtitle ?? $"{RecapRows.Count(fv.Rounds.Count, "round")} · {fv.TotalDealt} dealt · {fv.TotalTaken} taken", tx, hy + 30f * k, 14, SMuted,
            width: right - tx - 230f * k);

        float bodyY = hy + 66f * k;
        float bodyBottom = _h - 16f * k;
        float sideW = 280f * k;
        float sideBottom = _h - _bottomReserve;   // keep the sidebar clear of the back button

        // ----- Sidebar: this fight per player, then damage per round -----
        float py = bodyY;
        float rowsH = 18f + playerCount * 40f;
        float p1H = (44f + rowsH) * k;
        PanelBg(ref boxCur, x0, py, sideW, p1H, k);
        float ix = x0 + 14f * k, iw = sideW - 28f * k;
        Text(ref cur, "This fight", ix, py + 10f * k, 15, SInk, FontRole.Bold);
        Text(ref cur, "TAKEN", ix, py + 36f * k, 10, SLine);
        Text(ref cur, "DEALT", ix, py + 36f * k, 10, SLine, width: iw, align: HorizontalAlignment.Right);
        float ry = py + 54f * k;
        for (int s = 0; s < playerCount; s++)
        {
            var dot = palette[Math.Clamp(s, 0, palette.Length - 1)];
            var name = Next(ref cur, 13, s == LocalSlotNow ? SGold : SInk, FontRole.Body, PlayerName(s), iw - 20f * k);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            name.SetPosition(new Vector2(ix + 10f * k, ry)); name.SetSize(new Vector2(iw - 20f * k, 0f));
            Box(ref boxCur, ix + iw * 0.5f - MeasureLabel(name) * 0.5f - 14f * k, ry + 5f * k, 9f * k, 9f * k, dot, default, 0f, 4.5f * k);
            SplitBar(ref cur, ref boxCur, ref barCur, ix, ry + 19f * k, iw, 8f * k,
                s < fv.Taken.Length ? fv.Taken[s] : 0, s < fv.Dealt.Length ? fv.Dealt[s] : 0, fv.MaxPlayer, k, 13);
            ry += 40f * k;
        }
        py += p1H + 12f * k;

        var page = FightRounds.Page(fv.Rounds.Count, _fightPage);   // -1 = the last page (a stored fight opens on 0)
        _pageNow = page.Page; _pagesNow = page.Pages;
        // The per-round chart: the in-combat chart's algorithm and look (RoundChart + RoundChartPainter, full style)
        // over every round of the fight; rounds off this page dimmed. Hover a player's cell for that round's card
        // (as in combat), click a round to jump to its page.
        bool legend = playerCount > 1;
        float p2H = (legend ? 200f : 170f) * k;
        if (py + p2H <= sideBottom)
        {
            PanelBg(ref boxCur, x0, py, sideW, p2H, k);
            float cix = 6f * k, ciy = 5f * k;
            var cv = new ChartCanvas(this, cur, barCur, iconCur);
            RoundChartPainter.Title(cv, x0 + 8f * k + cix, py + 4f * k + ciy, false, _eNative,
                playerCount == 1 ? palette[0] : UiTheme.Cream);
            if (legend) RoundChartPainter.Legend(cv, _labelsNow, playerCount, palette, x0 + 8f * k + cix, py + 20f * k + ciy, sideW - 16f * k - 2f * cix, k);
            var pr = RoundChart.PlotRect(sideW, p2H, k, cix, ciy, false, legend);
            var plot = new ChartBox(x0 + pr.X, py + pr.Y, pr.W, pr.H);
            var rows = _chartRows;
            int lo = page.Count > 0 ? fv.Rounds[page.First].Round : int.MinValue;
            int hi = page.Count > 0 ? fv.Rounds[page.First + page.Count - 1].Round : int.MaxValue;
            var layout = RoundChart.Build(rows, playerCount, plot, k, false, 0, rows.Count, RoundChart.MaxGroups,
                i => rows[i].Round < lo || rows[i].Round > hi);
            RoundChartPainter.Paint(cv, layout, palette, k, layout.CellAt(_mouse.X, _mouse.Y));
            cur = cv.Cur; barCur = cv.BarCur; iconCur = cv.IconCur;
            foreach (var c in layout.Cells)
                AddHot(Hot.RoundCell, c.Box.X, c.Box.Y, c.Box.W, c.Box.H, PageOfRound(fv, c.Round), c.Slot, c.RowIndex);
        }

        // ----- Round cards: 3 x 2, one page -----
        float gx = x0 + sideW + 16f * k, gw = right - gx;
        float footerH = 34f * k, gap = 12f * k;
        float cardW = (gw - 2f * gap) / 3f;
        float cardH = Math.Max(120f * k, (bodyBottom - bodyY - footerH - gap) * 0.5f);
        if (fv.Rounds.Count == 0)
            Text(ref cur, "No hits yet", gx, bodyY, 16, SMuted);
        for (int i = 0; i < page.Count; i++)
        {
            int ri = page.First + i;
            float cx = gx + (i % 3) * (cardW + gap), cy = bodyY + (i / 3) * (cardH + gap);
            RenderRoundCard(ref cur, ref barCur, ref iconCur, ref boxCur, fv, ri, cx, cy, cardW, cardH, palette, k,
                live && ri == fv.Rounds.Count - 1);
        }

        // Footer: ‹ page label ›
        float fy = bodyY + 2f * cardH + gap + 6f * k;
        bool canPrev = page.Page > 0, canNext = page.Page < page.Pages - 1;
        float bx = gx;
        if (page.Pages > 1)
        {
            if (canPrev) Button(ref cur, ref boxCur, "‹", bx, fy - 4f * k, 36f * k, 28f * k, k, Hot.PagePrev, page.Page, page.Pages);
            bx += 44f * k;
        }
        var pl = Text(ref cur, page.Label, bx, fy, 13, SMuted);
        float pagerEnd = bx + MeasureLabel(pl);
        if (page.Pages > 1 && canNext)
        {
            Button(ref cur, ref boxCur, "›", pagerEnd + 10f * k, fy - 4f * k, 36f * k, 28f * k, k, Hot.PageNext, page.Page, page.Pages);
            pagerEnd += 46f * k;
        }
        float hintX = pagerEnd + 24f * k;
        if (gx + gw - hintX > 120f * k)
            Text(ref cur, "Hover a row for names and hits", hintX, fy, 13, SMuted, width: gx + gw - hintX, align: HorizontalAlignment.Right);
    }

    private int LocalSlotNow;
    private List<ChartRow> _chartRows = new();

    // The page of the round grid that shows `round` (the first page at or after it).
    private static int PageOfRound(FightRoundsView fv, int round)
    {
        for (int i = 0; i < fv.Rounds.Count; i++)
            if (fv.Rounds[i].Round >= round) return i / FightRounds.PerPage;
        return Math.Max(0, (fv.Rounds.Count - 1) / FightRounds.PerPage);
    }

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
            r.Color = c;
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
            ic.Modulate = new Color(1f, 1f, 1f, alpha);
            ic.SetPosition(new Vector2(b.X, b.Y));
            ic.SetSize(new Vector2(b.W, b.H));
        }

        public float Text(string text, float x, float y, int size, Color c, ChartText role, float width = 0f, bool center = false)
        {
            var fr = role == ChartText.Legend ? FontRole.Bold : FontRole.Numeric;
            var l = _v.Text(ref Cur, text, x, y, size, c, fr, width, center ? HorizontalAlignment.Center : HorizontalAlignment.Left);
            if (c.A < 0.999f) l.SelfModulate = new Color(1f, 1f, 1f, c.A);
            return width > 0f ? width : MeasureLabel(l);
        }
    }

    private void RenderRoundCard(ref int cur, ref int barCur, ref int iconCur, ref int boxCur, FightRoundsView fv, int ri,
                                 float x, float y, float w, float h, Color[] palette, float k, bool now)
    {
        var r = fv.Rounds[ri];
        Box(ref boxCur, x, y, w, h, SCard, SCardEdge, 1f, 12f * k);
        float p = 12f * k, ix = x + p, iw = w - 2f * p;
        Text(ref cur, RoundLabel(r.Round), ix, y + 8f * k, 15, SInk, FontRole.Bold);
        if (now) Text(ref cur, "Now", ix, y + 10f * k, 12, SGold, width: iw, align: HorizontalAlignment.Right);
        SplitBar(ref cur, ref boxCur, ref barCur, ix, y + 34f * k, iw, 8f * k, r.Taken, r.Dealt, Math.Max(fv.MaxRoundDealt, fv.MaxRoundTaken), k, 13);

        float rowH = 23f * k, rowGap = 2f * k, listY = y + 58f * k;
        int capacity = (int)((y + h - p - 18f * k - listY) / (rowH + rowGap));
        var (shown, more) = FightRounds.FitRows(r.Rows.Count, Math.Max(1, capacity));
        float badge = 22f * k, small = 18f * k;
        for (int i = 0; i < shown; i++)
        {
            var row = r.Rows[i];
            float yy = listY + i * (rowH + rowGap), cx = ix;
            float by = yy + (rowH - badge) * 0.5f;
            bool hovered = new Rect2(ix - 4f * k, yy, iw + 8f * k, rowH).HasPoint(_mouse);
            if (hovered) Box(ref boxCur, ix - 4f * k, yy, iw + 8f * k, rowH, new Color("22363f"), default, 0f, 6f * k);
            AddHot(Hot.Row, ix - 4f * k, yy, iw + 8f * k, rowH, ri, i);

            // Who
            if (row.WhoSlot >= 0) PlayerBadge(ref cur, ref boxCur, ref iconCur, row.WhoSlot, cx, by, badge, palette);
            else FoeBadge(ref cur, ref boxCur, ref iconCur, row.WhoName, cx, by, badge);
            cx += badge + 6f * k;

            // Ability (with ×N)
            var tex = AbilityIcon(row, out bool cover);
            if (tex != null)
            {
                if (cover) Box(ref boxCur, cx - 1f * k, by - 1f * k, badge + 2f * k, badge + 2f * k, STrack, SEdge, 1f, 4f * k);
                var ic = NextIcon(ref iconCur);
                ic.Texture = tex;
                if (cover) ic.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;
                ic.SetPosition(new Vector2(cx, by)); ic.SetSize(new Vector2(badge, badge));
            }
            else Box(ref boxCur, cx, by, badge, badge, SPanel, SEdge, 1f, 5f * k);
            if (row.Count > 1)
            {
                var n = Text(ref cur, $"×{row.Count}", cx + badge - 8f * k, by + badge - 11f * k, 10, SInk, FontRole.Bold);
                Box(ref boxCur, cx + badge - 10f * k, by + badge - 9f * k, MeasureLabel(n) + 4f * k, 13f * k, STrack, default, 0f, 6f * k);
            }
            cx += badge + 12f * k;

            // Target
            float ty = yy + (rowH - small) * 0.5f;
            if (row.TargetSlot >= 0) PlayerBadge(ref cur, ref boxCur, ref iconCur, row.TargetSlot, cx, ty, small, palette);
            else if (row.TargetName != null) FoeBadge(ref cur, ref boxCur, ref iconCur, row.TargetName, cx, ty, small);
            cx += small + 8f * k;

            // Bar + amount at its end
            if (!row.HasAmount) continue;
            float amtW = 30f * k;
            float track = Math.Max(0f, ix + iw - cx - amtW - 6f * k);
            float bw = fv.MaxRowAmount > 0 ? Math.Max(row.Amount > 0 ? 3f * k : 0f, track * row.Amount / fv.MaxRowAmount) : 0f;
            var barColor = row.Kind switch
            {
                HitKind.Taken or HitKind.Absorbed => STaken,
                HitKind.Buffered => ESavedBar,
                HitKind.Healed => EHealedBar,
                _ => SDealt,
            };
            var amtColor = row.Kind switch
            {
                HitKind.Taken or HitKind.Absorbed => new Color(LogPalette.Taken),
                HitKind.Buffered => new Color(LogPalette.Saved),
                HitKind.Healed => new Color(LogPalette.Healed),
                _ => SInk,
            };
            if (bw > 0f) Box(ref boxCur, cx, yy + (rowH - 8f * k) * 0.5f, bw, 8f * k, barColor, default, 0f, 4f * k);
            Text(ref cur, CountText(row.Amount, 2), cx + bw + 6f * k, yy + 1f * k, 13, amtColor, FontRole.Numeric);
        }
        if (more > 0) Text(ref cur, $"+ {more} more", ix, y + h - p - 16f * k, 12, SMuted);
    }

    // ===== Run recap =====

    private void RenderRecapScreen(ref int cur, ref int barCur, ref int iconCur, ref int boxCur, SourceSnapshot snap,
                                   Color[] palette, float top)
    {
        float k = _fontScale;
        int players = Math.Clamp(snap.PlayerCount, 1, 8);
        float pad = 40f * k, right = _w - pad;
        float hy = top + 12f * k;

        // Cards are sized to their content (RecapRows.FitCards): top 8 sources with one or two players, top 4 with
        // more, and the per-fight chart sits right below them.
        float cardsY = hy + 52f * k;
        float minChartH = 168f * k, chartGap = 16f * k;
        var dc = new int[players]; var tc = new int[players];
        bool anyPotions = false;
        for (int s = 0; s < players && s < snap.PerPlayer.Length; s++)
        {
            dc[s] = snap.PerPlayer[s].Dealt.Count; tc[s] = snap.PerPlayer[s].Taken.Count;
            anyPotions |= snap.PerPlayer[s].Potions.Count > 0;
        }
        float availCards = (_h - 16f * k - minChartH - chartGap - cardsY) / k;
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
        Text(ref cur, "Run Recap", pad, hy - 2f * k, 30, SGold, FontRole.Bold);
        Text(ref cur, $"{RecapRows.Count(_cols.Count, "fight")} · {allDealt} dealt · {allTaken} taken", pad + 170f * k, hy + 10f * k, 15, SMuted,
            width: right - pad - 170f * k);

        // ----- Player cards -----
        float gap = 16f * k;
        float maxCardW = (players == 1 ? 720f : players == 2 ? 620f : 560f) * k;
        float cardW = Math.Min((right - pad - gap * (players - 1)) / players, maxCardW);
        float groupW = cardW * players + gap * (players - 1);
        float cx0 = pad + (right - pad - groupW) * 0.5f;
        float cardH = fit.Height * k;
        for (int s = 0; s < players; s++)
        {
            var ps = s < snap.PerPlayer.Length ? snap.PerPlayer[s] : new PlayerSources();
            RenderPlayerCard(ref cur, ref barCur, ref iconCur, ref boxCur, s, ps, cx0 + s * (cardW + gap), cardsY, cardW, cardH,
                fit.RowH * k, anyPotions, palette, k);
        }
        float chartY = cardsY + cardH + chartGap;
        float chartH = Math.Clamp(_h - 16f * k - chartY, minChartH, 260f * k);

        // ----- Damage per fight (clear of the back button at the bottom left) -----
        float chartX = pad + _closeRect.Size.X + 16f * k;
        float chartW = right - chartX;
        PanelBg(ref boxCur, chartX, chartY, chartW, chartH, k);
        float ix = chartX + 16f * k, iw = chartW - 32f * k;
        var ct = Text(ref cur, "Damage per fight", ix, chartY + 10f * k, 15, SInk, FontRole.Bold);
        float hintX = ix + MeasureLabel(ct) + 24f * k;
        if (ix + iw - hintX > 120f * k)
            Text(ref cur, "Dealt above the line, taken below · hover for numbers, click for the fight", hintX, chartY + 12f * k, 12, SMuted,
                width: ix + iw - hintX, align: HorizontalAlignment.Right);
        int n = _cols.Count;
        if (n == 0) return;
        long maxD = 0, maxT = 0;
        foreach (var c in _cols)
            for (int s = 0; s < players; s++)
            {
                if (s < c.Dealt.Length) maxD = Math.Max(maxD, c.Dealt[s]);
                if (s < c.Taken.Length) maxT = Math.Max(maxT, c.Taken[s]);
            }
        float plotY = chartY + 38f * k, plotH = chartH - 38f * k - 26f * k;
        var split = RecapRows.Split(maxD, maxT, plotH);
        float lineY = plotY + split.DealtH;
        float colW = Math.Min(iw / n, 56f * k);   // left-aligned: a short run doesn't stretch one fight across the chart
        float barW = Math.Clamp((colW - 4f * k) / players - 2f * k, 1.5f * k, 14f * k);
        for (int i = 0; i < n; i++)
        {
            var c = _cols[i];
            float colX = ix + colW * i;
            bool hovered = new Rect2(colX, plotY, colW, plotH + 20f * k).HasPoint(_mouse);
            if (c.Meta.Kind == FightKind.Boss) Box(ref boxCur, colX, plotY, colW, plotH + 18f * k, SBossTint, default, 0f, 4f * k);
            if (hovered) Box(ref boxCur, colX, plotY, colW, plotH + 18f * k, new Color(1f, 1f, 1f, 0.06f), default, 0f, 4f * k);
            float groupBars = players * barW + (players - 1) * 2f * k;
            float bx = colX + (colW - groupBars) * 0.5f;
            for (int s = 0; s < players; s++)
            {
                float dh = (float)((s < c.Dealt.Length ? c.Dealt[s] : 0) * split.PxPerDamage);
                float th = (float)((s < c.Taken.Length ? c.Taken[s] : 0) * split.PxPerDamage);
                var pc = palette[Math.Clamp(s, 0, palette.Length - 1)];
                if (dh > 0.5f) Box(ref boxCur, bx, lineY - dh, barW, dh, pc, default, 0f, 2f * k, true, true);
                if (th > 0.5f) Box(ref boxCur, bx, lineY + 1f * k, barW, th, STaken, default, 0f, 2f * k, true, true);
                bx += barW + 2f * k;
            }
            var marker = c.Meta.Kind is FightKind.Boss or FightKind.Elite ? MarkerTex(c.Meta) : null;
            if (marker != null)
            {
                float ms = Math.Min(16f * k, Math.Max(8f * k, colW));
                var ic = NextIcon(ref iconCur);
                ic.Texture = marker;
                ic.SetPosition(new Vector2(colX + (colW - ms) * 0.5f, plotY + plotH + 2f * k)); ic.SetSize(new Vector2(ms, ms));
            }
            else
            {
                string label = c.Meta.Kind switch { FightKind.Boss => "B", FightKind.Elite => "E", _ => c.Meta.Floor > 0 ? c.Meta.Floor.ToString() : c.Fight.ToString() };
                var lc = c.Meta.Kind switch { FightKind.Boss => SGold, FightKind.Elite => SHp, _ => SLine };
                if (colW >= 14f * k || c.Meta.Kind != FightKind.Normal)
                    Text(ref cur, label, colX, plotY + plotH + 4f * k, 10, lc, FontRole.Bold, colW, HorizontalAlignment.Center);
            }
            AddHot(Hot.Fight, colX, plotY, colW, plotH + 20f * k, c.Fight);
        }
        var axis = NextBar(ref barCur);
        axis.Color = SLine;
        axis.SetPosition(new Vector2(ix, lineY)); axis.SetSize(new Vector2(iw, Math.Max(1f, k)));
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
        Text(ref cur, PlayerName(slot), ix + 40f * k, cy + 4f * k, 17, slot == LocalSlotNow ? SGold : SInk, FontRole.Bold, iw - 40f * k);
        cy += 40f * k;

        // Tiles: Dealt, Taken, Healed, Saved.
        float tg = 6f * k, tw = (iw - 3f * tg) / 4f, th = 46f * k;
        long[] vals = { ps.DealtTotal, ps.TakenTotal, ps.HealTotal, ps.BufferedTotal };
        for (int i = 0; i < 4; i++)
        {
            float tx = ix + i * (tw + tg);
            Box(ref boxCur, tx, cy, tw, th, STiles[i].Bg, default, 0f, 8f * k);
            Text(ref cur, STiles[i].Label, tx + 7f * k, cy + 5f * k, 10, SMuted, width: tw - 10f * k);
            Text(ref cur, CountText(vals[i], 2), tx + 7f * k, cy + 18f * k, 17, STiles[i].Value, FontRole.Numeric, tw - 10f * k);
        }
        cy += th + 8f * k;
        Text(ref cur, BlockText(ps.BlockTotal, ps.AbsorbedTotal), ix, cy, 12, SMuted, width: iw);
        cy += 22f * k;
        if (potionsLine)
        {
            var sb = new System.Text.StringBuilder(ps.Potions.Count > 0 ? "Potions: " : "Potions: none");
            for (int i = 0; i < ps.Potions.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(ps.Potions[i].Name);
                if (ps.Potions[i].Total > 1) sb.Append(" ×").Append(ps.Potions[i].Total);
            }
            Text(ref cur, sb.ToString(), ix, cy, 12, SMuted, width: iw);
            cy += RecapRows.PotionsLine * k;
        }

        cy = SourceList(ref cur, ref boxCur, ref iconCur, slot, 0, "TOP DAMAGE DEALT", _recapRows[slot, 0], palette[Math.Clamp(slot, 0, palette.Length - 1)], ix, cy, iw, rowH, k);
        cy += 6f * k;
        SourceList(ref cur, ref boxCur, ref iconCur, slot, 1, "TOP DAMAGE TAKEN", _recapRows[slot, 1], SHp, ix, cy, iw, rowH, k);
    }

    private float SourceList(ref int cur, ref int boxCur, ref int iconCur, int slot, int side, string heading, List<ShareRow>? rows,
                             Color fill, float x, float y, float w, float rowH, float k)
    {
        Text(ref cur, heading, x, y, 11, SMuted);
        y += 20f * k;
        if (rows == null || rows.Count == 0) { Text(ref cur, "—", x, y, 13, SMuted); return y + rowH; }
        for (int i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            bool hovered = new Rect2(x - 6f * k, y, w + 12f * k, rowH).HasPoint(_mouse);
            if (hovered) Box(ref boxCur, x - 6f * k, y, w + 12f * k, rowH, new Color("22363f"), default, 0f, 6f * k);
            AddHot(r.IsRest ? Hot.Rest : Hot.Source, x - 6f * k, y, w + 12f * k, rowH, slot, side, i);
            float isz = 18f * k, nx = x + isz + 7f * k;
            Texture2D? tex = r.IsRest ? null : (r.Icon != null ? LoadTex(r.Icon) : null) ?? FallbackIcon(r.Name, r.Amount, side == 1);
            if (tex != null)
            {
                var ic = NextIcon(ref iconCur);
                ic.Texture = tex;
                ic.SetPosition(new Vector2(x, y + 2f * k)); ic.SetSize(new Vector2(isz, isz));
            }
            else Box(ref boxCur, x, y + 2f * k, isz, isz, r.IsRest ? SRestBar : SPanel, SEdge, 1f, 4f * k);
            float pctW = 32f * k, amtW = 52f * k;
            Text(ref cur, r.Name, nx, y + 1f * k, 13, r.IsRest ? SMuted : SInk, FontRole.Body, Math.Max(10f * k, w - (nx - x) - pctW - amtW - 6f * k));
            Text(ref cur, CountText(r.Amount, 2), x + w - pctW - amtW, y, 13, SInk, FontRole.Numeric, amtW, HorizontalAlignment.Right);
            Text(ref cur, $"{r.Pct}%", x + w - pctW, y + 2f * k, 11, SMuted, width: pctW, align: HorizontalAlignment.Right);
            float by = y + Math.Min(21f * k, rowH - 4f * k), track = w - (nx - x);
            Box(ref boxCur, nx, by, track, 4f * k, STrack, default, 0f, 2f * k);
            float bw = RecapRows.BarWidth(r.Share, track, 2f * k);
            if (bw > 0f) Box(ref boxCur, nx, by, bw, 4f * k, r.IsRest ? SRestBar : fill, default, 0f, 2f * k);
            y += rowH;
        }
        return y;
    }

    // ===== Dispatch (from Render, full view only) =====

    private void RenderScreens(ref int cur, ref int barCur, ref int iconCur, ref int boxCur, SourceSnapshot snap, Color[] palette, float top)
    {
        _hot.Clear();
        _screenFull = true;
        _pagesNow = 0;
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
