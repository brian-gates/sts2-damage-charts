using System;
using System.Collections.Generic;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Tracking;

// Pure (no Godot / game refs) model behind the fight screen's combat log: one column, the fight's rounds in order,
// each a collapsible block (a summary row; open, one line per merged hit), ending with the outcome line. Holds the
// fold state (which rounds are open), the log's item list and its windowed scrolling (whole items, so nothing is
// ever drawn half outside the panel), the summary row's groupings and the split bars' shared scale. Compiled
// straight into the unit tests.

internal enum FightOutcome { Unknown = 0, Victory, Defeat }

internal enum LogItemKind { Summary, Line, Outcome }

// One drawn item: Height is its full slot (layout px), Lead the space above its content (a block's top padding).
internal readonly record struct LogItem(LogItemKind Kind, int RoundIndex, int RowIndex, float Height, float Lead);

// A summary row's card: every dealt hit of one player's source in the round, merged.
internal readonly record struct LogCard(int Slot, string? Ability, string? Icon, long Amount, int Count);
// A summary row's enemy hit: everything enemies took from one player (or their pet) in the round, merged.
internal readonly record struct LogFoeHit(int TargetSlot, string? TargetName, long Amount, int Count);

// Which rounds are open. Rounds are keyed by number, so the state survives the live fight adding rounds.
internal sealed class RoundFold
{
    private readonly HashSet<int> _open = new();
    private readonly HashSet<int> _touched = new();   // rounds the player opened or closed (Follow leaves them be)
    private int _followed = int.MinValue;

    public int Peek = int.MinValue;        // a round hovered in the per-round chart: shown open while hovered
    public int Highlight = int.MinValue;   // a round clicked in the per-round chart: drawn highlighted

    public bool IsOpen(int round) => round == Peek || _open.Contains(round);
    public bool IsHighlighted(int round) => round == Peek || round == Highlight;

    public void Toggle(int round)
    {
        _touched.Add(round);
        if (!_open.Remove(round)) _open.Add(round);
    }

    public void Open(int round) { _touched.Add(round); _open.Add(round); }

    public void ExpandAll(IEnumerable<int> rounds) { foreach (int r in rounds) { _open.Add(r); _touched.Add(r); } }

    public void CollapseAll(IEnumerable<int> rounds) { foreach (int r in rounds) _touched.Add(r); _open.Clear(); }

    // True when every round is open (the header toggle then reads "Collapse all"). No rounds: false.
    public bool AllOpen(IReadOnlyList<int> rounds)
    {
        if (rounds.Count == 0) return false;
        foreach (int r in rounds) if (!_open.Contains(r)) return false;
        return true;
    }

    // Live: the newest round is open. The round opened this way before it closes again, unless the player toggled it.
    public void Follow(int newest)
    {
        if (newest == _followed) return;
        if (_followed != int.MinValue && !_touched.Contains(_followed)) _open.Remove(_followed);
        _followed = newest;
        if (!_touched.Contains(newest)) _open.Add(newest);
    }

    public void Clear()
    {
        _open.Clear(); _touched.Clear();
        _followed = int.MinValue; Peek = int.MinValue; Highlight = int.MinValue;
    }
}

internal static class FightLog
{
    // Layout px (the surface's own px at ui_scale 1; the view multiplies by its scale), from the Design tokens: a summary
    // row is a large icon plus padding, a line a medium icon plus a hairline of room, gaps are spacing steps.
    public const float SummaryH = Design.Icon.Large + Design.Space.M, LineH = Design.Icon.Medium + Design.Space.XS, LineGap = 0f;
    public const float BlockTop = Design.Space.XS, BlockBottom = Design.Space.S, BlockGap = Design.Space.S, OutcomeH = Design.Icon.Large;

