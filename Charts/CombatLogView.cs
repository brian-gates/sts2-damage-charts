using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Godot;
using STS2_DamageCharts.Tracking;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Charts;

// The one combat log (rule L1), drawn by the in-combat C view (S2), the end-of-combat summary (S3) and the fight screen
// (S4): a chronology of collapsible rounds with "Expand all" in its header and the outcome line at the end. The model
// is Tracking/FightLog.cs, the columns Charts/CombatLogLayout.cs (both pure and tested); every size here is a Design
// token times k (the surface's scale) and every colour a Design colour. Which rounds start open (L2): the fight screen
// none, the C view the current round (following the bottom), the summary the last round.
internal enum LogMode { Stored, Live, Summary }

internal sealed partial class DamageDetailView
{
    // Fold state, the first item drawn (whole-item scrolling), whether the log keeps to its bottom, and a round to
    // scroll into view on the next render (fv index; -1 = none). Reset when the fight on screen changes.
    private readonly RoundFold _fold = new();
    private int _logFirst, _foldCount;
    private bool _logFollow = true, _logScrollable;
    private int _revealRound = -1;
    private (LogMode Mode, int Fight) _foldKey = (LogMode.Stored, -1);

    // The fight model the log, its hover cards and the fight screen read, rebuilt only when the hits change.
    private FightRoundsView? _fv;
    private IReadOnlyList<Hit>? _fvSource;
    private int _fvCount = -1, _fvPlayers;
    private List<ChartRow> _chartRows = new();

    private FightRoundsView EnsureFight(IReadOnlyList<Hit> hits, int playerCount)
    {
        if (!ReferenceEquals(hits, _fvSource) || hits.Count != _fvCount || playerCount != _fvPlayers || _fv == null)
        {
            _fv = FightRounds.Build(hits, playerCount);
            _chartRows = FightRounds.ToChartRows(hits, playerCount);
            _fvSource = hits; _fvCount = hits.Count; _fvPlayers = playerCount;
            _hoverKey = null;
        }
        return _fv;
    }

    // A fight's identity for the fold state: the stored fight's number, else the live fight's meta object (a new one
    // each combat), so the next fight starts fresh.
    private static int FightKey(LogMode mode, int openFight, FightMeta? meta) =>
        mode == LogMode.Stored ? openFight : meta != null ? RuntimeHelpers.GetHashCode(meta) : 0;

    // Applies the mode's defaults, the pending reveal and the follow, and works out the scrolled window: the items
    // and how many from _logFirst fit in viewH (layout px).
    private (List<LogItem> Items, int Shown) PrepareLog(FightRoundsView fv, LogMode mode, int fightKey, int hitCount, float viewH)
    {
        var key = (mode, fightKey);
        if (key != _foldKey || hitCount < _foldCount)
        {
            _fold.Clear();
            _logFirst = 0; _logFollow = mode != LogMode.Stored; _revealRound = -1;
            _foldKey = key;
            if (mode == LogMode.Summary && fv.Rounds.Count > 0) _fold.Open(fv.Rounds[^1].Round);
        }
        _foldCount = hitCount;
        if (mode == LogMode.Live && fv.Rounds.Count > 0) _fold.Follow(fv.Rounds[^1].Round);

        var items = FightLog.Items(fv.Rounds, _fold.IsOpen, outcome: fv.Rounds.Count > 0);
        int lastStart = FightLog.LastStart(items, viewH);
        if (_revealRound >= 0) { _logFirst = FightLog.Reveal(items, _logFirst, viewH, _revealRound); _revealRound = -1; }
        else if (_logFollow) _logFirst = lastStart;
        _logFirst = FightLog.ClampFirst(items, _logFirst, viewH);
        _logFollow = mode != LogMode.Stored && _logFirst >= lastStart;
        _logScrollable = lastStart > 0;
        return (items, FightLog.VisibleCount(items, _logFirst, viewH));
    }

    private static int[] RoundNumbers(FightRoundsView fv)
    {
        var r = new int[fv.Rounds.Count];
        for (int i = 0; i < r.Length; i++) r[i] = fv.Rounds[i].Round;
        return r;
    }

    private static int RoundIndex(FightRoundsView fv, int round)
    {
        for (int i = 0; i < fv.Rounds.Count; i++) if (fv.Rounds[i].Round == round) return i;
        return -1;
    }

