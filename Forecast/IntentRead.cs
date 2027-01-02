using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace STS2_DamageCharts.Forecast;

// Reads an enemy's telegraphed intents off its MonsterModel by name. Pure (reflection only, no game refs) so it is
// unit-tested. The move lives at monster.NextMove (a MoveState); its intents hang off the MoveState, or off the Move
// it wraps.
//
// Two different "nothing" answers, and the forecast must not mix them up:
// - null: the intents couldn't be read (no monster, no move yet, no intents list). That's a hidden intent: "+?".
// - empty: the move was read and has no intents at all, like the Battleworn Dummy (Battle Friend V2/V3), whose
//   only move is a do-nothing MoveState built with none. No icon over its head, no threat: the turn is safe.
internal static class IntentRead
{
    private const string UnsetMove = "UNSET_MOVE";

    public static List<object>? Resolve(object? monster)
    {
        if (monster == null) return null;
        object? moveState = Get(monster, "NextMove");
        if (moveState == null) return null;
        // Until RollMove runs (a summon mid-turn, or a monster with no move machine), NextMove is the game's
        // placeholder new MoveState(): "UNSET_MOVE", no intents. That's "no move yet", not "a move that does nothing".
        if (Get(moveState, "StateId") as string == UnsetMove) return null;
        var list = new List<object>();
        bool read = Collect(moveState, list);
        if (list.Count == 0 && Get(moveState, "Move") is { } inner) read |= Collect(inner, list);
        return read ? list : null;
    }

    // Whether an enemy is readable given what Resolve returned for it, before looking at the intents themselves.
    // An unreadable living enemy is hidden; a dead one threatens nothing either way.
    public static bool Readable(List<object>? intents, bool alive) => intents != null || !alive;

    private static bool Collect(object holder, List<object> list)
    {
        object? intents = Get(holder, "Intents") ?? Call(holder, "GetIntents");
        if (intents is not IEnumerable en) return false;
        try { foreach (var i in en) if (i != null) list.Add(i); }
        catch { return false; }
        return true;
    }

    private static object? Get(object obj, string name)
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

    private static object? Call(object obj, string method)
    {
        try
        {
            var m = obj.GetType().GetMethod(method, BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            return m?.Invoke(obj, null);
        }
        catch { return null; }
    }
}