    // The log as drawn: per round its summary, and when open one line per row; then the outcome line.
    public static List<LogItem> Items(IReadOnlyList<RoundSummary> rounds, Func<int, bool> isOpen, bool outcome)
    {
        var items = new List<LogItem>();
        for (int i = 0; i < rounds.Count; i++)
        {
            var r = rounds[i];
            bool open = isOpen(r.Round) && r.Rows.Count > 0;
            items.Add(new LogItem(LogItemKind.Summary, i, -1, SummaryH + (open ? 0f : BlockGap), 0f));
            if (!open) continue;
            for (int j = 0; j < r.Rows.Count; j++)
            {
                bool first = j == 0, last = j == r.Rows.Count - 1;
                float lead = first ? BlockTop : 0f;
                float h = lead + LineH + (last ? BlockBottom + BlockGap : LineGap);
                items.Add(new LogItem(LogItemKind.Line, i, j, h, lead));
            }
        }
        if (outcome) items.Add(new LogItem(LogItemKind.Outcome, -1, -1, OutcomeH, 0f));
        return items;
    }

    public static float Height(IReadOnlyList<LogItem> items, int from = 0, int to = int.MaxValue)
    {
        float h = 0f;
        for (int i = Math.Max(0, from); i < items.Count && i <= to; i++) h += items[i].Height;
        return h;
    }

    // The first item that still lets the rest fit in viewH: the bottom of the log. 0 when everything fits.
    public static int LastStart(IReadOnlyList<LogItem> items, float viewH)
    {
        float h = 0f;
        for (int i = items.Count - 1; i >= 0; i--)
        {
            h += items[i].Height;
            if (h > viewH) return Math.Min(items.Count - 1, i + 1);
        }
        return 0;
    }

    public static int ClampFirst(IReadOnlyList<LogItem> items, int first, float viewH) =>
        Math.Clamp(first, 0, LastStart(items, viewH));

    // How many items from `first` fit in viewH (at least one, when any are left).
    public static int VisibleCount(IReadOnlyList<LogItem> items, int first, float viewH)
    {
        float h = 0f;
        int n = 0;
        for (int i = Math.Max(0, first); i < items.Count; i++)
        {
            h += items[i].Height;
            if (h > viewH && n > 0) break;
            n++;
        }
        return n;
    }

