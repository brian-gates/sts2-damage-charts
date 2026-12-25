using System;
using System.Collections.Generic;

namespace STS2_DamageCharts.Tracking;

// Pure (no Godot / game refs) model behind the single-fight screen: a fight's hits as one summary per round,
// each with its dealt/taken totals and its hits merged into icon rows (who, ability, target), plus each player's
// fight totals. The screen is shared by the in-combat breakdown (live hits) and the run recap's click-through
// (a stored fight). Compiled straight into the unit tests.

// One icon row of a round card: every hit of the same kind, dealer, ability and target folded together.
//  - Dealt: Who is the dealing player (WhoSlot), Ability the card / power / orb (Source), Target the enemy.
//  - Taken, Absorbed, Buffered: Who is the attacker (WhoName; WhoSlot for self-damage), Ability the hit's own
//    art when it has any (a power), else the attack itself; Target the player who lost HP (or whose pet did).
//  - Healed: Who is the healed player; no target.  Potion: Who is the user, Ability the potion.
internal sealed class RoundRow
{
    public HitKind Kind;
    public int WhoSlot = -1;          // a player side; -1 = an enemy or unknown
    public string? WhoName;           // the attacker's name when WhoSlot is -1
    public string? Ability;           // display name; null = a plain attack / heal
    public string? AbilityId;
    public string? Icon;              // the ability's art path, when the hit carried one
    public int TargetSlot = -1;
    public string? TargetName;
    public long Amount;               // summed (0 for potions)
    public int Count;                 // hits folded into this row
    public readonly List<long> Hits = new();   // each hit's amount, first FightRounds.HitsKept kept

    public bool IsTaken => Kind is HitKind.Taken or HitKind.Absorbed;
    public bool HasAmount => Kind != HitKind.Potion;
}

internal sealed class RoundSummary
{
    public int Round;
    public long Dealt;
    public long Taken;
    public long[] DealtBy = Array.Empty<long>();   // per player slot: the round's dealt bar is split by dealer (C1)
    public readonly List<RoundRow> Rows = new();   // first-seen order

    // The round's dealt amount by dealer, in slot order, players who dealt nothing left out: each part is drawn in
    // that player's class colour.
    public List<(long Amount, int Slot)> Dealers()
    {
        var parts = new List<(long, int)>();
        for (int s = 0; s < DealtBy.Length; s++) if (DealtBy[s] > 0) parts.Add((DealtBy[s], s));
        return parts;
    }
}

internal sealed class FightRoundsView
{
    public readonly List<RoundSummary> Rounds = new();   // ascending round
    public long[] Dealt = Array.Empty<long>();           // per player slot, the whole fight
    public long[] Taken = Array.Empty<long>();
    public long MaxRowAmount;                            // the biggest merged row, for the row bars' scale
    public long MaxRoundDealt, MaxRoundTaken;            // the biggest round each way, for the split bars
    public long MaxPlayer;                               // the biggest player total either way, for the sidebar

    public long TotalDealt { get { long t = 0; foreach (var d in Dealt) t += d; return t; } }
    public long TotalTaken { get { long t = 0; foreach (var d in Taken) t += d; return t; } }
}

// Which rounds one page of the card grid shows. Page is 0-based; Label reads "Rounds 7–12 of 14".
internal readonly record struct RoundPage(int Page, int Pages, int First, int Count, string Label);

internal static class FightRounds
{
    public const int HitsKept = 12;
    public const int PerPage = 6;

