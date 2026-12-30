using System;
using System.Collections.Generic;

namespace STS2_DamageCharts.Forecast;

// The forecast hover's model (pure, unit-tested): the coming enemy turn as one round of the combat log. Left,
// INCOMING AT YOU: every hit before what prevents it (each enemy attack, DoTs, self damage if played, a hidden intent).
// Right, PREVENTED: what takes damage off, each with the HP it saves in the guaranteed case (an ally's Tank or
// Intercept, Block by source, Osty, Wuppy, Intangible, Tungsten Rod, Beating Remnant, Buffer; Regen as a note).
// Incoming minus prevented is the guaranteed loss (rows marked InTotal), which is what the panel shows.
// Below that, AT OSTY (Necrobinder, while Osty lives): each attack's share on Osty's HP in the worst case (after the
// player's Block and Osty's own), then what the turn costs him and whether it kills him. Not part of the player's sums.

internal enum LedgerSide { Incoming, Prevented }

// A row's art: an enemy attack (the intent sword, by damage), a power, card or relic by type name, Block, an orb, or
// a hidden intent.
internal enum LedgerArtKind { Attack, Power, Card, Relic, Orb, Block, Hidden, Heal }
internal readonly record struct LedgerArt(LedgerArtKind Kind, string? Id = null, int Amount = 0);

// Who: a player slot (>= 0), or an enemy by name (Slot -1). Target: the local player, unless TargetSlot says otherwise.
internal readonly record struct LedgerRow(
    LedgerSide Side, string Key, string Label, string? Tag, int Amount, int Hits, int WhoSlot, string? WhoName,
    LedgerArt Art, bool InTotal);

internal sealed class ForecastLedger
{
    public readonly List<LedgerRow> Incoming = new();
    public readonly List<LedgerRow> Prevented = new();
    public readonly List<LedgerRow> Osty = new();
    // Osty's HP now, his guaranteed and worst-case HP loss this turn, and whether the worst case kills him.
    public int OstyHp, OstyLossMin, OstyLoss;
    public bool OstyDies;
    public int IncomingTotal, PreventedTotal, MinLoss, MaxLoss, HpFrom, HpTo, HpToWorst, LocalSlot;
    // The watched teammate's name when this is their forecast (Co-op Spectate), else null: the wording says them, not you.
    public string? Viewing;
    public bool Hidden, Lethal, Safe;
    public string? Revive;

    // Nothing to itemize (PR #81: an empty hover reads as broken, so the view stays hidden).
    public bool IsEmpty => Incoming.Count == 0 && Prevented.Count == 0 && !Hidden;

    // The signed contribution of every row to the loss (incoming +, prevented -), by key: what the change tracker diffs.
    public Dictionary<string, int> Contributions()
    {
        var d = new Dictionary<string, int>();
        foreach (var r in Incoming) d[r.Key] = (d.TryGetValue(r.Key, out var v) ? v : 0) + r.Amount;
        foreach (var r in Prevented) d[r.Key] = (d.TryGetValue(r.Key, out var v) ? v : 0) - r.Amount;
        return d;
    }

    public LedgerRow? Find(string key)
    {
        foreach (var r in Incoming) if (r.Key == key) return r;
        foreach (var r in Prevented) if (r.Key == key) return r;
        return null;
    }

    public const string OwnBlockKey = "block:own", EndTurnBlockKey = "block:endturn";
    // Osty's badge: Bound Phylactery, the relic that summons him (the game has no Osty icon).
    public static readonly LedgerArt OstyArt = new(LedgerArtKind.Relic, "BoundPhylactery");

