using System;
using System.Collections.Generic;

namespace STS2_DamageCharts.Tracking;

// The run recap's chart covers the floors of one act (pure, unit-tested). Every floor gets a slot: a fight's floor
// shows its bars, a floor passed without a fight (event, shop, rest, treasure) and a floor still ahead show a dashed
// slot, so the chart reads as progress through the act and looks the same with 1 fight or 15.
// Unknown: a floor from before tracking began (the run was continued from a save, or the mod started mid-act), so
// whether it had a fight isn't known.
internal enum FloorSlot { Fight, Passed, Ahead, Unknown }

// The act being charted: its index (0-based), how many floors it has (ActModel.GetNumberOfFloors, boss and ancient
// floors included), the floor reached in it (1-based; MapPointHistory of the act), and whether Floors came from the
// game or from the fallback (the floors reached and the act's map rows), and the floors with no data (1..UnknownThrough:
// before tracking began).
internal readonly record struct ActInfo(int Index, int Floors, int Floor, bool FloorsFromGame = true, int UnknownThrough = 0);

// Where tracking began this run: the act and the floor reached in it, and whether that was the run's start (a fresh
// run) rather than a continued save or a mod started mid-run.
internal readonly record struct TrackStart(int Act, int Floor, bool Fresh);

internal static class ActChart
{
    // A fight's floor in the act (1-based), or 0 when it isn't in this act or its floor is unknown. A fight whose act
    // couldn't be read is placed by its act floor in the act on screen, or by its run-wide floor in act 1.
    public static int FloorOf(FightMeta m, ActInfo act)
    {
        if (m.Act >= 0 && m.Act != act.Index) return 0;
        if (m.ActFloor > 0) return m.ActFloor;
        // No act floor: in act 1 the run-wide floor is the act floor.
        return m.Act <= 0 && act.Index == 0 ? Math.Max(0, m.Floor) : 0;
    }

    // A run floor (TotalFloor, 1-based) as (act, floor within the act), from the floors each act has had so far (the
    // map point history per act; the last entry is the current act, still growing). Null when the floor is past them.
    public static (int Act, int ActFloor)? Locate(int runFloor, IReadOnlyList<int> floorsPerAct)
    {
        if (runFloor <= 0) return null;
        int start = 0;
        for (int i = 0; i < floorsPerAct.Count; i++)
        {
            int n = Math.Max(0, floorsPerAct[i]);
            if (runFloor <= start + n) return (i, runFloor - start);
            start += n;
        }
        return null;
    }

    // Whether any fight held is on a floor of act `index`.
    public static bool HasFights(int index, IReadOnlyList<FightColumn> cols)
    {
        var probe = new ActInfo(index, int.MaxValue, 0);
        foreach (var c in cols) if (FloorOf(c.Meta, probe) > 0) return true;
        return false;
    }

    // The act to chart: the current one, unless it has no fight yet and an earlier act does (right after an act
    // transition), then the most recent act with fights, as it was last seen (`seen`, by index; else sized by its
    // fights). Floors before tracking began are marked unknown in the act tracking began in, and in any earlier act.
    public static ActInfo Pick(ActInfo current, IReadOnlyDictionary<int, ActInfo> seen, IReadOnlyList<FightColumn> cols, TrackStart? start)
    {
        var act = current;
        if (!HasFights(current.Index, cols))
            for (int i = current.Index - 1; i >= 0; i--)
                if (HasFights(i, cols))
                {
                    act = seen.TryGetValue(i, out var a) ? a : new ActInfo(i, 1, 0, false);
                    break;
                }
        int unknown = 0;
        if (start is { Fresh: false } s)
        {
            if (act.Index == s.Act) unknown = s.Floor;
            else if (act.Index < s.Act) unknown = int.MaxValue;
        }
        act = Resolve(act, cols);
        return act with { UnknownThrough = Math.Min(unknown, act.Floors) };
    }

    // The act with a usable floor count: never fewer floors than were reached or fought on.
    public static ActInfo Resolve(ActInfo act, IReadOnlyList<FightColumn> cols)
    {
        int floors = Math.Max(1, act.Floors), floor = Math.Max(0, act.Floor);
        foreach (var c in cols) floor = Math.Max(floor, FloorOf(c.Meta, act));
        return act with { Floors = Math.Max(floors, floor), Floor = floor };
    }

    // Per floor (index 0 = floor 1): the fight shown there (the last one on that floor; -1 for none) and the slot kind.
    public static (FloorSlot[] Kinds, int[] Fight) Slots(ActInfo act, IReadOnlyList<FightColumn> cols)
    {
        int n = Math.Max(1, act.Floors);
        var kinds = new FloorSlot[n];
        var fight = new int[n];
        for (int i = 0; i < n; i++)
        {
            fight[i] = -1;
            kinds[i] = i + 1 <= act.UnknownThrough ? FloorSlot.Unknown : i + 1 <= act.Floor ? FloorSlot.Passed : FloorSlot.Ahead;
        }
        for (int j = 0; j < cols.Count; j++)
        {
            int f = FloorOf(cols[j].Meta, act);
            if (f < 1 || f > n) continue;
            fight[f - 1] = j;
            kinds[f - 1] = FloorSlot.Fight;
        }
        return (kinds, fight);
    }

    public static string Title(ActInfo act) => $"Act {act.Index + 1} · damage per floor";
    // The legend under the slots: what the dashed (and, before tracking began, solid) slots mean. No instructions:
    // hovering and clicking a slot work like everywhere else.
    public static string Note(bool unknownFloors) =>
        unknownFloors ? "Solid: before tracking · Dashed: no fight, or still ahead" : "Dashed: no fight, or still ahead";

    public static string Caption(ActInfo act) => act.Floor > 0 ? $"floor {act.Floor} of {act.Floors}" : $"{act.Floors} floors";
}