    // The log: header (title, hint, Expand all / Collapse all) at headY, then items[_logFirst ..+shown] from listTop.
    private void RenderCombatLog(ref int cur, ref int barCur, ref int iconCur, ref int boxCur, FightRoundsView fv,
                                 List<LogItem> items, int shown, LogColumns c, float headY, float listTop, Color[] palette,
                                 float k, LogMode mode, IReadOnlyList<Hit> hits, FightMeta? meta)
    {
        Text(ref cur, "Combat log", c.X, headY, Design.Type.Heading, Design.Gold, FontRole.Bold, c.W * 0.5f);
        if (fv.Rounds.Count == 0) { Text(ref cur, "No hits yet", c.X, listTop, Design.Type.Body, Design.Muted, width: c.W); return; }

        bool allOpen = _fold.AllOpen(RoundNumbers(fv));
        string toggle = allOpen ? "Collapse all" : "Expand all";
        var tl = Text(ref cur, toggle, 0f, 0f, Design.Type.Body, Design.Ink, FontRole.Bold);
        float bw = MeasureLabel(tl) + 2f * Design.Space.M * k, bh = Design.Icon.Large * k;
        float bx = c.Right - bw, by = headY - Design.Space.XS * k;
        Box(ref boxCur, bx, by, bw, bh, Design.Button, Design.Edge, 1f, Design.Space.S * k);
        tl.SetPosition(new Vector2(bx + Design.Space.M * k, by + (bh - LineHeight(Design.Type.Body)) * 0.5f));
        AddHot(Hot.ExpandAll, bx, by, bw, bh);
        float hintX = c.X + c.W * 0.5f, hintW = bx - Design.Space.M * k - hintX;
        if (hintW > Design.Icon.Large * k * 3f)
            Text(ref cur, _logScrollable ? "Click a round to open it · the wheel scrolls" : "Click a round to open it",
                hintX, headY + Design.Space.XS * k * 0.5f, Design.Type.Small, Design.Muted, width: hintW, align: HorizontalAlignment.Right);

        float pxRound = FightLog.PxPerDamage(c.TakenRoom, c.DealtRoom, fv.MaxRoundTaken, fv.MaxRoundDealt, c.NumberSlot, c.Gap);
        var (maxL, maxR) = FightLog.LineMax(fv);
        float pxLine = FightLog.PxPerDamage(c.TakenRoom, c.DealtRoom, maxL, maxR, c.NumberSlot, c.Gap);
        int end = Math.Min(items.Count, _logFirst + shown);

        // Pass 1: block frames (beneath their rows), one per run of a round's visible items.
        float y = listTop;
        for (int i = _logFirst; i < end;)
        {
            var it = items[i];
            if (it.Kind == LogItemKind.Outcome) break;
            int ri = it.RoundIndex, j = i;
            float h = 0f;
            while (j < end && items[j].RoundIndex == ri && items[j].Kind != LogItemKind.Outcome) { h += items[j].Height * k; j++; }
            bool endsBlock = j >= items.Count || items[j].RoundIndex != ri || items[j].Kind == LogItemKind.Outcome;
            int round = fv.Rounds[ri].Round;
            bool open = _fold.IsOpen(round) && fv.Rounds[ri].Rows.Count > 0;
            Box(ref boxCur, c.X, y, c.W, h - (endsBlock ? FightLog.BlockGap * k : 0f), open ? Design.Raised : Design.Panel,
                _fold.IsHighlighted(round) ? Design.Alpha(Design.Gold, 0.55f) : Design.Rule, 1f, Design.Space.S * k);
            y += h; i = j;
        }

        // Pass 2: the rows.
        y = listTop;
        for (int i = _logFirst; i < end; i++)
        {
            var it = items[i];
            float iy = y + it.Lead * k;
            y += it.Height * k;
            if (it.Kind == LogItemKind.Outcome)
            {
                string line = FightLog.OutcomeLine(meta?.Outcome ?? FightOutcome.Unknown, FightLog.LastFoe(hits), fv.Rounds[^1].Round,
                    mode == LogMode.Live);
                Text(ref cur, line, c.X, iy + (it.Height * k - LineHeight(Design.Type.Body)) * 0.5f, Design.Type.Body,
                    mode == LogMode.Live ? Design.Muted : Design.Gold, FontRole.Numeric, c.W, HorizontalAlignment.Center);
                continue;
            }
            var r = fv.Rounds[it.RoundIndex];
            if (it.Kind == LogItemKind.Summary)
                RenderRoundSummary(ref cur, ref barCur, ref iconCur, ref boxCur, r, iy, c, pxRound, palette, k);
            else
            {
                if (it.RowIndex == 0 && i > _logFirst)   // the rule between a summary and its lines
                {
                    var rule = NextBar(ref barCur);
                    rule.Color = Design.Rule;
                    rule.SetPosition(new Vector2(c.X + 1f, iy - it.Lead * k)); rule.SetSize(new Vector2(c.W - 2f, Math.Max(1f, k)));
                }
                RenderLogLine(ref cur, ref barCur, ref iconCur, ref boxCur, r, it.RoundIndex, it.RowIndex, iy, c, pxLine, palette, k);
            }
        }
    }

