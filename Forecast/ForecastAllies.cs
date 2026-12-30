using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.ValueProps;
using STS2_DamageCharts.Common;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Forecast;

// What the forecast credits to whom: the effects already in an enemy's intent number (an ally's Tank or Intercept,
// Intangible) and where the player's Block comes from (an ally's Lift / Demonic Shield / Hibernate, the player's own
// end-of-turn sources). Read-only: every call below is a getter or a damage-preview hook the game itself runs to draw
// intents. Found against sts2.dll (v0.115) with ilspycmd; recorded in docs/incoming-damage-forecast.md.
internal static partial class ForecastReader
{
    // Art references the hover loads: "kind:res://path" (kind: power, card, relic, orb, block).
    internal const string BlockArt = "block:" + DefendIntentPath;
    private const string DefendIntentPath = "res://images/packed/intents/defend/intent_defend_00.png";

    private static string? PowerArt(object power) => GameAssets.PowerIconPath(power) is { } p ? "power:" + p : null;
    private static string? CardArt(object card) => GameAssets.CardPortraitPath(card) is { } p ? "card:" + p : null;
    private static string? RelicArt(object relic) => GameAssets.RelicIconPath(relic) is { } p ? "relic:" + p : null;

    private static int SlotOf(IReadOnlyList<Player> players, Player? p)
    {
        if (p == null) return -1;
        for (int i = 0; i < players.Count; i++) if (ReferenceEquals(players[i], p)) return i;
        return -1;
    }

    private static string Title(object model, string fallback) =>
        NameOr(TextHelper.SafeGetText(() => GetProp(model, "Title")), fallback);

    private static bool _reductionLogged;

    // The direct game calls below are compiled when first called; a game update that renames one throws
    // MissingMethodException at that point, in the caller. These wrappers are the callers: they catch it.
    private static List<ForecastReduction>? SafeReductions(object intentObj, Creature enemy, Player me, IReadOnlyList<Player> players, int shown)
    {
        try { return ReadReductions(intentObj, enemy, me, players, shown); }
        catch { return null; }
    }

    private static List<BlockSource> SafeAllyGivenBlock(CombatState cs, IReadOnlyList<Player> players, Player me)
    {
        try { return AllyGivenBlock(cs, players, me); }
        catch { return new List<BlockSource>(); }
    }