    // Scrolls as little as needed to show round `roundIndex`'s block: its summary always, its lines when they fit.
    public static int Reveal(IReadOnlyList<LogItem> items, int first, float viewH, int roundIndex)
    {
        int s = -1, e = -1;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].RoundIndex != roundIndex || items[i].Kind == LogItemKind.Outcome) continue;
            if (s < 0) s = i;
            e = i;
        }
        if (s < 0) return ClampFirst(items, first, viewH);
        if (s < first) return s;
        int f = first;
        while (f < s && Height(items, f, e) > viewH) f++;
        return ClampFirst(items, f, viewH);
    }

    // A summary row's cards: the round's dealt rows merged per (player, source), biggest first.
    public static List<LogCard> Cards(RoundSummary r)
    {
        var list = new List<LogCard>();
        var at = new Dictionary<(int, string?), int>();
        foreach (var row in r.Rows)
        {
            if (row.Kind != HitKind.Dealt) continue;
            var key = (row.WhoSlot, row.Ability);
            if (at.TryGetValue(key, out int i))
            {
                var c = list[i];
                list[i] = c with { Amount = c.Amount + row.Amount, Count = c.Count + row.Count, Icon = c.Icon ?? row.Icon };
            }
            else { at[key] = list.Count; list.Add(new LogCard(row.WhoSlot, row.Ability, row.Icon, row.Amount, row.Count)); }
        }
        // Stable: equal amounts keep the order they were played in.
        var order = new List<int>(list.Count);
        for (int i = 0; i < list.Count; i++) order.Add(i);
        order.Sort((a, b) => list[b].Amount != list[a].Amount ? list[b].Amount.CompareTo(list[a].Amount) : a.CompareTo(b));
        var sorted = new List<LogCard>(list.Count);
        foreach (int i in order) sorted.Add(list[i]);
        return sorted;
    }

    // A summary row's enemy hits: what enemies did to each player (HP or pet HP lost) in the round, first hit first.
    public static List<LogFoeHit> FoeHits(RoundSummary r)
    {
        var list = new List<LogFoeHit>();
        var at = new Dictionary<(int, string?), int>();
        foreach (var row in r.Rows)
        {
            if (!row.IsTaken || row.WhoSlot >= 0) continue;
            var key = (row.TargetSlot, row.TargetSlot >= 0 ? null : row.TargetName);
            if (at.TryGetValue(key, out int i))
            {
                var h = list[i];
                list[i] = h with { Amount = h.Amount + row.Amount, Count = h.Count + row.Count };
            }
            else { at[key] = list.Count; list.Add(new LogFoeHit(row.TargetSlot, key.Item2, row.Amount, row.Count)); }
        }
        return list;
    }

    // Which side of the centre line a line's bar takes: -1 left (HP lost, Buffer saves), +1 right (dealt, healed),
    // 0 none (potions).
    public static int Side(RoundRow row) => row.Kind switch
    {
        HitKind.Taken or HitKind.Absorbed or HitKind.Buffered => -1,
        HitKind.Dealt or HitKind.Healed => 1,
        _ => 0,
    };

    // The biggest line each side of the centre line in the fight, for the lines' shared scale.
    public static (long Left, long Right) LineMax(FightRoundsView fv)
    {
        long l = 0, r = 0;
        foreach (var rs in fv.Rounds)
            foreach (var row in rs.Rows)
            {
                int side = Side(row);
                if (side < 0) l = Math.Max(l, row.Amount);
                else if (side > 0) r = Math.Max(r, row.Amount);
            }
        return (l, r);
    }

    // One px-per-damage for both sides of a split bar: each side has `room` px, less a fixed slot for its number
    // (numW) and two gaps; the scale is the largest that still fits each side's biggest value. 0 when nothing to draw.
    public static float PxPerDamage(float leftRoom, float rightRoom, long maxLeft, long maxRight, float numW, float gap)
    {
        float best = float.MaxValue;
        if (maxLeft > 0) best = Math.Min(best, Math.Max(0f, leftRoom - numW - 2f * gap) / maxLeft);
        if (maxRight > 0) best = Math.Min(best, Math.Max(0f, rightRoom - numW - 2f * gap) / maxRight);
        return best == float.MaxValue ? 0f : best;
    }

    // The enemy that took the fight's last dealt hit (the one whose death ended it, for a win); null if none.
    public static string? LastFoe(IReadOnlyList<Hit> hits)
    {
        for (int i = hits.Count - 1; i >= 0; i--)
        {
            var h = hits[i];
            if (h.Kind == HitKind.Dealt && h.TargetSlot < 0 && !string.IsNullOrWhiteSpace(h.Target)) return h.Target;
        }
        return null;
    }

    // The log's last line: "Gremlin Nob dies · Victory in 6 rounds", "Defeat in round 4", or for a live fight
    // "Round 3 · in progress". An outcome not recorded (a fight from before it was) only counts the rounds.
    public static string OutcomeLine(FightOutcome outcome, string? lastFoe, int rounds, bool live)
    {
        rounds = Math.Max(0, rounds);
        if (live) return rounds > 0 ? $"Round {rounds} · in progress" : "Fight in progress";
        string inRounds = rounds == 1 ? "in 1 round" : $"in {rounds} rounds";
        return outcome switch
        {
            FightOutcome.Victory => string.IsNullOrWhiteSpace(lastFoe) ? $"Victory {inRounds}" : $"{lastFoe} dies · Victory {inRounds}",
            FightOutcome.Defeat => $"Defeat in round {rounds}",
            _ => rounds == 1 ? "Ended after 1 round" : $"Ended after {rounds} rounds",
        };
    }
}
