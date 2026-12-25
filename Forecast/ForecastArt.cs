using System;
using System.Collections;
using System.Collections.Generic;
using Godot;
using HarmonyLib;
using STS2_DamageCharts.Common;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Forecast;

// Leading icons for ledger rows, all from the game's own art (null when native_visuals is off or nothing
// matches, and the row simply has no icon):
//   Attack   -> intent_attack_N, N from the game's AttackIntent thresholds on the row's TOTAL damage.
//   DoT      -> the power's icon (PowerModel.PackedIconPath); held cards like Infection fall back to cards.
//   SelfCard -> the card's portrait (GameAssets.CardPortraitPath: final art, else beta art).
// ForecastItem only carries the localized title, so titles are matched against the canonical models in
// ModelDb.AllPowers / ModelDb.AllCards (reflection by name), built once and cached per label.
internal static class ForecastIcons
{
    private const ulong RetryMs = 5000;
    private const int MaxBuildTries = 12;   // ~1 min of retries; a ModelDb that never answers stops costing scans
    private const int MaxCachedLabels = 256;
    private static Dictionary<string, object>? _powers, _cards;
    private static ulong _lastBuildTry;
    private static bool _buildTried;
    private static int _buildTries;
    private static readonly LiveCache<Texture2D> _byLabel = new(GodotObject.IsInstanceValid, MaxCachedLabels);

    // A ledger row's art, and whether it's a card portrait (drawn cropped to cover its slot).
    public static Texture2D? For(LedgerArt art, string label, out bool cover)
    {
        cover = false;
        if (!GameAssets.Enabled) return null;
        try
        {
            string? id = art.Id;
            if (id != null && id.StartsWith("res://", StringComparison.Ordinal))
            {
                cover = GameArt.IsCardPortrait(id);
                return GameAssets.Texture(id);
            }
            switch (art.Kind)
            {
                case LedgerArtKind.Attack: return GameAssets.IntentAttackIcon(art.Amount);
                case LedgerArtKind.Hidden: return GameAssets.Texture(UnknownIntentTex);
                case LedgerArtKind.Block: return GameAssets.Texture(BlockTex);
                case LedgerArtKind.Relic: return id != null ? GameAssets.RelicIcon(Snake(id)) : null;
                case LedgerArtKind.Card:
                {
                    var t = ByLabel("card:", id ?? label, powerFirst: false);
                    cover = t != null;
                    return t;
                }
                default:
                    return (id != null ? GameAssets.PowerIcon(Snake(id)) : null) ?? ByLabel("dot:", id ?? label, powerFirst: true);
            }
        }
        catch { return null; }
    }

    public const string UnknownIntentTex = "res://images/packed/intents/intent_unknown.png";
    public const string BlockTex = "res://images/packed/intents/defend/intent_defend_00.png";

    // "TungstenRod" -> "tungsten_rod", the entry form GameAssets looks models up by.
    private static string Snake(string id)
    {
        var sb = new System.Text.StringBuilder(id.Length + 4);
        for (int i = 0; i < id.Length; i++)
        {
            char c = id[i];
            if (char.IsUpper(c) && i > 0 && id[i - 1] != '_') sb.Append('_');
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    public static Texture2D? For(ForecastItem it)
    {
        if (!GameAssets.Enabled) return null;
        try
        {
            switch (it.Kind)
            {
                case ForecastKind.Attack: return GameAssets.IntentAttackIcon(it.Total);
                case ForecastKind.Hidden: return GameAssets.Texture(UnknownIntentTex);
                case ForecastKind.SelfCard: return ByLabel("card:", it.Label, powerFirst: false);
                default: return ByLabel("dot:", it.Label, powerFirst: true);
            }
        }
        catch { return null; }
    }

    private static Texture2D? ByLabel(string prefix, string label, bool powerFirst)
    {
        if (!EnsureMaps()) return null; // ModelDb not ready yet: don't cache the miss
        string n = Norm(label);
        return _byLabel.Get(prefix + n, _ => powerFirst ? PowerTex(n) ?? CardTex(n) : CardTex(n));
    }

    private static Texture2D? PowerTex(string n)
    {
        if (_powers != null && _powers.TryGetValue(n, out var model)) { var t = GameAssets.PowerIcon(model); if (t != null) return t; }
        // English-title guess at the entry ("Poison" -> poison_power), for a model the title map missed.
        return GameAssets.PowerIcon(n.Replace(' ', '_') + "_power");
    }

    private static Texture2D? CardTex(string n)
    {
        if (_cards == null || !_cards.TryGetValue(n, out var card)) return null;
        return GameAssets.CardPortraitPath(card) is { } p ? GameAssets.Texture(p) : null;
    }

    // Title -> canonical model maps from MegaCrit.Sts2.Core.Models.ModelDb's static AllPowers / AllCards.
    private static bool EnsureMaps()
    {
        if (_powers != null && _cards != null) return true;
        ulong now = Time.GetTicksMsec();
        if (_buildTried && now - _lastBuildTry < RetryMs) return false;
        if (_buildTries >= MaxBuildTries) return false;
        _buildTried = true; _lastBuildTry = now; _buildTries++;
        try
        {
            var db = AccessTools.TypeByName("MegaCrit.Sts2.Core.Models.ModelDb");
            if (db == null) return false;
            var powers = TitleMap(db, "AllPowers");
            var cards = TitleMap(db, "AllCards");
            if (powers.Count == 0 && cards.Count == 0) return false;
            _powers = powers; _cards = cards;
            return true;
        }
        catch { return false; }
    }

    private static Dictionary<string, object> TitleMap(Type db, string listProp)
    {
        var map = new Dictionary<string, object>();
        try
        {
            if (AccessTools.Property(db, listProp)?.GetValue(null) is not IEnumerable all) return map;
            foreach (var m in all)
            {
                if (m == null) continue;
                // PowerModel.Title is a LocString, CardModel.Title a string; SafeGetText takes both.
                string? t = TextHelper.SafeGetText(() => m.GetType().GetProperty("Title")?.GetValue(m));
                if (!string.IsNullOrEmpty(t)) map.TryAdd(Norm(t), m);
            }
        }
        catch { }
        return map;
    }

    // Case/space-insensitive, and drops an upgrade suffix ("Bloodletting+" / "Searing Blow+3").
    private static string Norm(string s)
    {
        s = (s ?? "").Trim();
        int plus = s.LastIndexOf('+');
        if (plus > 0)
        {
            bool digits = true;
            for (int i = plus + 1; i < s.Length; i++) if (!char.IsDigit(s[i])) { digits = false; break; }
            if (digits) s = s[..plus].TrimEnd();
        }
        return s.ToLowerInvariant();
    }
}
