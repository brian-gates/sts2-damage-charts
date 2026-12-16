using System.Collections.Generic;

namespace STS2_DamageCharts.Forecast;

// When a power's damage to its owner lands, within the window the forecast covers.
internal enum PowerTick
{
    EndOfTurn,       // the end of the player's turn (AfterSideTurnEnd / AfterSideTurnEndLate)
    NextTurnStart,   // the start of the player's next turn, before they can act (AfterSideTurnStart / AfterPlayerTurnStart)
}

// Where the damage amount lives on the power.
internal enum PowerAmount
{
    Stacks,     // PowerModel.Amount
    DamageVar,  // the DamageVar named by SelfDamagePower.VarName, at its BaseValue (what the hook passes to CreatureCmd.Damage)
}

// One power that damages its owner on its own. Blockable is whether the damage's ValueProp lacks Unblockable.
internal sealed record SelfDamagePower(PowerTick Tick, PowerAmount Amount, bool Blockable, string VarName = "Damage");

// The player powers that cost the player HP without the player doing anything, read from the game's mechanics rather
// than their text: each entry mirrors what the power's hook does in the game's code (game v0.114.0). Pure (no
// Godot/game refs) so it is unit-tested.
//
// scripts/audit-self-damage-powers.sh lists every power whose code damages its owner and fails when one is neither here
// nor in its list of powers the forecast deliberately leaves out. Run it after a game update.
internal static class SelfDamagePowers
{
    public static readonly IReadOnlyDictionary<string, SelfDamagePower> ByType = new Dictionary<string, SelfDamagePower>
    {
        // AfterSideTurnEnd: Damage(Owner, Amount, Unpowered)
        ["ConstrictPower"] = new(PowerTick.EndOfTurn, PowerAmount.Stacks, Blockable: true),
        // AfterSideTurnEnd: Damage(Owner, Amount, Unblockable | Unpowered)
        ["DemisePower"] = new(PowerTick.EndOfTurn, PowerAmount.Stacks, Blockable: false),
        // AfterSideTurnEndLate: Damage(Owner, Amount, Unpowered)
        ["DisintegrationPower"] = new(PowerTick.EndOfTurn, PowerAmount.Stacks, Blockable: true),
        // AfterSideTurnEnd: Damage(Owner, Amount, Unpowered)
        ["MagicBombPower"] = new(PowerTick.EndOfTurn, PowerAmount.Stacks, Blockable: true),
        // AfterSideTurnEndLate: Damage(Owner, DynamicVars.Damage); DamageVar(Unpowered), BaseValue = 2 + turn number,
        // set when the player's turn starts.
        ["InsatiableDominionPower"] = new(PowerTick.EndOfTurn, PowerAmount.DamageVar, Blockable: true),
        // AfterSideTurnStart (the player's side): Damage(Owner, Amount, Unblockable | Unpowered)
        ["PoisonPower"] = new(PowerTick.NextTurnStart, PowerAmount.Stacks, Blockable: false),
        // AfterPlayerTurnStart: Damage(Owner, SelfDamage.BaseValue, SelfDamage.Props); DamageVar(Unblockable | Unpowered)
        ["CrimsonMantlePower"] = new(PowerTick.NextTurnStart, PowerAmount.DamageVar, Blockable: false, VarName: "SelfDamage"),
        ["InfernoPower"] = new(PowerTick.NextTurnStart, PowerAmount.DamageVar, Blockable: false, VarName: "SelfDamage"),
    };

    public static bool TryGet(string typeName, out SelfDamagePower power) => ByType.TryGetValue(typeName, out power!);

    // The HP-costing damage of one tick: the power's stacks, or its damage value's base. Null (unreadable) is 0.
    public static int DamageOf(SelfDamagePower power, int stacks, decimal? varBase) => power.Amount switch
    {
        PowerAmount.Stacks => System.Math.Max(0, stacks),
        _ => varBase is decimal b ? System.Math.Max(0, (int)decimal.Round(b, System.MidpointRounding.AwayFromZero)) : 0,
    };
}