    public static ForecastLedger Build(ForecastResult r, int localSlot, Func<int, string>? playerName = null, string? viewing = null)
    {
        string Name(int slot) => playerName?.Invoke(slot) ?? $"P{slot + 1}";
        var L = new ForecastLedger
        {
            LocalSlot = localSlot, Viewing = viewing, MinLoss = r.MinLoss, MaxLoss = r.MaxLoss, Hidden = r.HasHidden, Lethal = r.IsLethal,
            Safe = r.IsSafe, Revive = r.Revived ? r.Revive : null,
            HpFrom = r.CurrentHp, HpTo = r.HpBeforeLoss - r.MinLoss, HpToWorst = r.HpLeft,
        };

        // ---- Incoming at you ----
        var seen = new Dictionary<string, int>();
        string Key(string prefix, string label)
        {
            string k = prefix + ":" + label;
            int n = seen.TryGetValue(k, out var c) ? c + 1 : 0;
            seen[k] = n;
            return n == 0 ? k : $"{k}#{n}";
        }
        var reductions = new List<(ForecastReduction R, int Amount)>();
        foreach (var it in r.Items)
        {
            switch (it.Kind)
            {
                case ForecastKind.Hidden:
                    L.Incoming.Add(new LedgerRow(LedgerSide.Incoming, Key("hidden", it.Label), it.Label, "intent hidden", 0, 0, -1, it.Label,
                        new LedgerArt(LedgerArtKind.Hidden), false));
                    continue;
                case ForecastKind.Attack:
                {
                    if (it.GrossTotal <= 0) continue;
                    string? tag = it.Hits > 1 ? $"{it.GrossPerHit}×{it.Hits}" : null;
                    if (it.Conditional) tag = tag == null ? "if it lands" : tag + ", if it lands";
                    // Keyed by the enemy (CombatId), not its name: two Louses keep their own rows when one dies.
                    L.Incoming.Add(new LedgerRow(LedgerSide.Incoming, Key("atk", it.Source ?? it.Label), it.Label, tag, it.GrossTotal, it.Hits, -1, it.Label,
                        new LedgerArt(LedgerArtKind.Attack, null, it.GrossPerHit), !it.Conditional));
                    if (!it.Conditional)
                        foreach (var red in it.Reductions) if (red.PerHit > 0) reductions.Add((red, red.PerHit * it.Hits));
                    break;
                }
                default:
                {
                    if (it.Total <= 0) continue;
                    string tag = it.Conditional ? "if played"
                        : it.NextTurnStart ? "unblockable, start of next turn"
                        : !it.Blockable ? "unblockable" : "end of turn";
                    L.Incoming.Add(new LedgerRow(LedgerSide.Incoming, Key(it.Kind == ForecastKind.SelfCard ? "card" : "dot", it.Label), it.Label, tag,
                        it.Total, it.Hits, it.Kind == ForecastKind.SelfCard ? localSlot : -1, null,
                        it.Art != null ? Art(it.Art, it.Kind == ForecastKind.SelfCard ? LedgerArtKind.Card : LedgerArtKind.Power)
                            : new LedgerArt(it.Kind == ForecastKind.SelfCard ? LedgerArtKind.Card : LedgerArtKind.Power, it.Label), !it.Conditional));
                    break;
                }
            }
        }
        // ---- At Osty ----
        L.OstyHp = r.OstyHp; L.OstyLossMin = r.OstyHpLossMin; L.OstyLoss = r.OstyHpLoss; L.OstyDies = r.OstyDies;
        var ostySeen = new Dictionary<string, int>();
        for (int i = 0; i < r.Items.Count && i < r.OstyHits.Count; i++)
        {
            int amount = r.OstyHits[i];
            if (amount <= 0) continue;
            var it = r.Items[i];
            string? tag = it.Hits > 1 ? $"{it.GrossPerHit}×{it.Hits}" : null;
            if (it.Conditional) tag = tag == null ? "if it lands" : tag + ", if it lands";
            string k = "osty:" + (it.Source ?? it.Label);
            int n = ostySeen.TryGetValue(k, out var c0) ? c0 + 1 : 0;
            ostySeen[k] = n;
            L.Osty.Add(new LedgerRow(LedgerSide.Incoming, n == 0 ? k : $"{k}#{n}", it.Label, tag, amount, it.Hits, -1, it.Label,
                new LedgerArt(LedgerArtKind.Attack, null, it.GrossPerHit), !it.Conditional));
        }

        if (r.HasHidden && !L.Incoming.Exists(x => x.Art.Kind == LedgerArtKind.Hidden))
            L.Incoming.Add(new LedgerRow(LedgerSide.Incoming, "hidden", "Hidden intent", "can't be read", 0, 0, -1, null,
                new LedgerArt(LedgerArtKind.Hidden), false));

        // ---- Prevented ----
        void Credit(string key, string label, string? tag, int amount, int slot, LedgerArt art, bool inTotal = true)
        {
            if (amount <= 0) return;
            int i = L.Prevented.FindIndex(x => x.Key == key);
            if (i >= 0) { var o = L.Prevented[i]; L.Prevented[i] = o with { Amount = o.Amount + amount }; return; }
            L.Prevented.Add(new LedgerRow(LedgerSide.Prevented, key, label, tag, amount, 0, slot, slot >= 0 ? Name(slot) : null, art, inTotal));
        }
        string? AllyTag(int slot) => slot >= 0 && slot != localSlot ? Name(slot) : null;

        // Effects already in the hits (an ally's Tank / Intercept, Intangible), in the order first met.
        foreach (var (red, amount) in reductions)
            Credit("red:" + red.Key, red.Label, AllyTag(red.Slot), amount, red.Slot, Art(red.Art, LedgerArtKind.Power));
        var c = r.Credits;
        Credit("wuppy", "Wuppy takes the hits", null, c.Wuppy, -1, new LedgerArt(LedgerArtKind.Relic, "Wuppy"));

        // Block, by source: the player's own first, allies' last, so an ally's Block is credited with what it adds.
        int used = c.Block;
        var inp = r.Inputs;
        int allyNow = 0, endTurnKnown = 0;
        foreach (var b in inp.BlockSources) { if (!b.EndTurn) allyNow += Math.Max(0, b.Amount); else endTurnKnown += Math.Max(0, b.Amount); }
        allyNow = Math.Min(allyNow, Math.Max(0, inp.Block));
        var order = new List<(string Key, string Label, int Amount, int Slot, LedgerArt Art)>
        {
            (OwnBlockKey, viewing != null ? $"{viewing}'s Block" : "Your Block", Math.Max(0, inp.Block) - allyNow, localSlot, new LedgerArt(LedgerArtKind.Block)),
        };
        foreach (var b in inp.BlockSources)
            if (b.EndTurn && (b.Slot == localSlot || b.Slot < 0))
                order.Add(("block:" + b.Key, b.Label, b.Amount, localSlot, Art(b.Art, LedgerArtKind.Block)));
        int endTurnRest = Math.Max(0, inp.EndTurnBlock - endTurnKnown);
        if (endTurnRest > 0) order.Add((EndTurnBlockKey, "End-of-turn Block", endTurnRest, localSlot, new LedgerArt(LedgerArtKind.Block)));
        int allyNowLeft = allyNow;
        foreach (var b in inp.BlockSources)
            if (!b.EndTurn && b.Slot != localSlot)
            {
                int a = Math.Min(b.Amount, allyNowLeft); allyNowLeft -= a;
                order.Add(("block:" + b.Key, b.Label, a, b.Slot, Art(b.Art, LedgerArtKind.Block)));
            }
        foreach (var b in inp.BlockSources)
            if (b.EndTurn && b.Slot >= 0 && b.Slot != localSlot)
                order.Add(("block:" + b.Key, b.Label, b.Amount, b.Slot, Art(b.Art, LedgerArtKind.Block)));
        foreach (var (key, label, amount, slot, art) in order)
        {
            int take = Math.Min(Math.Max(0, amount), used);
            used -= take;
            Credit(key, label, AllyTag(slot), take, slot, art);
        }
        // Rounding safety: block the sources didn't account for still counts.
        if (used > 0) Credit(OwnBlockKey, viewing != null ? $"{viewing}'s Block" : "Your Block", null, used, localSlot, new LedgerArt(LedgerArtKind.Block));

        Credit("osty", "Osty takes the hits", null, c.Osty, localSlot, OstyArt);
        Credit("red:intangible", "Intangible", null, c.Intangible, localSlot, new LedgerArt(LedgerArtKind.Power, "IntangiblePower"));
        Credit("rod", "Tungsten Rod", "1 less per hit", c.Rod, localSlot, new LedgerArt(LedgerArtKind.Relic, "TungstenRod"));
        Credit("remnant", "Beating Remnant", "at most 20 a turn", c.Remnant, localSlot, new LedgerArt(LedgerArtKind.Relic, "BeatingRemnant"));
        Credit("buffer", "Buffer", "cancels a hit", c.Buffer, localSlot, new LedgerArt(LedgerArtKind.Power, "BufferPower"));
        Credit("regen", "Regen", "heals before the enemy turn", r.Heal, localSlot, new LedgerArt(LedgerArtKind.Heal, "RegenPower"), inTotal: false);

        foreach (var x in L.Incoming) if (x.InTotal) L.IncomingTotal += x.Amount;
        foreach (var x in L.Prevented) if (x.InTotal) L.PreventedTotal += x.Amount;
        return L;
    }

    // The reader's art references are "kind:path" (power, card, relic, orb, block); anything else is an id of the
    // fallback kind, looked up by name.
    public static LedgerArt Art(string? art, LedgerArtKind fallback)
    {
        if (string.IsNullOrEmpty(art)) return new LedgerArt(fallback);
        int i = art.IndexOf(':');
        if (i > 0)
        {
            LedgerArtKind? kind = art[..i] switch
            {
                "power" => LedgerArtKind.Power, "card" => LedgerArtKind.Card, "relic" => LedgerArtKind.Relic,
                "orb" => LedgerArtKind.Orb, "block" => LedgerArtKind.Block, _ => null,
            };
            if (kind is { } k) return new LedgerArt(k, art[(i + 1)..]);
        }
        return new LedgerArt(fallback, art);
    }
}
