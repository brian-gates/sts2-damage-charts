using STS2_DamageCharts.Forecast;
using Xunit;

public class SelfDamagePowersTests
{
    // Each power as the game's code deals it: when, how much, and whether Block absorbs it.
    [Theory]
    [InlineData("ConstrictPower", "EndOfTurn", true)]
    [InlineData("DemisePower", "EndOfTurn", false)]
    [InlineData("DisintegrationPower", "EndOfTurn", true)]
    [InlineData("MagicBombPower", "EndOfTurn", true)]
    [InlineData("InsatiableDominionPower", "EndOfTurn", true)]
    [InlineData("PoisonPower", "NextTurnStart", false)]
    [InlineData("CrimsonMantlePower", "NextTurnStart", false)]
    [InlineData("InfernoPower", "NextTurnStart", false)]
    public void KnownPower_TimingAndBlock(string type, string tick, bool blockable)
    {
        Assert.True(SelfDamagePowers.TryGet(type, out var p));
        Assert.Equal(tick, p.Tick.ToString());
        Assert.Equal(blockable, p.Blockable);
    }

    // Not self-damage: The Bomb is the player's own countdown that hits enemies; Tank changes a rate.
    [Theory]
    [InlineData("TheBombPower")]
    [InlineData("TankPower")]
    [InlineData("StrengthPower")]
    public void OtherPowers_AreNotInTheTable(string type) => Assert.False(SelfDamagePowers.TryGet(type, out _));

    // Constrict 3 deals 3 whatever its text's placeholder says.
    [Fact]
    public void StacksPower_DealsItsStacks()
    {
        SelfDamagePowers.TryGet("ConstrictPower", out var p);
        Assert.Equal(3, SelfDamagePowers.DamageOf(p, 3, varBase: 99m));
    }

    // Insatiable Dominion on turn 5: Amount stays 1, its Damage value is 2 + 5.
    [Fact]
    public void InsatiableDominion_DealsItsDamageValueNotItsStacks()
    {
        SelfDamagePowers.TryGet("InsatiableDominionPower", out var p);
        Assert.Equal(PowerAmount.DamageVar, p.Amount);
        Assert.Equal("Damage", p.VarName);
        Assert.Equal(7, SelfDamagePowers.DamageOf(p, stacks: 1, varBase: 7m));
    }

    [Fact]
    public void CrimsonMantle_ReadsItsSelfDamageValue()
    {
        SelfDamagePowers.TryGet("CrimsonMantlePower", out var p);
        Assert.Equal("SelfDamage", p.VarName);
        Assert.Equal(2, SelfDamagePowers.DamageOf(p, stacks: 6, varBase: 2m));   // stacks are its Block, not damage
    }

    [Fact]
    public void UnreadableDamageValue_IsNoDamage()
    {
        SelfDamagePowers.TryGet("InsatiableDominionPower", out var p);
        Assert.Equal(0, SelfDamagePowers.DamageOf(p, stacks: 1, varBase: null));
    }

    [Fact]
    public void NegativeAmounts_AreNoDamage()
    {
        SelfDamagePowers.TryGet("PoisonPower", out var p);
        Assert.Equal(0, SelfDamagePowers.DamageOf(p, stacks: -2, varBase: null));
    }

    // The game clears the player's Block when their turn starts, so damage at the start of the next turn can't be
    // blocked; the forecast's next-turn phase relies on every such entry being unblockable.
    [Fact]
    public void NextTurnStartPowers_AreUnblockable()
    {
        foreach (var (type, p) in SelfDamagePowers.ByType)
            if (p.Tick == PowerTick.NextTurnStart) Assert.False(p.Blockable, type);
    }
}