    // A label's line height for a type size at this scale (Kreon's ascent + descent, about 1.4 em).
    private float LineHeight(int size) => size * _fontScale * 1.4f;

    // A round's summary row: chevron and "Round N", the round's taken | dealt, the cards played (per player and source,
    // edged in the player's class colour), the enemy hits (sword, target, amount) and the line count. A click anywhere
    // on it opens or closes the round.
    private void RenderRoundSummary(ref int cur, ref int barCur, ref int iconCur, ref int boxCur, RoundSummary r, float y,
                                    LogColumns c, float px, Color[] palette, float k)
    {
        float h = FightLog.SummaryH * k, cy = y + h * 0.5f;
        bool open = _fold.IsOpen(r.Round) && r.Rows.Count > 0, hl = _fold.IsHighlighted(r.Round);
        if (new Rect2(c.X, y, c.W, h).HasPoint(_mouse))
            Box(ref boxCur, c.X + 1f, y + 1f, c.W - 2f, h - 2f, Design.Alpha(Design.Ink, 0.04f), default, 0f, Design.Space.S * k);
        AddHot(Hot.RoundToggle, c.X, y, c.W, h, r.Round);

        float ty = cy - LineHeight(Design.Type.Heading) * 0.5f;
        var chev = Text(ref cur, "›", c.ChevronX, ty, Design.Type.Heading, Design.Muted, FontRole.Bold, Design.Icon.Small * k, HorizontalAlignment.Center);
        if (open) { chev.PivotOffset = new Vector2(Design.Icon.Small * k * 0.5f, LineHeight(Design.Type.Heading) * 0.5f); chev.Rotation = MathF.PI * 0.5f; }
        Text(ref cur, RoundLabel(r.Round), c.LabelX, ty, Design.Type.Heading, hl ? Design.Gold : Design.Ink, FontRole.Bold, c.LabelW);
        // Dealt in the dealers' class colours (C1), split by dealer when several dealt this round.
        var parts = new List<(long, Color)>();
        foreach (var (amount, slot) in r.Dealers()) parts.Add((amount, ClassColor(palette, slot)));
        SplitAt(ref cur, ref boxCur, ref barCur, c, y, h, Design.Space.S * k, r.Taken, r.Dealt, px,
            Design.Taken, Design.TakenText, parts.Count > 0 ? parts[0].Item2 : ClassColor(palette, 0), Design.Ink, parts: parts);

        if (c.LinesW > 0f)
            Text(ref cur, RecapRows.Count(r.Rows.Count, "line"), c.LinesX, cy - LineHeight(Design.Type.Small) * 0.5f, Design.Type.Small,
                Design.Muted, width: c.LinesW, align: HorizontalAlignment.Right);

        var foes = FightLog.FoeHits(r);
        var cards = FightLog.Cards(r);
        var amounts = new List<long>(foes.Count);
        foreach (var f in foes) amounts.Add(f.Amount);
        var fit = CombatLogLayout.FitStrip(c, amounts, cards.Count);

        // Enemy hits, right-aligned at the strip's end.
        float sword = Design.Icon.Small * k, face = Design.Icon.Small * k;
        float fx = c.StripEnd - fit.FoesW;
        for (int i = 0; i < fit.Foes; i++)
        {
            var f = foes[i];
            Box(ref boxCur, fx, cy - sword * 0.5f, sword, sword, Design.FoeFill, Design.TakenText, 1f, Design.Space.XS * k);
            if (GameAssets.IntentAttackIcon((int)Math.Min(f.Amount, int.MaxValue)) is { } st)
            {
                var ic = NextIcon(ref iconCur);
                ic.Texture = st;
                ic.SetPosition(new Vector2(fx + 1f, cy - sword * 0.5f + 1f)); ic.SetSize(new Vector2(sword - 2f, sword - 2f));
            }
            float tx = fx + sword + Design.Space.XS * k;
            if (f.TargetSlot >= 0) PlayerBadge(ref cur, ref boxCur, ref iconCur, f.TargetSlot, tx, cy - face * 0.5f, face, palette);
            else FoeBadge(ref cur, ref boxCur, ref iconCur, f.TargetName, tx, cy - face * 0.5f, face);
            Text(ref cur, CountText(f.Amount, 2), tx + face + Design.Space.XS * k, cy - LineHeight(Design.Type.Small) * 0.5f,
                Design.Type.Small, Design.TakenText, FontRole.Numeric);
            fx += CombatLogLayout.FoeHitWidth(f.Amount, k) + Design.Space.S * k;
        }

        // Cards, biggest first, from the strip's start; "+N" in the last slot when some don't fit.
        float cw = Design.Icon.Medium * k, step = CombatLogLayout.CardStep(k), cx = c.StripX;
        for (int i = 0; i < fit.Cards; i++)
        {
            var card = cards[i];
            var edge = palette[Math.Clamp(card.Slot, 0, palette.Length - 1)];
            float top = cy - cw * 0.5f;
            Box(ref boxCur, cx - 1.5f, top - 1.5f, cw + 3f, cw + 3f, Design.Inset, edge, 1.5f, Design.Space.XS * k);
            if (CardTex(card.Icon, card.Ability, card.Amount, out bool cover) is { } tex)
            {
                var ic = NextIcon(ref iconCur);
                ic.Texture = tex;
                if (cover) ic.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;
                ic.SetPosition(new Vector2(cx, top)); ic.SetSize(new Vector2(cw, cw));
            }
            cx += step;
        }
        if (fit.More)
            Text(ref cur, $"+{cards.Count - fit.Cards}", cx, cy - LineHeight(Design.Type.Small) * 0.5f, Design.Type.Small, Design.Muted,
                FontRole.Numeric, step);
    }

