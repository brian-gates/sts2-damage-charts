using System;
using System.Collections;
using System.Collections.Generic;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using STS2_DamageCharts.Common;

namespace STS2_DamageCharts.Ui;

// Art for a source or potion known only by its saved name and model id: what the runs file gives back after Continue
// (it never stores art). Looks the model up in MegaCrit.Sts2.Core.Models.ModelDb (AllCards / AllPowers / AllRelics /
// AllPotions / AllOrbs, by reflection, each optional): by id first, then by title. Returns the same path live capture
// stamps (a card's portrait, else the model's sprite), or null. Maps are built once, on the first call that finds
// ModelDb populated; a miss before that is not cached.
internal static class ModelArt
{
    private static readonly string[] Lists = { "AllCards", "AllPowers", "AllRelics", "AllPotions", "AllOrbs" };
    private static Dictionary<string, object>? _byId;
    private static Dictionary<string, object>? _byTitle;      // non-potions first (cards, then powers, relics, orbs)
    private static Dictionary<string, object>? _potionByTitle;

    public static string? For(string name, string? id, bool potion)
    {
        if (!EnsureMaps()) return null;
        if (id != null && _byId!.TryGetValue(id, out var byId) && IconOf(byId) is { } fromId) return fromId;
        string n = Norm(name);
        if (n.Length == 0) return null;
        if (potion) return _potionByTitle!.TryGetValue(n, out var p) ? IconOf(p) : null;
        return _byTitle!.TryGetValue(n, out var m) ? IconOf(m) : null;
    }

    private static string? IconOf(object model)
    {
        try
        {
            if (model is CardModel card) return GameAssets.CardPortraitPath(card);
            var t = model.GetType();
            foreach (var prop in new[] { "PackedIconPath", "PackedImagePath", "ImagePath", "IconPath" })
            {
                try { if (t.GetProperty(prop)?.GetValue(model) is string p && Exists(p)) return p; }
                catch { }
            }
            if (t.Namespace?.EndsWith(".Orbs") == true && GameArt.OrbIconPath(IdOf(model)) is { } orb && Exists(orb)) return orb;
        }
        catch { }
        return null;
    }

    private static bool Exists(string path)
    {
        try { return ResourceLoader.Exists(path); } catch { return false; }
    }

    private static bool EnsureMaps()
    {
        if (_byId != null) return true;
        try
        {
            var db = AccessTools.TypeByName("MegaCrit.Sts2.Core.Models.ModelDb");
            if (db == null) return false;
            var byId = new Dictionary<string, object>(StringComparer.Ordinal);
            var byTitle = new Dictionary<string, object>();
            var potions = new Dictionary<string, object>();
            foreach (var list in Lists)
            {
                IEnumerable? all = null;
                try { all = AccessTools.Property(db, list)?.GetValue(null) as IEnumerable; } catch { }
                if (all == null) continue;
                bool isPotion = list == "AllPotions";
                foreach (var m in all)
                {
                    if (m == null) continue;
                    if (IdOf(m) is { } id) byId.TryAdd(id, m);
                    string? title = TextHelper.SafeGetText(() => m.GetType().GetProperty("Title")?.GetValue(m));
                    if (string.IsNullOrEmpty(title)) continue;
                    (isPotion ? potions : byTitle).TryAdd(Norm(title), m);
                }
            }
            if (byId.Count == 0 && byTitle.Count == 0) return false;   // ModelDb not populated yet: try again later
            _byTitle = byTitle; _potionByTitle = potions; _byId = byId;
            return true;
        }
        catch { return false; }
    }

    // The model's id as live capture writes it (ModelIdOf: Id.ToString(), "CATEGORY.ENTRY").
    private static string? IdOf(object model)
    {
        try
        {
            string? s = model.GetType().GetProperty("Id")?.GetValue(model)?.ToString();
            return string.IsNullOrEmpty(s) || s.IndexOf('.') <= 0 || s == "NONE.NONE" ? null : s;
        }
        catch { return null; }
    }

    // Case/space-insensitive, without an upgrade suffix ("Hemokinesis+", "Searing Blow+3"), like the names written.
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
