using System;
using System.Reflection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using STS2_DamageCharts.Common;

namespace STS2_DamageCharts.Forecast;

// Co-op Spectate (Workshop 3808076656, github.com/Campalans03/CoOp-Spectate-STS2) lets you watch a teammate's turn, and
// redraws enemy intents against the player you watch. The forecast follows it: SpectateBoard.IntentTarget(combatState)
// is the player the intents are being worked out against (null when you watch yourself, the mod's "intents for the
// watched player" option is off, or the watched player is dead), so the panel and the intents always agree.
// Found by name: no reference to the mod, and nothing changes without it. If its name or shape ever changes, the
// lookup fails once and the forecast stays yours.
internal static class SpectateLink
{
    private const string BoardType = "SpectateMod.SpectateModCode.SpectateBoard";
    private static MethodInfo? _intentTarget;
    private static bool _resolved, _broken;

    // The player the forecast should be for instead of you, or null.
    public static Player? Watched(CombatState cs)
    {
        if (_broken) return null;
        try
        {
            if (!_resolved)
            {
                _resolved = true;
                Type? board = null;
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    board = asm.GetType(BoardType, false);
                    if (board != null) break;
                }
                var m = board?.GetMethod("IntentTarget", BindingFlags.Public | BindingFlags.Static);
                var ps = m?.GetParameters();
                if (m != null && ps!.Length == 1 && ps[0].ParameterType.IsInstanceOfType(cs) && typeof(Player).IsAssignableFrom(m.ReturnType))
                    _intentTarget = m;
            }
            return _intentTarget?.Invoke(null, new object[] { cs }) as Player;
        }
        catch (Exception ex)
        {
            _broken = true;
            ErrorLog.Once("spectate link", ex);
            return null;
        }
    }
}