    public static FightRoundsView Build(IReadOnlyList<Hit> hits, int playerCount)
    {
        playerCount = Math.Max(1, playerCount);
        var v = new FightRoundsView { Dealt = new long[playerCount], Taken = new long[playerCount] };
        var byRound = new Dictionary<int, RoundSummary>();
        var rowIndex = new Dictionary<(int Round, HitKind Kind, int Who, string? WhoName, string? Ability, int Target, string? TargetName), RoundRow>();

        foreach (var h in hits)
        {
            if (!byRound.TryGetValue(h.Round, out var rs))
            {
                rs = new RoundSummary { Round = h.Round, DealtBy = new long[playerCount] };
                byRound[h.Round] = rs;
            }
            long amount = h.Kind == HitKind.Potion ? 0 : Math.Max(0, h.Amount);
            if (h.Kind == HitKind.Dealt)
            {
                rs.Dealt += amount;
                if (h.Slot >= 0 && h.Slot < playerCount) { v.Dealt[h.Slot] += amount; rs.DealtBy[h.Slot] += amount; }
            }
            else if (h.Kind == HitKind.Taken)
            {
                rs.Taken += amount;
                if (h.Slot >= 0 && h.Slot < playerCount) v.Taken[h.Slot] += amount;
            }

            var shape = Shape(h);
            var key = (h.Round, h.Kind, shape.WhoSlot, shape.WhoName, shape.Ability, shape.TargetSlot, shape.TargetName);
            if (!rowIndex.TryGetValue(key, out var row))
            {
                row = shape;
                row.Kind = h.Kind;
                rowIndex[key] = row;
                rs.Rows.Add(row);
            }
            row.Amount += amount;
            row.Count++;
            if (row.Icon == null && h.Icon != null) row.Icon = h.Icon;
            if (row.AbilityId == null && h.SourceId != null) row.AbilityId = h.SourceId;
            if (row.Hits.Count < HitsKept) row.Hits.Add(amount);
        }

        var rounds = new List<int>(byRound.Keys);
        rounds.Sort();
        foreach (int r in rounds)
        {
            var rs = byRound[r];
            v.Rounds.Add(rs);
            v.MaxRoundDealt = Math.Max(v.MaxRoundDealt, rs.Dealt);
            v.MaxRoundTaken = Math.Max(v.MaxRoundTaken, rs.Taken);
            foreach (var row in rs.Rows) if (row.HasAmount) v.MaxRowAmount = Math.Max(v.MaxRowAmount, row.Amount);
        }
        for (int s = 0; s < playerCount; s++) v.MaxPlayer = Math.Max(v.MaxPlayer, Math.Max(v.Dealt[s], v.Taken[s]));
        return v;
    }

    // Who / ability / target of one hit, by kind (see RoundRow).
    private static RoundRow Shape(in Hit h)
    {
        switch (h.Kind)
        {
            case HitKind.Taken:
            case HitKind.Absorbed:
            case HitKind.Buffered:
                return new RoundRow
                {
                    WhoSlot = h.SourceSlot,
                    WhoName = h.SourceSlot >= 0 ? null : h.Source,
                    // A hit with its own art came from a power or card (Poison, a self-damage card); a monster's
                    // attack has none and draws as the attack intent.
                    Ability = h.Icon != null ? h.Source : null,
                    TargetSlot = h.Slot,
                    TargetName = h.Slot >= 0 ? null : h.Target,
                };
            case HitKind.Healed:
                return new RoundRow { WhoSlot = h.Slot, Ability = h.Source };
            default:   // Dealt, Potion
                return new RoundRow
                {
                    WhoSlot = h.Slot,
                    Ability = h.Source,
                    TargetSlot = h.TargetSlot,
                    TargetName = h.TargetSlot >= 0 ? null : h.Target,
                };
        }
    }

    // The fight's hits as per-round chart rows, the same rows DamageTracker.Snapshot() builds live: every round from
    // the first to the last (empty ones included), per player the dealt total with one segment per dealt hit (source,
    // amount, icon) and the taken total (HitKind.Taken only).
    public static List<ChartRow> ToChartRows(IReadOnlyList<Hit> hits, int playerCount)
    {
        playerCount = Math.Max(1, playerCount);
        var rows = new List<ChartRow>();
        if (hits.Count == 0) return rows;
        int minR = int.MaxValue, maxR = int.MinValue;
        foreach (var h in hits)
        {
            if (h.Kind is not (HitKind.Dealt or HitKind.Taken)) continue;
            minR = Math.Min(minR, h.Round); maxR = Math.Max(maxR, h.Round);
        }
        if (minR > maxR) return rows;
        var byRound = new Dictionary<int, ChartRow>();
        for (int r = minR; r <= maxR; r++)
        {
            var segs = new List<DealtSeg>[playerCount];
            for (int s = 0; s < playerCount; s++) segs[s] = new List<DealtSeg>();
            var row = new ChartRow(r, new int[playerCount], new int[playerCount], segs);
            rows.Add(row);
            byRound[r] = row;
        }
        foreach (var h in hits)
        {
            if (h.Slot < 0 || h.Slot >= playerCount || !byRound.TryGetValue(h.Round, out var row)) continue;
            int amount = (int)Math.Clamp(h.Amount, 0, int.MaxValue);
            if (h.Kind == HitKind.Dealt)
            {
                row.Dealt[h.Slot] += amount;
                row.DealtSegs[h.Slot].Add(new DealtSeg(amount, h.Icon, h.Source ?? "Unknown"));
            }
            else if (h.Kind == HitKind.Taken) row.Taken[h.Slot] += amount;
        }
        return rows;
    }

