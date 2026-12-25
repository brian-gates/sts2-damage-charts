using System;
using System.Collections.Generic;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Tracking;

// Pure model behind the run recap's player cards and per-fight chart (layout of spiresync.app's run page):
// each player's top sources as share-of-total rows with one "Everything else" row folding the rest, and the
// per-fight dealt-above / taken-below columns. Compiled straight into the unit tests.

// One source row of a player card. Share is the source's part of the player's total (0..1) and sizes the bar;
// Pct is the same, rounded. IsRest marks the "Everything else" row (Rest holds what it folds).
internal readonly record struct ShareRow(string Name, long Amount, string? Icon, double Share, int Pct, int Hits, bool IsRest);

// One fight's column: per-player dealt and taken, and what the fight was (for the Elite / Boss markers).
internal sealed class FightColumn
{
    public int Fight;                       // 1-based
    public FightMeta Meta = new();
    public long[] Dealt = Array.Empty<long>();
    public long[] Taken = Array.Empty<long>();
}

// Where the chart's centre line sits and how tall each side may grow: one damage per pixel on both sides, the
// line placed where the biggest dealt bar and the biggest taken bar meet (as spiresync.app's chartSplit).
internal readonly record struct ChartSplit(float DealtH, float TakenH, double PxPerDamage);

internal static class RecapRows
{
    public const int TopSources = 4;
    public const string RestName = "Everything else";

    // The top `top` sources of a list sorted by amount, then one "Everything else" row for the rest. A list with
    // just one source past `top` shows it instead (folding a single source helps no one). `rest` gets the
    // folded sources (empty when nothing was folded).
    public static List<ShareRow> Top(IReadOnlyList<SourceEntry> sorted, long total, int top, out List<SourceEntry> rest)
    {
        rest = new List<SourceEntry>();
        top = Math.Max(1, top);
        var rows = new List<ShareRow>(Math.Min(sorted.Count, top + 1));
        bool fold = sorted.Count > top + 1;
        int shown = fold ? top : sorted.Count;
        for (int i = 0; i < shown; i++)
        {
            var e = sorted[i];
            rows.Add(new ShareRow(e.Name, e.Total, e.Icon, Share(e.Total, total), GroupDetails.Pct(e.Total, total), e.Hits, false));
        }
        if (fold)
        {
            long sum = 0;
            for (int i = top; i < sorted.Count; i++) { rest.Add(sorted[i]); sum += sorted[i].Total; }
            rows.Add(new ShareRow(RestName, sum, null, Share(sum, total), GroupDetails.Pct(sum, total), 0, true));
        }
        return rows;
    }

    // ----- Player card sizing (mockup px) -----
    // A card is its fixed parts (badge row, tiles, block line, two list headings, padding) plus one line per source
    // row and a potions line when anyone used one. Cards are sized to their content, never stretched.
    public const float CardBase = 188f, PotionsLine = 20f, RowMax = 28f, RowMin = 22f;

    // The card's potions row (the summary's look): each potion an icon (Icon.Small), "×N" beside it when used more than
    // once, no label. Slot: icon, gap, room for "×NN", spacing; k = mockup px to screen px. When they don't all fit
    // `width`, as many as fit and a "+N" chip after them.
    public static float PotionStep(float k) => (Design.Icon.Small + Design.Space.XS + Design.Type.Small * 1.6f + Design.Space.S) * k;
    public static float PotionMoreW(float k) => Design.Type.Small * 0.6f * 3f * k;
    public static (int Shown, bool More) PotionFit(int count, float width, float k)
    {
        if (count <= 0) return (0, false);
        float step = PotionStep(k);
        if (count * step - Design.Space.S * k <= width + 0.01f) return (count, false);
        int shown = Math.Max(0, (int)Math.Floor((width - PotionMoreW(k) + Design.Space.S * k) / step));
        return (Math.Min(shown, count - 1), true);
    }

    // Lines a list of `count` sources takes with `top` shown: all of them when at most one would fold, else top + the
    // "Everything else" row; an empty list still shows its "—" line.
    public static int Lines(int count, int top) => Math.Max(1, count <= top + 1 ? count : top + 1);