    // A card / source's art for the summary strip: its own (a portrait, cropped to cover), else a name lookup.
    private Texture2D? CardTex(string? icon, string? ability, long amount, out bool cover)
    {
        cover = false;
        try
        {
            if (icon != null && LoadTex(icon) is { } own) { cover = GameArt.IsCardPortrait(icon); return own; }
            if (ability != null && FallbackIcon(ability, amount, false) is { } byName) return byName;
        }
        catch { }
        return null;
    }

    // One line of an open round: who, ability (with ×N) and target in the left column, then the hit on the shared
    // centre line: HP lost (and Buffer saves) to the left, damage dealt (and heals) to the right. Hover for its hits.
    private void RenderLogLine(ref int cur, ref int barCur, ref int iconCur, ref int boxCur, RoundSummary r, int ri, int j, float y,
                               LogColumns c, float px, Color[] palette, float k)
    {
        var row = r.Rows[j];
        float rowH = FightLog.LineH * k, inset = Design.Space.S * k;
        var hot = new Rect2(c.X + inset, y, c.W - 2f * inset, rowH);
        if (hot.HasPoint(_mouse)) Box(ref boxCur, hot.Position.X, y, hot.Size.X, rowH, Design.Hover, default, 0f, Design.Space.XS * k);
        AddHot(Hot.Row, hot.Position.X, y, hot.Size.X, rowH, ri, j);

        float med = Design.Icon.Medium * k, small = Design.Icon.Small * k;
        float by = y + (rowH - med) * 0.5f;
        if (row.WhoSlot >= 0) PlayerBadge(ref cur, ref boxCur, ref iconCur, row.WhoSlot, c.WhoX, by, med, palette);
        else FoeBadge(ref cur, ref boxCur, ref iconCur, row.WhoName, c.WhoX, by, med);

        var tex = AbilityIcon(row, out bool cover);
        var cv = new LogCanvas(this, cur, boxCur, iconCur, barCur);
        LogRowPainter.Ability(cv, tex, cover, row.Count, c.AbilityX, by, med);
        cv.Done(ref cur, ref boxCur, ref iconCur, ref barCur);

        float ty = y + (rowH - small) * 0.5f;
        if (row.TargetSlot >= 0) PlayerBadge(ref cur, ref boxCur, ref iconCur, row.TargetSlot, c.TargetX, ty, small, palette);
        else if (row.TargetName != null) FoeBadge(ref cur, ref boxCur, ref iconCur, row.TargetName, c.TargetX, ty, small);

        int side = FightLog.Side(row);
        var (bar, num) = row.Kind switch
        {
            HitKind.Taken or HitKind.Absorbed => (Design.Taken, Design.TakenText),
            HitKind.Buffered => (Design.Saved, Design.Saved),
            HitKind.Healed => (Design.Healed, Design.Healed),
            _ => (ClassColor(palette, row.WhoSlot), Design.Ink),   // dealt: the dealer's class colour (C1)
        };
        SplitAt(ref cur, ref boxCur, ref barCur, c, y, rowH, Design.Space.S * k * 0.75f, side < 0 ? row.Amount : 0,
            side > 0 ? row.Amount : 0, px, bar, num, bar, num);
    }