    // One page of the round grid. page < 0 (or past the end) = the last page, which a live fight follows.
    public static RoundPage Page(int roundCount, int page, int perPage = PerPage)
    {
        perPage = Math.Max(1, perPage);
        if (roundCount <= 0) return new RoundPage(0, 1, 0, 0, "No rounds yet");
        int pages = (roundCount + perPage - 1) / perPage;
        if (page < 0 || page >= pages) page = pages - 1;
        int first = page * perPage;
        int count = Math.Min(perPage, roundCount - first);
        string label = count == 1
            ? $"Round {first + 1} of {roundCount}"
            : $"Rounds {first + 1}–{first + count} of {roundCount}";
        return new RoundPage(page, pages, first, count, label);
    }

    // How many of a card's rows fit in `capacity` lines: all of them, or capacity - 1 plus a "+ N more" line.
    public static (int Shown, int More) FitRows(int rows, int capacity)
    {
        rows = Math.Max(0, rows);
        capacity = Math.Max(1, capacity);
        if (rows <= capacity) return (rows, 0);
        int shown = capacity - 1;
        return (shown, rows - shown);
    }

    // A player's initial for the class badge: the first letter or digit of the label, upper-cased; "?" when none.
    public static string Initial(string? label)
    {
        if (!string.IsNullOrEmpty(label))
            foreach (char c in label)
                if (char.IsLetterOrDigit(c)) return char.ToUpperInvariant(c).ToString();
        return "?";
    }

    // An enemy's initials for its badge ("Gremlin Nob" -> "GN"), at most two letters; "?" when none.
    public static string Initials(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "?";
        var sb = new System.Text.StringBuilder(2);
        foreach (var word in name.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (char c in word)
                if (char.IsLetterOrDigit(c)) { sb.Append(char.ToUpperInvariant(c)); break; }
            if (sb.Length == 2) break;
        }
        return sb.Length > 0 ? sb.ToString() : "?";
    }

    // The tooltip card for one row: title "Shiv ×3" (or the attacker / heal), the line "Brian → Gremlin Nob", and
    // each hit ("Hit 1 · 10") as a row of a single section. Pure strings in, GroupDetail out.
    public static GroupDetail RowDetail(RoundRow row, int round, Func<int, string> playerName)
    {
        string who = row.WhoSlot >= 0 ? playerName(row.WhoSlot) : row.WhoName ?? "?";
        string target = row.TargetSlot >= 0 ? playerName(row.TargetSlot) : row.TargetName ?? "";
        string ability = row.Ability ?? row.Kind switch
        {
            HitKind.Healed => "Heal",
            HitKind.Taken or HitKind.Absorbed or HitKind.Buffered => "Attack",
            _ => "Hit",
        };
        string title = row.Count > 1 ? $"{ability} ×{row.Count}" : ability;
        string line = target.Length > 0 ? $"{who} on {target}" : who;   // R1: no arrows in drawn text
        string kind = row.Kind switch
        {
            HitKind.Dealt => "dealt",
            HitKind.Taken => "taken",
            HitKind.Absorbed => "absorbed by a pet",
            HitKind.Buffered => "saved by Buffer",
            HitKind.Healed => "healed",
            _ => "used",
        };
        var d = new GroupDetail { Title = title, ShowPct = false, MaxRows = HitsKept, HideEmptySides = true };
        // The label's colour is the who's: a player's own slot, else the target player's.
        int colorSlot = row.WhoSlot >= 0 ? row.WhoSlot : Math.Max(0, row.TargetSlot);
        var p = new PlayerDetail { Slot = colorSlot, Label = $"{line} · Round {round}" };
        p.DealtLabel = row.Kind switch
        {
            HitKind.Healed => "Healed",
            HitKind.Buffered => "Saved by Buffer",
            HitKind.Potion => "Used",
            _ => "Dealt",
        };
        var hits = new List<DetailRow>();
        if (row.HasAmount)
        {
            string hit = row.Kind == HitKind.Healed ? "Heal" : "Hit";
            for (int i = 0; i < row.Hits.Count; i++)
                hits.Add(new DetailRow($"{hit} {i + 1}", row.Hits[i], 0, null, 0));
            if (row.Count > row.Hits.Count)
                hits.Add(new DetailRow($"+ {RecapRows.Count(row.Count - row.Hits.Count, "more hit")}", row.Amount - Sum(row.Hits), 0, null, 0));
        }
        else hits.Add(new DetailRow(kind, 0, row.Count, row.Icon, 0));
        // A hit on a player (or their pet) reads as taken, in red; everything else on the first section.
        if (row.IsTaken) { p.TakenTotal = row.Amount; p.Taken = hits; }
        else { p.DealtTotal = row.HasAmount ? row.Amount : row.Count; p.Dealt = hits; }
        d.Players.Add(p);
        return d;
    }

    private static long Sum(List<long> xs) { long t = 0; foreach (var x in xs) t += x; return t; }
}
