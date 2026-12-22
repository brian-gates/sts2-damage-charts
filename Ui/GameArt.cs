using System;
using System.Collections.Generic;
using STS2_DamageCharts.Tracking;

namespace STS2_DamageCharts.Ui;

// Which of the GAME'S OWN res:// textures stands for a player, an enemy or an ability on the fight screen and the
// recap. Pure (paths only, no Godot); the caller checks existence / loads through GameAssets and keeps its drawn
// fallback (letter badge, initials square, current icon logic) when nothing resolves.
// Mappings mirror the game's getters (decompiled sts2.dll, v0.107-era):
//   CharacterModel.IconTexturePath  images/ui/top_panel/character_icon_<entry lower>.png
//   OrbModel.IconPath               images/orbs/<entry lower>.png          (entry e.g. LIGHTNING_ORB)
//   CardModel.PortraitPath          images/atlases/card_atlas.sprites/<pool>/<entry>.tres (PortraitPngPath: packed/card_portraits/...)
//   EncounterModel.BossNodePath     a boss's map node: <path>.png is its picture unless the boss has a Spine node
//   ImageHelper.GetRoomIconPath     images/ui/run_history/<suffix>.png: monster, elite, or a boss's encounter entry
internal static class GameArt
{
    public const string RunHistory = "res://images/ui/run_history/";

    // The model id's entry ("CHARACTER.SILENT" -> "silent", "SILENT" -> "silent"); null when empty.
    public static string? Entry(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        string e = id!.Trim();
        e = e[(e.LastIndexOf('.') + 1)..];
        return e.Length == 0 ? null : e.ToLowerInvariant();
    }

    public static string? ClassIconPath(string? characterId) =>
        Entry(characterId) is { } e ? $"res://images/ui/top_panel/character_icon_{e}.png" : null;

    public static string? OrbIconPath(string? orbId) =>
        Entry(orbId) is { } e ? $"res://images/orbs/{e}.png" : null;

    // A card's portrait (atlas sprite or packed png): drawn cropped to cover a small square slot.
    public static bool IsCardPortrait(string? path) =>
        path != null && (path.Contains("card_atlas.sprites/", StringComparison.Ordinal)
                      || path.Contains("card_portraits/", StringComparison.Ordinal));

    // The enemy badge's art for a fight, best first: a boss fight's own map icon (BossNodePath.png), then its run
    // history icon (also present for Spine-node bosses); an elite fight's elite room icon; any other fight's
    // monster room icon. Empty when the fight's kind is unknown and nothing names it.
    public static List<string> EnemyIconCandidates(FightKind kind, string? encounterId, string? bossNodePath)
    {
        var list = new List<string>(3);
        switch (kind)
        {
            case FightKind.Boss:
                if (!string.IsNullOrWhiteSpace(bossNodePath)) list.Add(bossNodePath!.Trim() + ".png");
                if (Entry(encounterId) is { } e) list.Add(RunHistory + e + ".png");
                break;
            case FightKind.Elite:
                list.Add(RunHistory + "elite.png");
                break;
            default:
                list.Add(RunHistory + "monster.png");
                break;
        }
        return list;
    }

    // The recap chart's footer marker for a fight: the boss icon, the elite room icon, or none for other fights.
    public static List<string> MarkerCandidates(FightMeta? meta) => meta?.Kind switch
    {
        FightKind.Boss => EnemyIconCandidates(FightKind.Boss, meta.EncounterId, meta.BossNodePath),
        FightKind.Elite => EnemyIconCandidates(FightKind.Elite, null, null),
        _ => new List<string>(),
    };

    // The first candidate `exists` accepts, else null.
    public static string? FirstExisting(IEnumerable<string> candidates, Func<string, bool> exists)
    {
        foreach (var c in candidates)
        {
            try { if (exists(c)) return c; } catch { }
        }
        return null;
    }
}