    // The split bar every log row and the fight screen's totals use (B2, B3, B5): a centre line at c.Mid the row's
    // height, the left value's number Design.Split.Gap from the line and its bar growing outward from there, the right
    // value mirrored. One px-per-damage for both sides (FightLog.PxPerDamage); a bar never leaves its side's room.
    private void SplitAt(ref int cur, ref int boxCur, ref int barCur, LogColumns c, float y, float rowH, float barH,
                         long left, long right, float pxPer, Color leftBar, Color leftNum, Color rightBar, Color rightNum,
                         bool showZero = false, IReadOnlyList<(long, Color)>? parts = null)
    {
        var cv = new LogCanvas(this, cur, boxCur, 0, barCur);
        LogRowPainter.Split(cv, c, y, rowH, barH, left, right, pxPer, leftBar, leftNum, rightBar, rightNum, showZero,
            left > 0 || showZero ? CountText(left, 2) : null, right > 0 || showZero ? CountText(right, 2) : null,
            rightParts: parts);
        int ic = 0;
        cv.Done(ref cur, ref boxCur, ref ic, ref barCur);
    }

    // The shared row painter's canvas over this view's pools (LogRowPainter draws every log surface's rows).
    private sealed class LogCanvas : ILogCanvas
    {
        private readonly DamageDetailView _v;
        private int _cur, _box, _icon, _bar;
        public LogCanvas(DamageDetailView v, int cur, int box, int icon, int bar = -1) { _v = v; _cur = cur; _box = box; _icon = icon; _bar = bar; }
        public float K => _v._fontScale;

        public void Done(ref int cur, ref int box, ref int icon) { cur = _cur; box = _box; icon = _icon; }
        public void Done(ref int cur, ref int box, ref int icon, ref int bar) { Done(ref cur, ref box, ref icon); if (_bar >= 0) bar = _bar; }

        public void Box(float x, float y, float w, float h, Color bg, Color border, float borderW, float radius, bool left = true, bool right = true) =>
            _v.Box(ref _box, x, y, w, h, bg, border, borderW, radius, left, right);

        public void Rect(float x, float y, float w, float h, Color c)
        {
            if (_bar < 0) { Box(x, y, w, h, c, default, 0f, 0f); return; }
            var r = _v.NextBar(ref _bar);
            r.Color = TakenFill.Paint(r, c, w, h, K);
            r.SetPosition(new Vector2(x, y));
            r.SetSize(new Vector2(w, h));
        }

        public void Icon(Texture2D tex, float x, float y, float w, float h, bool cover)
        {
            var ic = _v.NextIcon(ref _icon);
            ic.Texture = tex;
            if (cover) ic.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;
            ic.SetPosition(new Vector2(x, y));
            ic.SetSize(new Vector2(w, h));
        }

        public float Text(string text, float x, float y, int size, Color color, LogTextRole role, float width = 0f,
                          HorizontalAlignment align = HorizontalAlignment.Left)
        {
            var fr = role switch { LogTextRole.Bold => FontRole.Bold, LogTextRole.Numeric => FontRole.Numeric, _ => FontRole.Body };
            return MeasureLabel(_v.Text(ref _cur, text, x, y, size, color, fr, width, align));
        }

        public float LineHeight(int size) => _v.LineHeight(size);
    }

    // The fight screen's per-player totals: the same split bar, its centre line in the middle of `w`, one scale.
    // A player's class colour (C1); Design.Dealt only when the slot is unknown (no player dealt it).
    private static Color ClassColor(Color[] palette, int slot) =>
        slot >= 0 && palette.Length > 0 ? palette[Math.Min(slot, palette.Length - 1)] : Design.Dealt;

    private void SplitBar(ref int cur, ref int boxCur, ref int barCur, float x, float y, float w, float rowH, long taken, long dealt,
                          long scale, float k, Color dealtColor)
    {
        float half = w * 0.5f;
        var c = new LogColumns(x, w, k, false, x, x, 0f, x, x, x, x, x + half, half, half, x + w, x + w, x + w, 0f);
        float px = FightLog.PxPerDamage(half, half, scale, scale, c.NumberSlot, c.Gap);
        SplitAt(ref cur, ref boxCur, ref barCur, c, y, rowH, Design.Space.S * k, taken, dealt, px,
            Design.Taken, Design.TakenText, dealtColor, Design.Ink, showZero: true);
    }
}
