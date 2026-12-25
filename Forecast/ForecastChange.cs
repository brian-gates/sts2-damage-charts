using System;
using System.Collections.Generic;

namespace STS2_DamageCharts.Forecast;

// What last moved the forecast (pure, unit-tested). Each tick's ledger is compared with the previous one; when the
// loss changes, the cause is the row whose contribution moved the same way, preferring one that just appeared (the
// newest power, card or Block source), then the biggest move. The panel shows it as a chip for ChipMs or until the
// turn ends; the hover pins it as its "Changed" line for the rest of the turn.
internal readonly record struct ForecastChangeInfo(int OldLoss, int NewLoss, LedgerRow? Cause, long AtMs, int Round)
{
    public int Delta => NewLoss - OldLoss;
}

internal sealed class ForecastChangeTracker
{
    public const long ChipMs = 5000, FadeMs = 800;

    private Dictionary<string, int>? _prev;
    private ForecastLedger? _prevLedger;
    private int _prevLoss, _prevMin, _round = int.MinValue;

    public ForecastChangeInfo? Last { get; private set; }

    // The headline the panel shows is the range MinLoss–MaxLoss: a change in either end is a change (Block played
    // while the worst case is capped still moves the guaranteed loss). The chip names the end that moved, the worst
    // case first.
    private static int Loss(ForecastLedger l) => l.MaxLoss;

    public ForecastChangeInfo? Observe(ForecastLedger ledger, int round, long nowMs)
    {
        var now = ledger.Contributions();
        int loss = Loss(ledger), min = ledger.MinLoss;
        if (round != _round || _prev == null)
        {
            // A new turn starts clean: the first forecast of it is the baseline, not a change.
            _round = round; _prev = now; _prevLedger = ledger; _prevLoss = loss; _prevMin = min; Last = null;
            return null;
        }
        if (loss != _prevLoss || min != _prevMin)
        {
            var (from, to) = loss != _prevLoss ? (_prevLoss, loss) : (_prevMin, min);
            Last = new ForecastChangeInfo(from, to, FindCause(_prev, now, to - from, ledger, _prevLedger), nowMs, round);
        }
        else if (Last is { Cause: { } cause } last && ledger.Find(cause.Key) is { } fresh)
        {
            Last = last with { Cause = fresh };   // keep the pinned row's amounts current
        }
        _prev = now; _prevLedger = ledger; _prevLoss = loss; _prevMin = min;
        return Last;
    }

    public void Reset() { _prev = null; _prevLedger = null; Last = null; _round = int.MinValue; }

    private static LedgerRow? FindCause(Dictionary<string, int> before, Dictionary<string, int> after, int delta, ForecastLedger ledger,
                                       ForecastLedger? previous)
    {
        string? best = null;
        int bestScore = int.MinValue;
        var keys = new HashSet<string>(before.Keys);
        keys.UnionWith(after.Keys);
        foreach (var k in keys)
        {
            int b = before.TryGetValue(k, out var x) ? x : 0, a = after.TryGetValue(k, out var y) ? y : 0;
            int d = a - b;
            if (d == 0) continue;
            bool same = Math.Sign(d) == Math.Sign(delta);
            bool isNew = !before.ContainsKey(k);
            // Same direction first, then rows that just appeared, then the biggest move.
            int score = (same ? 1_000_000 : 0) + (isNew ? 100_000 : 0) + Math.Min(99_999, Math.Abs(d));
            if (score > bestScore || (score == bestScore && string.CompareOrdinal(k, best) < 0)) { bestScore = score; best = k; }
        }
        if (best == null) return null;
        // A row that went away (a power removed, Block spent): described as it was, with no amount now.
        if (ledger.Find(best) is { } row) return row;
        return previous?.Find(best) is { } gone ? gone with { Amount = 0, Tag = "gone" } : null;
    }

    // The hover's "Changed" line: "Clownsh0es played Hibernate: 16 to 10", "Your Block: 16 to 12", "Nob's attack:
    // 10 to 14". Written with "to", not an arrow (the guidelines keep the arrow for the log's own notation).
    public static string Describe(LedgerRow cause, ForecastChangeInfo ch, int localSlot, Func<int, string> name)
    {
        string src = cause.Label;
        int colon = src.IndexOf(':');
        if (colon > 0) src = src[..colon];
        string what = cause.Side == LedgerSide.Incoming && cause.WhoName != null && cause.Art.Kind == LedgerArtKind.Attack
            ? $"{cause.WhoName}'s attack"
            : cause.WhoSlot >= 0 && cause.WhoSlot != localSlot ? $"{name(cause.WhoSlot)} played {src}"
            : src;
        if (cause.Tag == "gone") what += " ended";
        return $"{what}: {ch.OldLoss} to {ch.NewLoss}";
    }

    // The chip's opacity: 1 for ChipMs, fading out over FadeMs; 0 once the turn moved on.
    public float ChipAlpha(long nowMs, int round)
    {
        if (Last is not { } l || l.Round != round) return 0f;
        long age = nowMs - l.AtMs;
        if (age < ChipMs) return 1f;
        return Math.Clamp(1f - (age - ChipMs) / (float)FadeMs, 0f, 1f);
    }
}
