using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using STS2_DamageCharts.Common;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Forecast;

// Reads live combat state into a plain ForecastInputs. Game access is mostly reflection-by-name so a game rename
// degrades to "unknown" (hidden flag) rather than crashing combat. A few reads call game members directly
// (ForecastAllies: AttackIntent.DamageCalc, Hook.ModifyDamage, PowerModel.Owner / Applier); those sit in
// [NoInlining] methods called inside a try, so a missing member (MissingMethodException when the method is
// compiled) is caught at the call site: the attack keeps the game's number and loses its credits. An enemy that
// can't be read at all marks the forecast hidden. Never throws.
internal static partial class ForecastReader
{
    // Opt-in (config "forecast_debug": true). Dumps real type/member names once per session so the
    // reflection candidate lists can be confirmed/corrected against the live game. No-op when false.
    public static bool Debug;
    private static bool _dumped;

    public static ForecastInputs Build(CombatState cs, IReadOnlyList<Player> players, int localSlot)
    {
        var items = new List<ForecastItem>();
        int hp = 0, maxHp = 0, hpLossReduction = 0, turnLimit = 0, turnSoFar = 0, endTurnHeal = 0, block = 0, ostyAbsorb = 0, ostyHp = 0, ostyMaxHp = 0, endTurnBlock = 0, buffer = 0, wuppyHp = 0;
        bool intangible = false, reductionFirst = true, ostyKnown = false;
        int intangibleStacks = 0;
        string? revive = null;
        bool hasHidden = false;
        var blockSources = new List<BlockSource>();
        Player? me0 = (localSlot >= 0 && localSlot < players.Count) ? players[localSlot] : null;

        try
        {
            Player? mePlayer = (localSlot >= 0 && localSlot < players.Count) ? players[localSlot] : null;
            Creature? me = mePlayer?.Creature;
            if (me != null)
            {
                hp = GetInt(me, "CurrentHp", "Hp", "Health");
                maxHp = GetInt(me, "MaxHp", "MaxHealth");
                block = GetInt(me, "Block", "CurrentBlock");
                ostyAbsorb = ReadOstyAbsorb(mePlayer!, out ostyHp, out ostyMaxHp, out ostyKnown);
                ReadWuppy(mePlayer!, out wuppyHp);
                endTurnBlock = ReadEndTurnBlock(cs, mePlayer!, me, block, localSlot, blockSources)
                               + AllyHibernateBlock(cs, players, mePlayer!, blockSources);
                blockSources.AddRange(SafeAllyGivenBlock(cs, players, mePlayer!));
                buffer = ReadPowerAmount(me, "BufferPower");
                intangibleStacks = ReadPowerAmount(me, "IntangiblePower");
                intangible = intangibleStacks > 0;
                hpLossReduction = ReadHpLossReduction(mePlayer!);
                ReadTurnHpLossLimit(mePlayer!, out turnLimit, out turnSoFar, out reductionFirst);
                endTurnHeal = ReadPowerAmount(me, "RegenPower");
                revive = ReadRevive(mePlayer!);
                if (Debug && !_dumped) { _dumped = true; DumpDiagnostics(cs, players, localSlot, me); }
                ReadDots(me, items, hp, maxHp);
                long ps = Perf.Start();
                ReadSelfDamageCards(cs, players, localSlot, items, hp, maxHp);
                Perf.Stop("fc.selfcards", ps);
            }
        }
        catch { }

        try
        {
            foreach (var enemy in cs.Enemies)
            {
                if (enemy == null) continue;
                // Every creature still in the enemy list is read (the game removes the dead ones, see
                // ShouldCreatureBeRemovedFromCombatAfterDeath); one kept at 0 HP only counts for a death blow.
                bool alive = true;
                try { alive = enemy.IsAlive; } catch { }
                if (alive && DiesToPoisonBeforeActing(enemy)) continue;
                try { if (!TryReadEnemy(enemy, alive, items, me0, players)) hasHidden = true; }
                catch { hasHidden = true; }   // one unreadable enemy doesn't drop the others
            }
        }
        catch { }

        return new ForecastInputs(hp, maxHp, block, ostyAbsorb, hasHidden, items, endTurnBlock, ostyHp, buffer, intangible,
            wuppyHp, hpLossReduction, turnLimit, turnSoFar, reductionFirst, endTurnHeal, revive,
            intangibleStacks, blockSources, ostyMaxHp, ostyKnown);
    }

    // How much less HP each hit costs the player: Tungsten Rod's HpLossReduction (1), unless melted. Also used for
    // the HP a Buffer save is credited with. 0 when absent or unreadable.
    internal static int ReadHpLossReduction(Player player)
    {
        int total = 0;
        try
        {
            if (GetProp(player, "Relics") is not IEnumerable relics) return 0;
            foreach (var rel in relics)
            {
                if (rel == null || rel.GetType().Name != "TungstenRod") continue;
                if (GetProp(rel, "IsMelted") is true) continue;
                int amount = 1;
                try
                {
                    object? dv = GetProp(rel, "DynamicVars");
                    var indexer = dv?.GetType().GetProperty("Item", new[] { typeof(string) });
                    object? v = indexer?.GetValue(dv, new object[] { "HpLossReduction" });
                    if (v != null) amount = GetNum(v, "BaseValue", "Value", "IntValue");
                }
                catch { }
                total += Math.Max(0, amount);
            }
        }
        catch { }
        return total;
    }

    // Beating Remnant (unless melted): its MaxHpLoss (20) and the HP lost this turn so far (its private
    // _damageReceivedThisTurn, the sum of each hit's UnblockedDamage, i.e. HP actually lost; reset when the player's
    // turn starts). reductionFirst: Tungsten Rod comes before it in the relic list (the game applies relics in order).
    private static void ReadTurnHpLossLimit(Player player, out int limit, out int soFar, out bool reductionFirst)
    {
        limit = 0; soFar = 0; reductionFirst = true;
        try
        {
            if (GetProp(player, "Relics") is not IEnumerable relics) return;
            int i = 0, rodAt = -1, remnantAt = -1;
            foreach (var rel in relics)
            {
                int at = i++;
                if (rel == null || GetProp(rel, "IsMelted") is true) continue;
                string tn = rel.GetType().Name;
                if (tn == "TungstenRod") { if (rodAt < 0) rodAt = at; continue; }
                if (tn != "BeatingRemnant" || remnantAt >= 0) continue;
                remnantAt = at;
                limit = 20;
                try
                {
                    object? dv = GetProp(rel, "DynamicVars");
                    var indexer = dv?.GetType().GetProperty("Item", new[] { typeof(string) });
                    object? v = indexer?.GetValue(dv, new object[] { "MaxHpLoss" });
                    if (v != null && GetNum(v, "BaseValue", "Value", "IntValue") is int m && m > 0) limit = m;
                }
                catch { }
                soFar = Math.Max(0, GetNum(rel, "_damageReceivedThisTurn"));
            }
            if (rodAt >= 0 && remnantAt >= 0) reductionFirst = rodAt < remnantAt;
        }
        catch { }
    }

