using System;
using System.Collections.Generic;

namespace STS2_DamageCharts.Tracking;

// The run recap's chart covers the floors of one act (pure, unit-tested). Every floor gets a slot: a fight's floor
// shows its bars, a floor passed without a fight (event, shop, rest, treasure) and a floor still ahead show a dashed
// slot, so the chart reads as progress through the act and looks the same with 1 fight or 15.
internal enum FloorSlot { Fight, Passed, Ahead }

// The act being charted: its index (0-based), how many floors it has (ActModel.GetNumberOfFloors, boss and ancient
// floors included), the floor reached in it (1-based; MapPointHistory of the act), and whether Floors came from the
// game or from the fallback (the floors reached and the act's map rows).
internal readonly record struct ActInfo(int Index, int Floors, int Floor, bool FloorsFromGame = true);

internal static class ActChart
{
    // A fight's floor in the act (1-based), or 0 when it isn't in this act or its floor is unknown. A fight whose act
    // couldn't be read is placed by its act floor in the act on screen, or by its run-wide floor in act 1.
    public static int FloorOf(FightMeta m, ActInfo act)
    {
        if (m.Act >= 0 && m.Act != act.Index) return 0;
        if (m.ActFloor > 0) return m.ActFloor;
        return m.Act < 0 && act.Index == 0 ? Math.Max(0, m.Floor) : 0;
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
        for (int i = 0; i < n; i++) { fight[i] = -1; kinds[i] = i + 1 <= act.Floor ? FloorSlot.Passed : FloorSlot.Ahead; }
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
    public static string Caption(ActInfo act) => act.Floor > 0 ? $"floor {act.Floor} of {act.Floors}" : $"{act.Floors} floors";
}