    // AttackIntent.GetSingleDamage's sum, against `me` (else the game's local player) instead of whoever a mod
    // makes it answer for. Null when the intent isn't an attack with a DamageCalc, or no player is known.
    private static int? SafeOwnIntentDamage(object intent, Creature enemy, Player? me)
    {
        try { return OwnIntentDamage(intent, enemy, me); }
        catch { return null; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int? OwnIntentDamage(object intentObj, Creature enemy, Player? me)
    {
        if (intentObj is not AttackIntent intent || intent.DamageCalc is not { } calc) return null;
        me ??= enemy.CombatState is { } ecs ? LocalContext.GetMe(ecs) : null;
        if (me?.Creature is not { } target) return null;
        decimal n = Hook.ModifyDamage(me.RunState, target.CombatState, target, enemy, calc(), ValueProp.Move, null, null,
            ModifyDamageHookType.All, CardPreviewMode.None, out _);
        return Math.Max(0, (int)n);
    }

    // AttackIntent.GetSingleDamage is floor((base + additive hooks) x every multiplicative hook, capped), run with the
    // local player as the target. The hooks that changed it come back from Hook.ModifyDamage; the ones that are powers
    // on the player taking damage off (an ally's GuardedPower from Tank, CoveredPower from Intercept, any other
    // applied by an ally) and the cap (IntangiblePower) are the reductions. Applied one at a time from the damage
    // without them, each is credited what it took off. Null when the intent isn't an attack or the rebuilt number
    // doesn't match what the game shows (then nothing is credited and the total stays the game's).
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<ForecastReduction>? ReadReductions(object intentObj, Creature enemy, Player me, IReadOnlyList<Player> players, int shown)
    {
        try
        {
            if (intentObj is not AttackIntent intent || intent.DamageCalc is not { } calc || me.Creature is not { } target) return null;
            var rs = me.RunState;
            var cs = target.CombatState;
            decimal raw = calc();
            decimal pre = Hook.ModifyDamage(rs, cs, target, enemy, raw, ValueProp.Move, null, null, ModifyDamageHookType.Additive,
                CardPreviewMode.None, out _);
            Hook.ModifyDamage(rs, cs, target, enemy, raw, ValueProp.Move, null, null, ModifyDamageHookType.All, CardPreviewMode.None,
                out IEnumerable<AbstractModel> mods);

            decimal others = 1m;
            var steps = new List<(decimal Mult, PowerModel Power)>();
            decimal cap = decimal.MaxValue;
            PowerModel? capper = null;
            foreach (var m in mods.Distinct())
            {
                decimal mult = m.ModifyDamageMultiplicative(target, pre, ValueProp.Move, enemy, null, null)
                               * m.ModifyDamageMultiplicativeLate(target, pre, ValueProp.Move, enemy, null, null);
                decimal c = m.ModifyDamageCap(target, ValueProp.Move, enemy, null, null);
                if (c < cap && m is PowerModel cp && ReferenceEquals(cp.Owner, target)) { cap = c; capper = cp; }
                if (mult == 1m) continue;
                if (mult < 1m && m is PowerModel p && ReferenceEquals(p.Owner, target)) steps.Add((mult, p));
                else others *= mult;
            }
            if (steps.Count == 0 && capper == null) return null;

            decimal cur = pre * others;
            int prev = Math.Max(0, (int)cur);
            var list = new List<ForecastReduction>();
            foreach (var (mult, p) in steps)
            {
                cur *= mult;
                int now = Math.Max(0, (int)cur);
                if (prev - now > 0) list.Add(Reduction(p, prev - now, me, players));
                prev = now;
            }
            if (capper != null && prev > cap)
            {
                int now = Math.Max(0, (int)cap);
                list.Add(Reduction(capper, prev - now, me, players));
                prev = now;
            }
            if (prev != shown) return null;   // not the game's number: credit nothing rather than something wrong
            if (!_reductionLogged && list.Count > 0)
            {
                _reductionLogged = true;
                Godot.GD.Print($"[STS2 Damage] forecast reductions: {string.Join(", ", list.Select(r => $"{r.Key} -{r.PerHit}"))} (shown {shown})");
            }
            return list;
        }
        catch { return null; }
    }

    private static ForecastReduction Reduction(PowerModel p, int perHit, Player me, IReadOnlyList<Player> players)
    {
        string type = p.GetType().Name;
        int slot = SlotOf(players, p.Applier?.Player);
        if (slot < 0) slot = SlotOf(players, me);
        string name = Title(p, type.Replace("Power", ""));
        var (key, label) = type switch
        {
            "GuardedPower" => ($"guarded:{slot}", "Tank: you take less from enemies"),
            "CoveredPower" => ($"covered:{slot}", "Intercept: your attacks go to them"),
            "IntangiblePower" => ("intangible", "Intangible"),
            _ => ($"power:{type}:{slot}", name),
        };
        return new ForecastReduction(key, label, perHit, slot, PowerArt(p));
    }

    // Block an ally put on the player this turn (Lift, Demonic Shield, any card of theirs that targets you): the
    // combat history's BlockGainedEntry for the player whose CardPlay is an ally's card, this turn. Grouped by giver
    // and card. Block from relics, powers or potions has no card and isn't credited (it stays "Your Block").
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<BlockSource> AllyGivenBlock(CombatState cs, IReadOnlyList<Player> players, Player me)
    {
        var list = new List<BlockSource>();
        try
        {
            var cm = CombatManager.Instance;
            object? history = (cm != null ? GetProp(cm, "History") : null) ?? GetProp(cs, "History");
            if (history == null || GetProp(history, "Entries") is not IEnumerable entries) return list;
            var sums = new Dictionary<(int Slot, string Type), (int Amount, object Card)>();
            foreach (var e in entries)
            {
                if (e == null || e.GetType().Name != "BlockGainedEntry") continue;
                var happened = e.GetType().GetMethod("HappenedThisTurn", BindingFlags.Public | BindingFlags.Instance);
                if (happened == null || happened.Invoke(e, new object[] { cs }) is not bool thisTurn || !thisTurn) continue;
                if (!ReferenceEquals(GetProp(e, "Receiver"), me.Creature)) continue;
                object? card = GetProp(e, "CardPlay") is { } play ? GetProp(play, "Card") : null;
                if (card == null || GetProp(card, "Owner") is not Player giver || ReferenceEquals(giver, me)) continue;
                int slot = SlotOf(players, giver);
                if (slot < 0) continue;
                int amount = GetInt(e, "Amount");
                var k = (slot, card.GetType().Name);
                int before = sums.TryGetValue(k, out var v) ? v.Amount : 0;
                sums[k] = (before + amount, card);
            }
            foreach (var ((slot, type), (amount, card)) in sums)
                if (amount > 0) list.Add(new BlockSource($"{type.ToLowerInvariant()}:{slot}", Title(card, type), amount, slot, CardArt(card), EndTurn: false));
        }
        catch { }
        return list;
    }
}