    // What would stop the player dying: a Fairy in a Bottle potion (FairyInABottle.ShouldDie, asked first), else an
    // unused, unmelted Lizard Tail (LizardTail.ShouldDieLate, WasUsed false). Its in-game name, or null.
    private static string? ReadRevive(Player player)
    {
        try
        {
            if (GetProp(player, "Potions") is IEnumerable potions)
                foreach (var pot in potions)
                    if (pot != null && pot.GetType().Name == "FairyInABottle")
                        return NameOr(TextHelper.SafeGetText(() => GetProp(pot, "Title")), "Fairy in a Bottle");
        }
        catch { }
        try
        {
            if (GetProp(player, "Relics") is IEnumerable relics)
                foreach (var rel in relics)
                    if (rel != null && rel.GetType().Name == "LizardTail" && GetProp(rel, "IsMelted") is not true
                        && GetProp(rel, "WasUsed") is false)
                        return NameOr(TextHelper.SafeGetText(() => GetProp(rel, "Title")), "Lizard Tail");
        }
        catch { }
        return null;
    }

    private static string NameOr(string? name, string fallback) => string.IsNullOrWhiteSpace(name) ? fallback : name;

    // A power's stack count on the creature (0 if absent or unreadable). Also used by the Buffer save detection.
    internal static int ReadPowerAmount(Creature c, string powerType)
    {
        try
        {
            if (GetProp(c, "Powers") is IEnumerable powers)
                foreach (var p in powers)
                    if (p != null && p.GetType().Name == powerType) return Math.Max(0, GetInt(p, "Amount"));
        }
        catch { }
        return 0;
    }

    // Mirrors the game's own check (NHealthBar.IsPoisonLethal, which turns the enemy's HP bar green):
    // HasPower<PoisonPower> and PoisonPower.CalculateTotalDamageNextTurn() >= CurrentHp. Poison ticks at the
    // start of the enemy's turn (PoisonPower.AfterSideTurnStart), before it acts, so its intents never land.
    // Doom is not treated this way: its kill timing relative to the enemy's attack isn't verified.
    private static bool DiesToPoisonBeforeActing(Creature enemy)
    {
        try
        {
            if (GetProp(enemy, "Powers") is not IEnumerable powers) return false;
            foreach (var p in powers)
            {
                if (p == null || p.GetType().Name != "PoisonPower") continue;
                int dmg = Invoke(p, "CalculateTotalDamageNextTurn") is int i ? i : 0;
                return dmg > 0 && dmg >= enemy.CurrentHp;
            }
        }
        catch { }
        return false;
    }

    // Block the player gains at the end of their turn, before the enemy turn, assuming they end the turn
    // now. Sources found by a call-graph sweep of sts2.dll v0.107.1 (end-of-turn hooks that call
    // CreatureCmd.GainBlock) and read from their IL:
    //   PlatingPower   BeforeSideTurnEndEarly: GainBlock(Amount)
    //   Orichalcum / FakeOrichalcum: VeryEarly arms only if Block <= 0, then GainBlock(DynamicVars.Block)
    //   CloakClasp     BeforeSideTurnEnd: GainBlock(cards in hand * DynamicVars.Block.BaseValue)
    //   FrostOrb       BeforeTurnEndOrbTrigger: GainBlock(PassiveVal, Focus included) per passive trigger
    //   RippleBasin    BeforeSideTurnEnd (per its text): gain DynamicVars.Block if no Attack was played this
    //                 turn, checked in the combat history (CardPlayStartedEntry.HappenedThisTurn); unreadable = 0.
    //   FeelNoPainPower AfterCardExhausted: GainBlock(Amount, Unpowered) per card of yours exhausted. At end
    //                 of turn CombatManager.DoTurnEnd exhausts every Ethereal card in hand (Dazed, ...): plain
    //                 ones directly, ones with a turn-end-in-hand effect after it resolves
    //                 (ResolveTurnEndCardEffects), so each one is Amount Block.
    //                 Hook.ShouldEtherealTrigger has no overrides in v0.115.0, so it is taken as true.
    private static int ReadEndTurnBlock(CombatState cs, Player mePlayer, Creature me, int currentBlock, int slot = -1,
                                        List<BlockSource>? sources = null)
    {
        object? plating = null, fnp = null;
        int total = 0;
        int feelNoPain = 0;
        try
        {
            if (GetProp(me, "Powers") is IEnumerable powers)
                foreach (var p in powers)
                {
                    if (p == null) continue;
                    string pn = p.GetType().Name;
                    if (pn == "PlatingPower") { total += Math.Max(0, GetInt(p, "Amount")); plating = p; }
                    else if (pn == "FeelNoPainPower") { feelNoPain += Math.Max(0, GetInt(p, "Amount")); fnp = p; }
                }
        }
        catch { }
        if (plating != null && total > 0)
            sources?.Add(new BlockSource("plating", "Plating", total, slot, PowerArt(plating), EndTurn: true));
        if (feelNoPain > 0)
            try
            {
                int f = feelNoPain * EtherealExhaustsAtTurnEnd(cs, mePlayer);
                total += f;
                if (f > 0 && fnp != null) sources?.Add(new BlockSource("feelnopain", "Feel No Pain: Ethereal cards exhaust", f, slot, PowerArt(fnp), EndTurn: true));
            }
            catch { }
        try
        {
            if (GetProp(mePlayer, "Relics") is IEnumerable relics)
                foreach (var rel in relics)
                {
                    if (rel == null) continue;
                    string tn = rel.GetType().Name;
                    if (tn != "Orichalcum" && tn != "FakeOrichalcum" && tn != "CloakClasp" && tn != "RippleBasin") continue;
                    object? blockVar = GetProp(rel, "DynamicVars") is { } dv ? GetProp(dv, "Block") : null;
                    int amount = blockVar != null ? GetNum(blockVar, "BaseValue", "Value", "IntValue") : 0;
                    if (amount <= 0) continue;
                    int gained = 0;
                    if (tn == "CloakClasp")
                    {
                        int handCount = 0;
                        if (FindHand(mePlayer, cs) is { } hand && GetProp(hand, "Cards") is IEnumerable cards)
                            foreach (var _ in cards) handCount++;
                        gained = handCount * amount;
                    }
                    else if (tn == "RippleBasin")
                    {
                        // Only an affirmative "no Attack this turn" counts; if the history can't be read, add nothing.
                        if (PlayedAttackThisTurn(cs, mePlayer) == false) gained = amount;
                    }
                    else if (currentBlock <= 0) gained = amount;
                    total += gained;
                    if (gained > 0) sources?.Add(new BlockSource(tn.ToLowerInvariant(), Title(rel, tn), gained, slot, RelicArt(rel), EndTurn: true));
                }
        }
        catch { }
        try
        {
            int frost = FrostOrbBlock(cs, mePlayer);
            total += frost;
            if (frost > 0) sources?.Add(new BlockSource("frost", "Frost orbs", frost, slot,
                GameArt.OrbIconPath("FROST_ORB") is { } op ? "orb:" + op : null, EndTurn: true));
        }
        catch { }
        return total;
    }

