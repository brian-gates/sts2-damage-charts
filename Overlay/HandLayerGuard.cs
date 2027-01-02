using System;
using Godot;

namespace STS2_DamageCharts.Overlay;

// Keeps cards drawn under the combat hand behind the end-of-combat summary and the full-screen breakdown.
//
// Godot sorts ZIndex across the whole canvas, before tree order. Co-op Spectate parents its teammate hand
// under the game's NPlayerHand and raises the played card to ZIndex 3 (hovered cards 1 and 2), so that card
// draws over everything at ZIndex 0: the summary, the top bar and the hover tips. While our view shows,
// Update() lowers the hand by the highest ZIndex among its cards, so every card under it sorts at 0 or below
// and tree order (combat room before NGlobalUi) puts it behind the summary. Nothing else moves: the top bar,
// its potion popup, the hover tips and Spectate's own arrows and drawings keep their order. Release()
// restores the hand's own ZIndex. Never throws.
internal sealed class HandLayerGuard
{
    // Deepest level searched under the hand: NSpectateHand > card layer > slot > NCard.
    private const int MaxDepth = 4;

    private CanvasItem? _hand;
    private int _homeZ;

    // Co-op Spectate's highest slot ZIndex (the played card). Always lowering by at least this much means a
    // slot raised by Spectate's own _Process, which runs after our ProcessFrame tick, never flashes over us.
    private const int SpectateMaxZ = 3;

    // How far to lower the hand so a card at `maxChildZ` (relative to the hand) sorts at 0. Never raises it.
    internal static int Lift(int maxChildZ) => -Math.Max(SpectateMaxZ, maxChildZ);

    public void Update()
    {
        try
        {
            var hand = ResolveHand();
            if (hand == null) { Release(); return; }
            if (!ReferenceEquals(hand, _hand)) { Release(); _hand = hand; _homeZ = hand.ZIndex; }
            int want = _homeZ + Lift(MaxChildZ(hand, 0));
            if (hand.ZIndex != want) hand.ZIndex = want;
        }
        catch { }
    }

    public void Release()
    {
        try
        {
            if (_hand != null && GodotObject.IsInstanceValid(_hand) && _hand.ZIndex != _homeZ) _hand.ZIndex = _homeZ;
        }
        catch { }
        _hand = null;
    }

    // Highest ZIndex a descendant adds on top of `n` (relative ZIndex sums down the tree).
    private static int MaxChildZ(Node n, int depth)
    {
        if (depth >= MaxDepth) return 0;
        int best = 0;
        foreach (var ch in n.GetChildren())
        {
            int own = 0;
            if (ch is CanvasItem ci)
            {
                if (!ci.Visible) continue;
                if (!ci.ZAsRelative) continue;   // absolute ZIndex: lowering the hand can't move it
                own = ci.ZIndex;
            }
            best = Math.Max(best, own + MaxChildZ(ch, depth + 1));
        }
        return best;
    }

    // NRun.Instance.CombatRoom.Ui.Hand, by reflection; null outside combat rooms.
    private static System.Reflection.PropertyInfo? _instP, _roomP, _uiP, _handP;
    private static CanvasItem? ResolveHand()
    {
        _instP ??= HarmonyLib.AccessTools.TypeByName("MegaCrit.Sts2.Core.Nodes.NRun")?.GetProperty("Instance");
        object? run = _instP?.GetValue(null);
        if (run == null) return null;
        _roomP ??= run.GetType().GetProperty("CombatRoom");
        object? room = _roomP?.GetValue(run);
        if (room == null) return null;
        _uiP ??= room.GetType().GetProperty("Ui");
        object? ui = _uiP?.GetValue(room);
        if (ui == null) return null;
        _handP ??= ui.GetType().GetProperty("Hand");
        var hand = _handP?.GetValue(ui) as CanvasItem;
        return hand != null && GodotObject.IsInstanceValid(hand) && hand.IsInsideTree() ? hand : null;
    }
}