    // How many sources each card lists and how tall rows and cards are: top 8 with one or two players (wider cards
    // have room), top 4 with more, fewer only when even RowMin rows would not fit `available`. Every card gets the
    // tallest card's height so they line up.
    public static (int Top, float RowH, float Height) FitCards(int players, int[] dealtCounts, int[] takenCounts,
                                                                bool anyPotions, float available)
    {
        int prefer = players <= 2 ? 8 : TopSources;
        float fixedH = CardBase + (anyPotions ? PotionsLine : 0f);
        (int, float, float) last = default;
        for (int top = prefer; top >= 2; top--)
        {
            int lines = 0;
            for (int s = 0; s < players; s++)
            {
                int d = s < dealtCounts.Length ? dealtCounts[s] : 0, t = s < takenCounts.Length ? takenCounts[s] : 0;
                lines = Math.Max(lines, Lines(d, top) + Lines(t, top));
            }
            float rowH = Math.Clamp((available - fixedH) / Math.Max(1, lines), RowMin, RowMax);
            last = (top, rowH, fixedH + lines * rowH);
            if (last.Item3 <= available + 0.5f) return last;
        }
        return last;
    }

    // "1 fight", "3 fights" (regular English plurals only).
    public static string Count(long n, string noun) => n == 1 ? $"{n} {noun}" : $"{n} {noun}s";

    public static double Share(long part, long total) => total > 0 ? Math.Clamp((double)part / total, 0.0, 1.0) : 0.0;

    // A bar's filled width for a share, never thinner than `min` for a non-zero amount (the site's 1% floor).
    public static float BarWidth(double share, float track, float min)
    {
        if (share <= 0 || track <= 0f) return 0f;
        return Math.Clamp((float)(share * track), Math.Min(min, track), track);
    }

    public static ChartSplit Split(long maxDealt, long maxTaken, float height)
    {
        maxDealt = Math.Max(0, maxDealt);
        maxTaken = Math.Max(0, maxTaken);
        height = Math.Max(0f, height);
        long sum = maxDealt + maxTaken;
        if (sum <= 0) return new ChartSplit(height, 0f, 0.0);
        double px = height / sum;
        float dealtH = (float)(maxDealt * px);
        return new ChartSplit(dealtH, height - dealtH, px);
    }

    // Which column the x falls in (columns `colW` wide from `left`), or -1 outside them.
    public static int ColumnAt(float x, float left, float colW, int count)
    {
        if (count <= 0 || colW <= 0f || x < left) return -1;
        int i = (int)((x - left) / colW);
        return i < count ? i : -1;
    }

    // The hover card for one source row of a player card: its total and hits over the run, then the fights it
    // did the most in ("F31 · Boss · Queen"), each with its amount.
    public static GroupDetail SourceDetail(string playerLabel, bool taken, ShareRow row,
        IReadOnlyList<(int Fight, FightMeta Meta, long Amount, int Hits)> byFight, int maxFights = 6)
    {
        var d = new GroupDetail { Title = row.Name, ShowPct = false, MaxRows = maxFights, HideEmptySides = true };
        string side = taken ? "taken" : "dealt";
        int hits = 0;
        foreach (var f in byFight) hits += f.Hits;
        string label = $"{playerLabel} · {row.Pct}% of {side}";
        if (hits > 0) label += $" · {Count(hits, "hit")}";
        var p = new PlayerDetail { Label = label };
        var sorted = new List<(int Fight, FightMeta Meta, long Amount, int Hits)>(byFight);
        sorted.Sort((a, b) => a.Amount != b.Amount ? b.Amount.CompareTo(a.Amount) : a.Fight.CompareTo(b.Fight));
        var list = new List<DetailRow>(sorted.Count);
        foreach (var f in sorted) list.Add(new DetailRow(FightLabel(f.Fight, f.Meta), f.Amount, f.Hits, null, 0));
        if (taken) { p.TakenTotal = row.Amount; p.Taken = list; }
        else { p.DealtTotal = row.Amount; p.Dealt = list; }
        d.Players.Add(p);
        return d;
    }