    // Cards in hand that will exhaust through Ethereal when the turn ends (CombatManager.DoTurnEnd and
    // ResolveTurnEndCardEffects): every card with the Ethereal keyword. Unreadable keywords don't count.
    private static int EtherealExhaustsAtTurnEnd(CombatState cs, Player mePlayer)
    {
        if (FindHand(mePlayer, cs) is not { } hand || GetProp(hand, "Cards") is not IEnumerable cards) return 0;
        int n = 0;
        foreach (var card in cards)
        {
            if (card == null || GetProp(card, "Keywords") is not IEnumerable keywords) continue;
            foreach (var k in keywords)
                if (k?.ToString() == "Ethereal") { n++; break; }
        }
        return n;
    }

    // An ally's Hibernate (HibernatePower, removed at the start of their next turn) makes their Frost orbs'
    // end-of-turn Block go to ALL allies, so it lands on the local player too, before enemies act. The local
    // player's own Frost is already counted in ReadEndTurnBlock, Hibernate or not.
    private static bool _hibernateLogged;
    private static int AllyHibernateBlock(CombatState cs, IReadOnlyList<Player> players, Player mePlayer, List<BlockSource>? sources = null)
    {
        int total = 0;
        for (int slot = 0; slot < players.Count; slot++)
        {
            var ally = players[slot];
            try
            {
                if (ally == null || ReferenceEquals(ally, mePlayer) || ally.Creature is not { } c) continue;
                bool alive = true;
                try { alive = c.IsAlive; } catch { }
                if (!alive || !HasPower(c, "HibernatePower")) continue;
                int frost = FrostOrbBlock(cs, ally);
                total += frost;
                object? power = FindPower(c, "HibernatePower");
                if (frost > 0)
                    sources?.Add(new BlockSource($"hibernate:{slot}", "Hibernate: their Frost gives you Block", frost, slot,
                        power != null ? PowerArt(power) : null, EndTurn: true));
                if (!_hibernateLogged) { _hibernateLogged = true; Godot.GD.Print($"[STS2 Damage] forecast ally Hibernate: +{frost} Block from their Frost"); }
            }
            catch { }
        }
        return total;
    }

    // Frost orbs gain their passive value as Block at end of turn (BeforeTurnEndOrbTrigger). PassiveVal
    // already includes Focus; the number of passive triggers per orb comes from the game's own hook
    // (Hook.ModifyOrbPassiveTriggerCount, e.g. relics that trigger an orb again), defaulting to 1.
    private static int FrostOrbBlock(CombatState cs, Player mePlayer)
    {
        object? pcs = GetProp(mePlayer, "PlayerCombatState");
        object? queue = pcs != null ? GetProp(pcs, "OrbQueue") : null;
        if (queue == null || GetProp(queue, "Orbs") is not IEnumerable orbs) return 0;
        int total = 0;
        foreach (var orb in orbs)
        {
            if (orb == null || orb.GetType().Name != "FrostOrb") continue;
            int value = GetNum(orb, "PassiveVal");
            if (value <= 0) continue;
            total += value * OrbPassiveTriggers(cs, orb);
        }
        return total;
    }

    private static MethodInfo? _orbTriggerHook;
    private static bool _orbTriggerHookLooked;
    private static int OrbPassiveTriggers(CombatState cs, object orb)
    {
        try
        {
            if (!_orbTriggerHookLooked)
            {
                _orbTriggerHookLooked = true;
                _orbTriggerHook = typeof(CombatState).Assembly.GetType("MegaCrit.Sts2.Core.Hooks.Hook")
                    ?.GetMethod("ModifyOrbPassiveTriggerCount", BindingFlags.Public | BindingFlags.Static);
            }
            if (_orbTriggerHook == null) return 1;
            var args = new object?[] { cs, orb, 1, null };
            if (_orbTriggerHook.Invoke(null, args) is int n) return Math.Clamp(n, 0, 10);
        }
        catch { }
        return 1;
    }

    // Whether the local player has started an Attack card this turn, from the game's combat history
    // (CardPlayStartedEntry, HappenedThisTurn). null when the history can't be read.
    private static bool? PlayedAttackThisTurn(CombatState cs, Player mePlayer)
    {
        try
        {
            var cm = CombatManager.Instance;
            object? history = (cm != null ? GetProp(cm, "History") : null) ?? GetProp(cs, "History");
            if (history == null || GetProp(history, "Entries") is not IEnumerable entries) return null;
            foreach (var e in entries)
            {
                if (e == null || e.GetType().Name != "CardPlayStartedEntry") continue;
                var happened = e.GetType().GetMethod("HappenedThisTurn", BindingFlags.Public | BindingFlags.Instance);
                if (happened == null) return null;
                if (happened.Invoke(e, new object[] { cs }) is not bool thisTurn || !thisTurn) continue;
                object? card = GetProp(e, "CardPlay") is { } play ? GetProp(play, "Card") : null;
                if (card == null) continue;
                object? owner = GetProp(card, "Owner");
                if (owner != null && !ReferenceEquals(owner, mePlayer)) continue;
                if (string.Equals(GetProp(card, "Type")?.ToString(), "Attack", StringComparison.Ordinal)) return true;
            }
            return false;
        }
        catch { return null; }
    }

