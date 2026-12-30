using System.Collections.Generic;
using System.Linq;
using Xunit;
using STS2_DamageCharts.Forecast;

// What the coming enemy turn costs Osty (Necrobinder): his HP loss per attack, guaranteed and worst case, whether it
// kills him, and the hover's AT OSTY rows. The numbers are the approved mockup's (round 3, 38 of 70 HP, 4 Block).
public class OstyForecastTests
{
    private static ForecastItem Attack(string name, int perHit, int hits = 1, bool conditional = false) =>
        new(name, ForecastKind.Attack, hits, perHit, blockable: true, conditional: conditional);

    private static ForecastResult Run(int block, int ostyHp, int ostyBlock, int ostyMax, params ForecastItem[] items) =>
        DamageForecast.Compute(new ForecastInputs(38, 70, block, ostyHp + ostyBlock, false, new List<ForecastItem>(items),
            ostyHp: ostyHp, ostyMaxHp: ostyMax, ostyKnown: true));

    [Fact]
    public void OstySurvives_TheHeartStaysAndHisLossIsCounted()
    {
        // Kin Follower 4x3 = 12: Block takes 4, Osty the other 8 (14 to 6). Nothing reaches you.
        var r = Run(4, 14, 0, 14, Attack("Kin Follower", 4, 3));
        Assert.True(r.IsSafe);
        Assert.Equal(8, r.OstyHpLoss);
        Assert.Equal(8, r.OstyHpLossMin);
        Assert.False(r.OstyDies);
        Assert.Equal(new[] { 8 }, r.OstyHits);
        Assert.Equal(14, r.OstyMaxHp);
    }

    [Fact]
    public void TheTurnKillsOsty_HisHitsByAttackerAndTheRestReachYou()
    {
        // Osty at 9 of 14. Follower 12: Block 4, Osty 8. Priest 9: Osty's last 1, then 8 to you.
        var r = Run(4, 9, 0, 14, Attack("Kin Follower", 4, 3), Attack("Kin Priest", 9));
        Assert.Equal(8, r.MaxLoss);
        Assert.Equal(9, r.OstyHpLoss);
        Assert.True(r.OstyDies);
        Assert.Equal(new[] { 8, 1 }, r.OstyHits);
    }

    [Fact]
    public void OstysOwnBlockComesOffBeforeHisHp()
    {
        // 10 attack, no player Block, Osty 6 HP + 3 Block: his Block takes 3, his HP 6 (dies), 1 to you.
        var r = Run(0, 6, 3, 14, Attack("Brute", 10));
        Assert.Equal(6, r.OstyHpLoss);
        Assert.Equal(new[] { 6 }, r.OstyHits);
        Assert.True(r.OstyDies);
        Assert.Equal(1, r.MaxLoss);
    }

    [Fact]
    public void AConditionalAttackIsInTheWorstCaseOnly()
    {
        var r = Run(0, 14, 0, 14, Attack("Kin Follower", 5), Attack("Kin Priest", 4, conditional: true));
        Assert.Equal(5, r.OstyHpLossMin);
        Assert.Equal(9, r.OstyHpLoss);
        Assert.Equal(new[] { 5, 4 }, r.OstyHits);
    }

    [Fact]
    public void DeadOrNoOsty()
    {
        // Known but dead (0 HP): no hits, not alive, still known so the panel keeps his row.
        var dead = DamageForecast.Compute(new ForecastInputs(38, 70, 0, 0, false, new List<ForecastItem> { Attack("Brute", 6) },
            ostyHp: 0, ostyMaxHp: 14, ostyKnown: true));
        Assert.False(dead.OstyAlive);
        Assert.True(dead.OstyKnown);
        Assert.Empty(dead.OstyHits);
        Assert.Equal(6, dead.MaxLoss);
        // Another character: no Osty at all.
        var none = DamageForecast.Compute(new ForecastInputs(38, 70, 0, 0, false, new List<ForecastItem> { Attack("Brute", 6) }));
        Assert.False(none.OstyKnown);
        Assert.Empty(none.OstyHits);
    }

    [Fact]
    public void TheHoverListsHisHitsUnderYours()
    {
        var r = Run(4, 9, 0, 14, Attack("Kin Follower", 4, 3), Attack("Kin Priest", 9));
        var l = ForecastLedger.Build(r, 0);
        Assert.Equal(new[] { "Kin Follower", "Kin Priest" }, l.Osty.Select(x => x.Label));
        Assert.Equal(new[] { 8, 1 }, l.Osty.Select(x => x.Amount));
        Assert.Equal("4×3", l.Osty[0].Tag);
        Assert.Equal((9, 9, 9, true), (l.OstyHp, l.OstyLossMin, l.OstyLoss, l.OstyDies));
        // His rows stay out of your sums: what you lose still balances.
        Assert.Equal(l.MinLoss, l.IncomingTotal - l.PreventedTotal);
        Assert.Equal(9, l.Find("osty")!.Value.Amount);   // "Osty takes the hits"
        Assert.Equal(ForecastLedger.OstyArt, l.Find("osty")!.Value.Art);
        Assert.DoesNotContain(l.Contributions().Keys, k => k.StartsWith("osty:"));
    }

    [Fact]
    public void NothingReachesOsty_NoAtOstyRows()
    {
        var l = ForecastLedger.Build(Run(20, 14, 0, 14, Attack("Kin Follower", 4, 3)), 0);
        Assert.Empty(l.Osty);
        Assert.Equal(0, l.OstyLoss);
    }
}