    // The end-of-combat summary's hover card for one source row (its name is ellipsized in the column): the source in
    // full, its share of the side and its hits. taken null = a potion row (no amount, just "Used ×N").
    public static GroupDetail SummarySourceDetail(string playerLabel, bool? taken, SourceEntry e, long sideTotal)
    {
        var d = new GroupDetail { Title = e.Name, ShowPct = false, MaxRows = 1, HideEmptySides = true };
        var p = new PlayerDetail { Label = playerLabel };
        if (taken == null)
        {
            p.DealtLabel = "Used";
            p.Dealt = new List<DetailRow> { new(e.Name, e.Total, 0, e.Icon, 0) };
            p.DealtTotal = e.Total;
        }
        else
        {
            int pct = sideTotal > 0 ? (int)Math.Round(100.0 * e.Total / sideTotal) : 0;
            string name = e.Hits > 0 ? $"{pct}% of {(taken.Value ? "taken" : "dealt")} · {Count(e.Hits, "hit")}" : $"{pct}% of {(taken.Value ? "taken" : "dealt")}";
            var row = new List<DetailRow> { new(name, e.Total, e.Hits, e.Icon, pct) };
            if (taken.Value) { p.Taken = row; p.TakenTotal = e.Total; }
            else { p.Dealt = row; p.DealtTotal = e.Total; }
        }
        d.Players.Add(p);
        return d;
    }

    // The hover card for an "Everything else" row: every folded source with its amount and share.
    public static GroupDetail RestDetail(string playerLabel, bool taken, IReadOnlyList<SourceEntry> rest, long playerTotal, int maxRows = 10)
    {
        long sum = 0;
        foreach (var e in rest) sum += e.Total;
        var d = new GroupDetail { Title = RestName, ShowPct = true, MaxRows = maxRows, HideEmptySides = true };
        var p = new PlayerDetail { Label = $"{playerLabel} · {Count(rest.Count, "source")}" };
        var rows = new List<DetailRow>(rest.Count);
        foreach (var e in rest) rows.Add(new DetailRow(e.Name, e.Total, e.Hits, e.Icon, GroupDetails.Pct(e.Total, playerTotal)));
        if (taken) { p.TakenTotal = sum; p.Taken = rows; }
        else { p.DealtTotal = sum; p.Dealt = rows; }
        d.Players.Add(p);
        return d;
    }

    // The hover card for a fight column: what the fight was, then each player's dealt and taken.
    public static GroupDetail FightDetail(FightColumn col, string[] labels, int playerCount)
    {
        string title = FightLabel(col.Fight, col.Meta);
        if (col.Meta.Rounds > 0) title += $"{GroupDetails.Sep}{Count(col.Meta.Rounds, "round")}";
        var d = new GroupDetail { Title = title, ShowPct = false, MaxRows = 0 };
        for (int s = 0; s < playerCount; s++)
        {
            d.Players.Add(new PlayerDetail
            {
                Slot = s,
                Label = playerCount > 1 ? GroupDetails.PlayerLabel(labels, s) : "",
                DealtTotal = s < col.Dealt.Length ? col.Dealt[s] : 0,
                TakenTotal = s < col.Taken.Length ? col.Taken[s] : 0,
            });
        }
        return d;
    }

    // "F31 · Boss · Queen", "F7 · Cultist", "Fight 3" when the floor is unknown.
    public static string FightLabel(int fight, FightMeta? meta)
    {
        string head = meta != null && meta.Floor > 0 ? $"F{meta.Floor}" : $"Fight {fight}";
        string kind = meta?.Kind switch { FightKind.Boss => "Boss", FightKind.Elite => "Elite", _ => "" };
        string name = meta != null && !GroupDetails.LooksLikeLocKey(meta.Name) ? meta.Name!.Trim() : "";
        var parts = new List<string> { head };
        if (kind.Length > 0) parts.Add(kind);
        if (name.Length > 0) parts.Add(name);
        return string.Join(GroupDetails.Sep, parts);
    }
}