    // True while the local player is actively taking their turn (PlayerTurnPhase.Play) — i.e. planning,
    // when the forecast is meaningful. During the enemy turn it reads false, so the caller freezes the
    // last planning value instead of letting it climb as block/Osty are consumed by resolving hits.
    // True while someone on the player side is still planning: the side is Player and at least one
    // player is in their Play phase. In co-op that includes after the local player has ended their turn
    // while teammates still play, so a teammate's stun, kill or debuff still updates the forecast. It
    // freezes once everyone has ended, before end-of-turn hooks run (Plating turning into block would
    // otherwise be counted twice: as block and as upcoming end-of-turn block). Falls back to the local
    // player's Play phase if the combat's current side can't be read.
    public static bool IsPlanningPhase(CombatState cs, IReadOnlyList<Player> players, int localSlot)
    {
        try
        {
            object? side = GetProp(cs, "CurrentSide");
            if (side != null)
            {
                if (!string.Equals(side.ToString(), "Player", StringComparison.OrdinalIgnoreCase)) return false;
                foreach (var p in players) if (InPlayPhase(p)) return true;
                return false;
            }
        }
        catch { }
        return localSlot >= 0 && localSlot < players.Count && InPlayPhase(players[localSlot]);
    }

    internal static bool InPlayPhase(Player player)
    {
        try
        {
            object? pcs = GetProp(player, "PlayerCombatState");
            object? phase = pcs != null ? GetProp(pcs, "Phase") : null;
            return phase != null && string.Equals(phase.ToString(), "Play", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    // Osty (Necrobinder's summon) is a damage sink in front of the player: its block + HP absorb attacks
    // before overflow reaches the player. Only counts while Osty is alive. `hp` is the HP part, `maxHp` his max HP.
    // `known`: the player has an Osty, alive or dead (a summoned Osty, or Bound Phylactery, the relic that summons him),
    // so the panel keeps his row through the fight. Either starter relic counts (Bound Phylactery, Phylactery Unbound).
    private static int ReadOstyAbsorb(Player player, out int hp, out int maxHp, out bool known)
    {
        hp = 0; maxHp = 0; known = false;
        try
        {
            object? osty = GetProp(player, "Osty");
            known = osty != null || HasRelic(player, "BoundPhylactery") || HasRelic(player, "PhylacteryUnbound");
            if (osty != null) maxHp = Math.Max(0, GetInt(osty, "MaxHp", "MaxHealth"));
            object? aliveObj = GetProp(player, "IsOstyAlive");
            if (aliveObj is bool alive && !alive) return 0;
            if (osty == null) return 0;
            int ohp = GetInt(osty, "CurrentHp", "Hp", "Health");
            int oblock = GetInt(osty, "Block", "CurrentBlock");
            if (ohp <= 0) return 0;   // at 0 HP he's dead, whatever Block is left
            hp = Math.Max(0, ohp);
            return Math.Max(0, ohp) + Math.Max(0, oblock);
        }
        catch { return 0; }
    }

    private static bool HasRelic(Player player, string typeName)
    {
        try
        {
            if (GetProp(player, "Relics") is not IEnumerable relics) return false;
            foreach (var rel in relics) if (rel != null && rel.GetType().Name == typeName) return true;
        }
        catch { }
        return false;
    }

    // Wuppy (the Wuppy relic's pet) takes every attack aimed at its owner while it lives: its
    // WuppysLoyaltyPower retargets the hit before block (ModifyPreBlockDamageTarget). Found among the
    // player's pets by that power, so it's the redirect itself that is detected, not a name. 0 if none.
    private static bool _wuppyLogged;  // once per session, to confirm the pet is found in a live game
    private static void ReadWuppy(Player player, out int hp)
    {
        hp = 0;
        try
        {
            object? pcs = GetProp(player, "PlayerCombatState");
            if (pcs == null || GetProp(pcs, "Pets") is not IEnumerable pets) return;
            foreach (var pet in pets)
            {
                if (pet is not Creature c) continue;
                bool alive = true;
                try { alive = c.IsAlive; } catch { }
                if (!alive || !HasPower(c, "WuppysLoyaltyPower")) continue;
                hp = Math.Max(0, GetInt(c, "CurrentHp", "Hp", "Health"));
                if (!_wuppyLogged) { _wuppyLogged = true; Godot.GD.Print($"[STS2 Damage] forecast Wuppy found: hp {hp}"); }
                return;
            }
        }
        catch { hp = 0; }
    }

    private static object? FindPower(Creature c, string powerType)
    {
        try
        {
            if (GetProp(c, "Powers") is IEnumerable powers)
                foreach (var p in powers)
                    if (p != null && p.GetType().Name == powerType) return p;
        }
        catch { }
        return null;
    }

    private static bool HasPower(Creature c, string powerType)
    {
        try
        {
            if (GetProp(c, "Powers") is IEnumerable powers)
                foreach (var p in powers)
                    if (p != null && p.GetType().Name == powerType) return true;
        }
        catch { }
        return false;
    }

    // Returns true if this enemy's intent was concretely readable (attack or a known non-attack move);
    // false when the intent is hidden/unreadable, so the caller raises the hidden flag. IntentRules decides
    // what each intent contributes (attacks, death blows like the Waterfall Giant's Explode, hidden ones).
    private static bool TryReadEnemy(Creature enemy, bool alive, List<ForecastItem> items, Player? me = null,
                                     IReadOnlyList<Player>? players = null)
    {
        var intents = ResolveIntents(enemy);
        if (intents.Count == 0) return !alive;

        string name = SafeName(enemy);
        string? source = null;
        try { if (GetProp(enemy, "CombatId") is { } id) source = "c" + id; } catch { }
        bool readable = true;
        foreach (var intent in intents)
        {
            var threat = IntentRules.Classify(TypeChain(intent.GetType()), GetProp(intent, "IntentType")?.ToString());
            if (threat == IntentThreat.None) continue;   // buff/defend/etc: no HP threat
            int perHit = threat is IntentThreat.Attack or IntentThreat.DeathBlow ? ResolveIntentDamage(intent, enemy, me) : 0;
            // What powers on you already took off each hit (an ally's Tank or Intercept, Intangible): read before
            // deciding, since Intercept shows the attack as 0 and it must still be listed and credited.
            var reductions = me != null && players != null && alive && (threat is IntentThreat.Attack or IntentThreat.DeathBlow)
                ? SafeReductions(intent, enemy, me, players, perHit) : null;
            int prevented = 0;
            if (reductions != null) foreach (var r in reductions) prevented += r.PerHit;
            var outcome = IntentRules.Resolve(threat, alive, perHit, prevented);
            if (Debug && threat == IntentThreat.DeathBlow) LogDeathBlow(enemy, intent, perHit);
            if (outcome == IntentRules.Outcome.Hidden) { readable = false; continue; }
            if (outcome != IntentRules.Outcome.Add) continue;

            int hits = IntentHits(intent);
            items.Add(new ForecastItem(name, ForecastKind.Attack, hits, perHit, blockable: true, conditional: false,
                reductions: reductions, source: source));
        }
        return readable;
    }

    private static int IntentHits(object intent)
    {
        int hits = GetInt(intent, "Repeats", "Hits", "Times", "Count", "AttackCount");
        return hits <= 0 ? 1 : hits;
    }

    // The enemy's telegraphed move for the live state, read the way the forecast reads it. A move can hold several
    // intents (an attack and a debuff): the most informative one is shown (LiveIntentKind.Rank). Null when the enemy
    // shows none. An attack's damage is per hit, as the game shows it. Never throws.
    internal static Live.LiveIntent? ReadLiveIntent(Creature enemy)
    {
        try
        {
            bool alive = true;
            try { alive = enemy.IsAlive; } catch { }
            Live.LiveIntent? best = null;
            foreach (var intent in ResolveIntents(enemy))
            {
                var chain = TypeChain(intent.GetType());
                string? intentType = GetProp(intent, "IntentType")?.ToString();
                var threat = IntentRules.Classify(chain, intentType);
                if (!alive && threat != IntentThreat.DeathBlow) continue;   // a dead enemy's leftovers are not moves
                string kind = Live.LiveIntentKind.Of(threat, chain.Length > 0 ? chain[0] : null, intentType);
                int damage = 0, hits = 0;
                if (kind == "attack")
                {
                    damage = ResolveIntentDamage(intent, enemy, null);
                    hits = IntentHits(intent);
                }
                if (best == null || Live.LiveIntentKind.Rank(kind) < Live.LiveIntentKind.Rank(best.Kind))
                    best = new Live.LiveIntent(kind, damage, hits);
            }
            return best;
        }
        catch { return null; }
    }

    // HP, max HP and block as the forecast reads them (by name, so a rename reads 0 instead of throwing).
    internal static (int Hp, int MaxHp, int Block) ReadVitals(Creature c) => (
        GetInt(c, "CurrentHp", "Hp", "Health"),
        GetInt(c, "MaxHp", "MaxHealth"),
        GetInt(c, "Block", "CurrentBlock"));

    // An intent's type name and its base types' names, most derived first (cached per type).
    private static readonly Dictionary<Type, string[]> _typeChains = new();
    private static string[] TypeChain(Type t)
    {
        if (_typeChains.TryGetValue(t, out var chain)) return chain;
        var names = new List<string>();
        for (var x = t; x != null && x != typeof(object); x = x.BaseType) names.Add(x.Name);
        return _typeChains[t] = names.ToArray();
    }

    // forecast_debug: what a death-blow intent looks like, once per enemy type/intent type/amount.
    private static readonly HashSet<string> _deathBlowLogged = new();
    private static void LogDeathBlow(Creature enemy, object intent, int perHit)
    {
        try
        {
            string key = $"{enemy.Monster?.GetType().Name}/{intent.GetType().Name}/{perHit}";
            if (!_deathBlowLogged.Add(key)) return;
            Godot.GD.Print($"[STS2 Damage] DIAG death blow {key} alive={enemy.IsAlive} hp={enemy.CurrentHp} chain={string.Join(">", TypeChain(intent.GetType()))}");
            DumpObj("death blow intent", intent);
        }
        catch { }
    }

    private static readonly System.Text.RegularExpressions.Regex NumRx = new(@"-?\d+");

    // The card's description with {Damage}-style templates resolved to real numbers. GetDescriptionForPile
    // needs the pile context to fill them in; the plain Description property does not.
    private static string? ResolveCardText(object card)
    {
        try
        {
            var type = card.GetType();
            if (!_describeMethod.TryGetValue(type, out var m))
            {
                foreach (var cand in type.GetMethods(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (cand.Name != "GetDescriptionForPile") continue;
                    var cps = cand.GetParameters();
                    if (cps.Length >= 1 && cps[0].ParameterType.IsEnum) { m = cand; break; }
                }
                _describeMethod[type] = m;
            }
            if (m == null) return null;

            var ps = m.GetParameters();
            var args = new object?[ps.Length];
            args[0] = Enum.Parse(ps[0].ParameterType, "Hand");   // PileType.Hand
            for (int i = 1; i < ps.Length; i++)
                args[i] = ps[i].HasDefaultValue ? ps[i].DefaultValue
                        : (ps[i].ParameterType.IsValueType ? Activator.CreateInstance(ps[i].ParameterType) : null);

            object? res = m.Invoke(card, args);
            string? s = res as string ?? (res != null ? TextHelper.SafeGetText(() => res) : null);
            return s != null ? TextHelper.StripRichTextTags(s) : null;
        }
        catch { return null; }
    }

    // The number the player sees, per hit: the base run through Hook.ModifyDamage against the local player
    // (attacker Strength and Weak, our Vulnerable, ...), as AttackIntent.GetSingleDamage does. Worked out here
    // (OwnIntentDamage) rather than by calling GetSingleDamage, which other mods patch: Co-op Spectate makes it
    // answer for the player being watched. GetSingleDamage / the intent label are the fallback. DamageCalc alone is
    // the raw base. A modified 0 is a real answer (e.g. Piercing Wail's -6 Strength on a 5-damage attack) and must
    // not fall through to the raw base, which over-reports.
    private static int ResolveIntentDamage(object intent, Creature enemy, Player? me)
    {
        int? own = SafeOwnIntentDamage(intent, enemy, me);
        if (own is int o) return o;
        try
        {
            object? cs = GetProp(enemy, "CombatState");
            object? targets = cs != null ? GetProp(cs, "PlayerCreatures") : null;
            if (targets != null)
            {
                var single = FindMethod(intent, "GetSingleDamage", 2);
                if (single != null && single.Invoke(intent, new object[] { targets, enemy }) is int dmg) return Math.Max(0, dmg);

                var m = FindMethod(intent, "GetIntentLabel", 2);
                object? loc = m?.Invoke(intent, new object[] { targets, enemy });
                string? text = loc != null ? TextHelper.SafeGetText(() => loc) : null;
                if (!string.IsNullOrEmpty(text))
                {
                    var mm = NumRx.Match(text);
                    if (mm.Success && int.TryParse(mm.Value, out int n)) return Math.Max(0, n);
                }
            }
        }
        catch { }

        int d = GetInt(intent, "Damage", "BaseDamage", "Amount");
        if (d > 0) return d;

        object? calc = GetProp(intent, "DamageCalc");
        if (calc is Delegate del)
        {
            object? res = null;
            try { res = del.DynamicInvoke(); } catch { }
            if (res is int ri) return ri;
            if (res is decimal de) return (int)Math.Round(de, MidpointRounding.AwayFromZero);
            if (res is double db) return (int)Math.Round(db, MidpointRounding.AwayFromZero);
            if (res is float fl) return (int)Math.Round(fl, MidpointRounding.AwayFromZero);
            if (res != null)
            {
                int rd = GetInt(res, "Damage", "Total", "TotalDamage", "FinalDamage", "Amount", "Value", "BaseDamage");
                if (rd > 0) return rd;
                if (int.TryParse(res.ToString(), out int p)) return p;
            }
        }
        return 0;
    }

    private static List<object> ResolveIntents(Creature enemy)
    {
        var list = new List<object>();
        // The enemy's telegraphed move lives on the MonsterModel: enemy.Monster.NextMove is a MoveState.
        // Intents hang off the MoveState, or off the actual Move it wraps.
        object? monster = GetProp(enemy, "Monster");
        object? moveState = monster != null ? GetProp(monster, "NextMove") : null;
        if (moveState == null) return list;

        CollectIntents(moveState, list);
        if (list.Count == 0)
        {
            object? inner = GetProp(moveState, "Move");
            if (inner != null) CollectIntents(inner, list);
        }
        return list;
    }

    private static void CollectIntents(object holder, List<object> list)
    {
        object? intents = GetProp(holder, "Intents") ?? Invoke(holder, "GetIntents");
        if (intents is IEnumerable en)
            foreach (var i in en) if (i != null) list.Add(i);
    }

    private static object? Invoke(object obj, string method)
    {
        try
        {
            var m = obj.GetType().GetMethod(method, BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            return m?.Invoke(obj, null);
        }
        catch { return null; }
    }

    // Card kind -> whether its text can cost the player HP. Card kinds are fixed for the game's lifetime.
    private static readonly Dictionary<Type, bool> _selfHarmByType = new();
    // Card kind -> its GetDescriptionForPile(PileType, ...) overload (null: none).
    private static readonly Dictionary<Type, MethodInfo?> _describeMethod = new();

    private static MethodInfo? FindMethod(object obj, string name, int paramCount)
    {
        try
        {
            foreach (var m in obj.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance))
                if (m.Name == name && m.GetParameters().Length == paramCount) return m;
        }
        catch { }
        return null;
    }

    private static string SafeName(Creature enemy)
    {
        try { return TextHelper.SafeGetText(() => enemy.Monster!.Title) ?? "Enemy"; }
        catch { return "Enemy"; }
    }

    private static bool Contains(string s, string sub) =>
        s.IndexOf(sub, StringComparison.OrdinalIgnoreCase) >= 0;

    // A power's or card's text values (DynamicVars) as (shown, base) pairs, for SelfHarmText.BaseAmount. The set is
    // enumerable as DynamicVars or as name/var pairs, depending on the game version; empty if it can't be read.

    private static List<(decimal Shown, decimal Base)> VarValues(object model)
    {
        var list = new List<(decimal, decimal)>();
        try
        {
            if (GetProp(model, "DynamicVars") is not IEnumerable vars) return list;
            foreach (var item in vars)
            {
                object? v = item == null ? null : GetProp(item, "BaseValue") != null ? item : GetProp(item, "Value");
                if (v == null) continue;
                // An enchanted card's value is its base plus the enchantment; otherwise the plain base.
                if ((GetProp(v, "EnchantedValue") ?? GetProp(v, "BaseValue")) is not decimal b) continue;
                object? shown = GetProp(v, "ShownValue") ?? GetProp(v, "PreviewValue");
                decimal s = shown switch { decimal d => d, int i => i, _ => b };
                list.Add((s, b));
            }
        }
        catch { }
        return list;
    }

    private static object? GetProp(object obj, string name)
    {
        try
        {
            var p = obj.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (p != null) return p.GetValue(obj);
            var f = obj.GetType().GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            return f?.GetValue(obj);
        }
        catch { return null; }
    }

    private static int GetInt(object obj, params string[] names)
    {
        foreach (var n in names)
        {
            var v = GetProp(obj, n);
            if (v is int i) return i;
            if (v != null && int.TryParse(v.ToString(), out int p)) return p;
        }
        return 0;
    }

    // Like GetInt but rounds decimal/double values (some game numbers are Decimal, e.g. CalculatedDamage).
    private static int GetNum(object obj, params string[] names)
    {
        foreach (var n in names)
        {
            var v = GetProp(obj, n);
            switch (v)
            {
                case null: continue;
                case int i: return i;
                case decimal de: return (int)Math.Round(de, MidpointRounding.AwayFromZero);
                case double db: return (int)Math.Round(db, MidpointRounding.AwayFromZero);
                case float fl: return (int)Math.Round(fl, MidpointRounding.AwayFromZero);
                default:
                    if (double.TryParse(v.ToString(), out double d) && d != 0) return (int)Math.Round(d, MidpointRounding.AwayFromZero);
                    break;
            }
        }
        return 0;
    }

    // Whether a keyword DoT's damage is absorbed by block (ConstrictPower, MagicBombPower: ValueProp.Unpowered).
    // Player powers that cost the player HP on their own this turn (or at the start of the next, before they act).
    // Known ones come from SelfDamagePowers, which mirrors the game's code: amount from the power's stacks or damage
    // value, block from the damage's ValueProp. Any other power whose text says it costs HP at the end of the turn
    // is still counted by its text, and logged once so it can be added to the table.
    private static void ReadDots(Creature me, List<ForecastItem> items, int hp, int maxHp)
    {
        try
        {
            if (GetProp(me, "Powers") is not IEnumerable powers) return;
            foreach (var p in powers)
            {
                if (p == null) continue;
                string tn = p.GetType().Name;
                string label = TextHelper.SafeGetText(() => GetProp(p, "Title")) ?? Prettify(tn);
                int stacks = GetInt(p, "Amount", "Stacks", "Count", "Value");
                if (SelfDamagePowers.TryGet(tn, out var known))
                {
                    decimal? varBase = known.Amount == PowerAmount.DamageVar ? VarBase(p, known.VarName) : null;
                    int dmg = SelfDamagePowers.DamageOf(known, stacks, varBase);
                    // A damage value that can't be read (renamed in a game update?) would silently drop the power.
                    if (known.Amount == PowerAmount.DamageVar && varBase == null && _unknownPowerLogged.Add(tn))
                        Godot.GD.Print($"[STS2 Damage] forecast: {tn} has no readable \"{known.VarName}\" value; not counted");
                    if (dmg > 0)
                        items.Add(new ForecastItem(label, ForecastKind.Dot, 1, dmg, blockable: known.Blockable,
                            conditional: false, nextTurnStart: known.Tick == PowerTick.NextTurnStart));
                    continue;
                }

                // Not in the table: a power whose text tells the player to take damage / lose HP at the end of the turn.
                string desc = TextHelper.SafeGetText(() => GetProp(p, "Description")) ?? "";
                if (!SelfHarmText.TryMatch(desc, out int textAmount, out bool blockable, out bool losesMaxHp)
                    || !Contains(desc, "end of your turn")) continue;
                int amount = textAmount > 0 ? SelfHarmText.BaseAmount(textAmount, VarValues(p)) : stacks;
                // A power that costs Max HP at end of turn costs HP only above the new maximum, as cards do.
                if (losesMaxHp) amount = SelfHarmText.MaxHpCost(hp, maxHp, textAmount);
                if (_unknownPowerLogged.Add(tn))
                    Godot.GD.Print($"[STS2 Damage] forecast: {tn} is not in SelfDamagePowers; read from its text: amount {stacks}, text {textAmount} -> {amount}");
                if (amount <= 0) continue;
                items.Add(new ForecastItem(label, ForecastKind.Dot, 1, amount, blockable: blockable, conditional: false));
            }
        }
        catch { }
    }

    private static readonly HashSet<string> _unknownPowerLogged = new();

    // A named dynamic value's BaseValue (DynamicVarSet's string indexer). Null when absent or unreadable.
    private static decimal? VarBase(object model, string name)
    {
        try
        {
            object? dv = GetProp(model, "DynamicVars");
            var indexer = dv?.GetType().GetProperty("Item", new[] { typeof(string) });
            object? v = indexer?.GetValue(dv, new object[] { name });
            return v != null && GetProp(v, "BaseValue") is decimal b ? b : null;
        }
        catch { return null; }
    }

    // Cards in hand that cost the player HP. Two flavors:
    //   • Infection-style cards that bite at end of turn while held → GUARANTEED loss (counts toward min).
    //   • Cards that only cost HP when played → CONDITIONAL (widens the max only).
    // Amount comes from the self clause of the resolved description, falling back to the card's fields.
    private static void ReadSelfDamageCards(CombatState cs, IReadOnlyList<Player> players, int localSlot, List<ForecastItem> items, int hp, int maxHp)
    {
        try
        {
            if (localSlot < 0 || localSlot >= players.Count) return;
            object? hand = FindHand(players[localSlot], cs);
            if (hand == null) return;
            object? cardsObj = GetProp(hand, "Cards") ?? hand; // hand is a CardPile; its list is under .Cards
            if (cardsObj is not IEnumerable cards) return;
            if (Debug) { long pd = Perf.Start(); DebugHand(cards); Perf.Stop("fc.debughand", pd); }
            int handSize = 0;
            foreach (var c in cards) if (c != null) handSize++;
            foreach (var card in cards)
            {
                if (card == null) continue;
                var type = card.GetType();
                string tn = type.Name;
                // Whether a card can cost HP is fixed by its kind, so building its text (expensive: the game
                // formats it and runs every damage modifier) is only needed for the few that can (issue #31).
                if (_selfHarmByType.TryGetValue(type, out bool harms) && !harms) continue;
                // GetDescriptionForPile(Hand) resolves the {Damage} template to the real number; the raw
                // Description LocString leaves it as "{Damage:diff()}".
                string desc = ResolveCardText(card)
                    ?? TextHelper.SafeGetText(() => GetProp(card, "Description") ?? GetProp(card, "Text")) ?? "";

                // Self-harm cards tell the player to "take N damage" / "lose N HP" (SelfHarmText: only when the
                // player is the subject, not "they take 9 damage"). The subject is fixed by the card's kind; only
                // the number varies (upgrades, modifiers), so the per-type verdict stays valid.
                bool selfHarm = SelfHarmText.TryMatch(desc, out int amount, out bool blockable, out bool losesMaxHp);
                if (desc.Length > 0) _selfHarmByType[type] = selfHarm;   // an unresolved text isn't a verdict
                if (!selfHarm) continue;

                // Amount: the number in the self clause of the resolved text, at its base value (the text's preview
                // can include the player's Weak); fall back to fields.
                if (amount > 0) amount = SelfHarmText.BaseAmount(amount, VarValues(card));
                // Regret: "lose 1 HP for each card in your Hand" costs 1 per card held at end of turn (itself
                // included). The forecast uses the hand as it is now, so it drops as cards are played.
                if (SelfHarmText.PerCardInHand(desc)) amount = SelfHarmText.PerCardAmount(amount, handSize);
                else if (amount <= 0 && !losesMaxHp) amount = GetNum(card, "CalculatedDamage", "HpLoss", "Damage", "BaseDamage");
                // "Lose 2 Max HP." (Brightest Flame) costs HP only when HP is within that much of the maximum.
                if (losesMaxHp) amount = SelfHarmText.MaxHpCost(hp, maxHp, amount);
                if (amount <= 0) continue;

                string label = TextHelper.SafeGetText(() => GetProp(card, "Title")) ?? tn;
                // "if this is in your hand" / end-of-turn bite = guaranteed loss; otherwise conditional on play.
                bool held = Contains(desc, "in your hand") || Contains(desc, "end of your turn") || Contains(tn, "Infection");
                if (held)
                    items.Add(new ForecastItem(label, ForecastKind.Dot, 1, amount, blockable, conditional: false));
                else
                    items.Add(new ForecastItem(label, ForecastKind.SelfCard, 1, amount, blockable, conditional: true));
            }
        }
        catch { }
    }

    private static string _lastHandDbg = "";
    private static void DebugHand(IEnumerable cards)
    {
        try
        {
            var sb = new System.Text.StringBuilder();
            foreach (var c in cards)
            {
                if (c == null) continue;
                string tn = c.GetType().Name;
                int hp = GetInt(c, "HpLoss");
                int calc = GetNum(c, "CalculatedDamage");
                int dmg = GetInt(c, "Damage", "BaseDamage");
                string? desc = ResolveCardText(c) ?? TextHelper.SafeGetText(() => GetProp(c, "Description"));
                sb.Append($"[{tn} HpLoss={hp} Calc={calc} Damage={dmg} desc=\"{(desc ?? "").Replace("\n", " ")}\"] ");
            }
            string s = sb.ToString();
            if (s != _lastHandDbg) { _lastHandDbg = s; Godot.GD.Print($"[STS2 Damage] DIAG hand: {s}"); }
        }
        catch { }
    }

    // The player's hand lives on the combat state, not the Player model. Try the player's combat-state
    // object, the player itself, then the global CombatState — under either common name.
    private static object? FindHand(object player, CombatState cs)
    {
        object? pcs = GetProp(player, "PlayerCombatState") ?? GetProp(player, "CombatState");
        return (pcs != null ? (GetProp(pcs, "Hand") ?? GetProp(pcs, "CardsInHand")) : null)
            ?? GetProp(player, "Hand") ?? GetProp(player, "CardsInHand")
            ?? GetProp(cs, "CardsInHand") ?? GetProp(cs, "Hand");
    }

    private static string? GetString(object obj, params string[] names)
    {
        foreach (var n in names) { var v = GetProp(obj, n); if (v is string s && s.Length > 0) return s; }
        return null;
    }

    private static string Prettify(string typeName)
    {
        string n = typeName;
        foreach (var suffix in new[] { "PowerModel", "Power", "Model" })
            if (n.EndsWith(suffix)) { n = n[..^suffix.Length]; break; }
        return n.Length > 0 ? n : typeName;
    }

    private static void DumpDiagnostics(CombatState cs, IReadOnlyList<Player> players, int localSlot, Creature me)
    {
        try
        {
            DumpObj("player creature", me);
            object? mePowers = GetProp(me, "Powers");
            DumpObj("player.Powers", mePowers);
            if (mePowers is IEnumerable powers)
                foreach (var p in powers) { if (p != null) { DumpObj("power", p); break; } }

            foreach (var enemy in cs.Enemies)
            {
                if (enemy == null) continue;
                try { if (!enemy.IsAlive) continue; } catch { }
                DumpObj($"enemy '{SafeName(enemy)}'", enemy);
                object? monster = GetProp(enemy, "Monster");
                object? moveState = monster != null ? GetProp(monster, "NextMove") : null;
                DumpObj("Monster.NextMove (MoveState)", moveState);
                object? innerMove = moveState != null ? GetProp(moveState, "Move") : null;
                DumpObj("MoveState.Move", innerMove);
                object? intents = moveState != null ? (GetProp(moveState, "Intents") ?? Invoke(moveState, "GetIntents")) : null;
                if (intents == null && innerMove != null) intents = GetProp(innerMove, "Intents") ?? Invoke(innerMove, "GetIntents");
                DumpObj("intents", intents);
                if (intents is IEnumerable ien)
                    foreach (var it in ien)
                    {
                        if (it == null) continue;
                        DumpObj("intent", it);
                        if (GetProp(it, "DamageCalc") is Delegate del)
                        {
                            object? res = null; try { res = del.DynamicInvoke(); } catch (Exception e) { Godot.GD.Print($"[STS2 Damage] DIAG DamageCalc threw: {e.Message}"); }
                            if (res is int ri) Godot.GD.Print($"[STS2 Damage] DIAG DamageCalc()=int {ri}");
                            else DumpObj("DamageCalc()", res);
                        }
                    }
                break; // first alive enemy is enough to learn the shape
            }

            if (localSlot >= 0 && localSlot < players.Count)
            {
                object? pl = players[localSlot];
                DumpObj("player object", pl);
                object? pcs = GetProp(pl!, "PlayerCombatState") ?? GetProp(pl!, "CombatState");
                DumpObj("player.PlayerCombatState", pcs);
                Godot.GD.Print($"[STS2 Damage] DIAG IsOstyAlive={GetProp(pl!, "IsOstyAlive")}");
                DumpObj("player.Osty", GetProp(pl!, "Osty"));
                object? hand = FindHand(pl!, cs);
                DumpObj("resolved hand", hand);
                object? cardsObj = hand != null ? (GetProp(hand, "Cards") ?? hand) : null;
                if (cardsObj is IEnumerable cards)
                    foreach (var c in cards) { if (c != null) { DumpObj("hand card", c); break; } }
            }
        }
        catch (Exception ex) { Godot.GD.PrintErr($"[STS2 Damage] DIAG failed: {ex.Message}"); }
    }

    // Generic one-line dump of an object's public instance members (name=value; enumerables as [N items]).
    private static void DumpObj(string label, object? o)
    {
        if (o == null) { Godot.GD.Print($"[STS2 Damage] DIAG {label}=null"); return; }
        var sb = new System.Text.StringBuilder();
        try
        {
            foreach (var p in o.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (p.GetIndexParameters().Length > 0) continue;
                object? v = null;
                try { v = p.GetValue(o); } catch { }
                string vs;
                if (v is null) vs = "null";
                else if (v is string s) vs = '"' + (s.Length > 16 ? s[..16] + "…" : s) + '"';
                else if (v is int || v is bool || v is float || v is double || v.GetType().IsEnum) vs = v.ToString() ?? "?";
                else if (v is IEnumerable en) { int c = 0; try { foreach (var _ in en) c++; } catch { } vs = $"[{c} items]"; }
                else vs = "{" + v.GetType().Name + "}";
                sb.Append(p.Name).Append('=').Append(vs).Append("  ");
            }
        }
        catch { }
        Godot.GD.Print($"[STS2 Damage] DIAG {label} ({o.GetType().Name}): {sb}");
    }
}
