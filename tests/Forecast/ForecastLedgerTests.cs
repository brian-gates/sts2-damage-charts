using System.Collections.Generic;
using System.Linq;
using Xunit;
using STS2_DamageCharts.Forecast;

// The forecast hover's ledger and the change tracker: every point of the guaranteed loss is either incoming or
// credited to what prevents it, ally effects included, and a change names its cause.
public class ForecastLedgerTests
{
    private const int Me = 0, Defect = 1, Ironclad = 2;
    private static string Name(int slot) => slot switch { Me => "You", Defect => "Clownsh0es", Ironclad => "CptClutch", _ => "?" };

    // Gremlin Nob's turn as in the approved mockup: an ally's Tank takes Rush 14 to 10 and Bellow 5x2 to 4x2 (the game's
    // intent numbers already include it; the reader puts the difference in the reduction). Poison 3 next turn.
    private static ForecastReduction Tank(int perHit) => new("guarded:2", "Tank: allies take less", perHit, Ironclad, "TankPower");

    private static List<ForecastItem> NobTurn() => new()
    {
        new ForecastItem("Rush", ForecastKind.Attack, 1, 10, blockable: true, conditional: false, reductions: new[] { Tank(4) }),
        new ForecastItem("Bellow", ForecastKind.Attack, 2, 4, blockable: true, conditional: false, reductions: new[] { Tank(1) }),
        new ForecastItem("Poison", ForecastKind.Dot, 1, 3, blockable: false, conditional: false, nextTurnStart: true, art: "PoisonPower"),
    };

    private static BlockSource Hibernate(int amount) => new("hibernate:1", "Hibernate: Frost gives you Block", amount, Defect, "Hibernate", EndTurn: true);

    private static ForecastLedger Ledger(int block, IReadOnlyList<BlockSource>? sources = null, int endTurn = 0, List<ForecastItem>? items = null)
    {
        var inp = new ForecastInputs(62, 80, block, 0, false, items ?? NobTurn(), endTurnBlock: endTurn, blockSources: sources);
        return ForecastLedger.Build(DamageForecast.Compute(inp), Me, Name);
    }

    private static void Balanced(ForecastLedger l) => Assert.Equal(l.MinLoss, l.IncomingTotal - l.PreventedTotal);

    [Fact]
    public void AWatchedTeammatesForecastNamesThemNotYou()
    {
        // Co-op Spectate: the forecast is Clownsh0es's; their Block is credited under their name.
        var inp = new ForecastInputs(62, 80, 5, 0, false, NobTurn());
        var l = ForecastLedger.Build(DamageForecast.Compute(inp), Defect, Name, viewing: "Clownsh0es");
        Assert.Equal("Clownsh0es", l.Viewing);
        Assert.Contains(l.Prevented, r => r.Label == "Clownsh0es's Block");
        Assert.DoesNotContain(l.Prevented, r => r.Label == "Your Block");
        Balanced(l);
        Assert.Null(Ledger(5).Viewing);
        Assert.Contains(Ledger(5).Prevented, r => r.Label == "Your Block");
    }

    [Fact]
    public void TheMockupSampleBalances()
    {
        var l = Ledger(5, new[] { Hibernate(6) }, endTurn: 6);
        Assert.Equal(10, l.MinLoss);
        Assert.Equal(new[] { 14, 10, 3 }, l.Incoming.Select(r => r.Amount));
        Assert.Equal("5×2", l.Incoming[1].Tag);
        Assert.Equal("unblockable, start of next turn", l.Incoming[2].Tag);
        var prevented = l.Prevented.ToDictionary(r => r.Key, r => r.Amount);
        Assert.Equal(6, prevented["red:guarded:2"]);
        Assert.Equal(5, prevented[ForecastLedger.OwnBlockKey]);
        Assert.Equal(6, prevented["block:hibernate:1"]);
        Assert.Equal(27, l.IncomingTotal);
        Assert.Equal(17, l.PreventedTotal);
        Balanced(l);
        Assert.Equal("CptClutch", l.Prevented.First(r => r.Key == "red:guarded:2").Tag);   // an ally's row names them
        Assert.Equal((62, 52), (l.HpFrom, l.HpTo));
    }

    [Fact]
    public void HibernateInCoopIsTheCauseOfSixteenToTen()
    {
        var t = new ForecastChangeTracker();
        Assert.Null(t.Observe(Ledger(5), round: 4, nowMs: 0));                       // the turn's first forecast is the baseline
        Assert.Equal(16, Ledger(5).MaxLoss);
        var change = t.Observe(Ledger(5, new[] { Hibernate(6) }, endTurn: 6), round: 4, nowMs: 1000);
        Assert.NotNull(change);
        Assert.Equal((16, 10, -6), (change!.Value.OldLoss, change.Value.NewLoss, change.Value.Delta));
        var cause = change.Value.Cause!.Value;
        Assert.Equal("block:hibernate:1", cause.Key);
        Assert.Equal(Defect, cause.WhoSlot);
        Assert.Equal("Clownsh0es", cause.WhoName);
        Assert.Equal("Clownsh0es played Hibernate: 16 to 10", ForecastChangeTracker.Describe(cause, change.Value, Me, Name));
        Assert.Equal(1f, t.ChipAlpha(1000 + ForecastChangeTracker.ChipMs - 1, 4));
        Assert.Equal(0f, t.ChipAlpha(1000 + ForecastChangeTracker.ChipMs + ForecastChangeTracker.FadeMs, 4));
        Assert.Equal(0f, t.ChipAlpha(1001, 5));                                       // the turn ended
        Assert.Null(t.Observe(Ledger(5), round: 5, nowMs: 2000));                     // a new turn resets
        Assert.Null(t.Last);
    }

    [Fact]
    public void OwnBlockIsCreditedBeforeAnAllysSoTheAllyGetsWhatTheyAdded()
    {
        // 18 blockable after Tank; own Block 12 + Hibernate 10 = 22: own covers 12, Hibernate only the 6 left.
        var l = Ledger(12, new[] { Hibernate(10) }, endTurn: 10);
        var p = l.Prevented.ToDictionary(r => r.Key, r => r.Amount);
        Assert.Equal(12, p[ForecastLedger.OwnBlockKey]);
        Assert.Equal(6, p["block:hibernate:1"]);
        Assert.Equal(3, l.MinLoss);   // only Poison
        Balanced(l);
    }

    [Fact]
    public void InterceptTakesTheWholeAttackAndCreditsTheAlly()
    {
        // Covered: the game shows 0 for attacks aimed at you; the reader puts the whole hit in the reduction.
        var cover = new ForecastReduction("covered:1", "Intercept: they take your attacks", 9, Defect, "Intercept");
        var items = new List<ForecastItem> { new("Slam", ForecastKind.Attack, 2, 0, true, false, reductions: new[] { cover }) };
        var l = Ledger(0, items: items);
        Assert.Equal(0, l.MinLoss);
        Assert.Equal(18, l.Incoming.Single().Amount);
        var row = l.Prevented.Single();
        Assert.Equal(("red:covered:1", 18, Defect), (row.Key, row.Amount, row.WhoSlot));
        Balanced(l);
    }

    [Fact]
    public void LiftAndDemonicShieldBlockIsCreditedToTheGiverAfterYourOwn()
    {
        // 10 Block on you, 7 of it from an ally's Lift this turn; 14 incoming.
        var lift = new BlockSource("lift:2", "Lift", 7, Ironclad, "Lift", EndTurn: false);
        var items = new List<ForecastItem> { new("Strike", ForecastKind.Attack, 1, 14, true, false) };
        var l = Ledger(10, new[] { lift }, items: items);
        var p = l.Prevented.ToDictionary(r => r.Key, r => r.Amount);
        Assert.Equal(3, p[ForecastLedger.OwnBlockKey]);
        Assert.Equal(7, p["block:lift:2"]);
        Assert.Equal(4, l.MinLoss);
        Balanced(l);
    }

    [Fact]
    public void RelicsBufferAndIntangibleAreCredited()
    {
        var items = new List<ForecastItem>
        {
            new("Jab", ForecastKind.Attack, 3, 6, true, false),
            new("Disintegration", ForecastKind.Dot, 1, 5, blockable: false, conditional: false, art: "DisintegrationPower"),
        };
        var inp = new ForecastInputs(50, 80, 4, 0, false, items, buffer: 1, hpLossReduction: 1);
        var l = ForecastLedger.Build(DamageForecast.Compute(inp), Me, Name);
        var p = l.Prevented.ToDictionary(r => r.Key, r => r.Amount);
        Assert.Equal(4, p[ForecastLedger.OwnBlockKey]);
        Assert.True(p["rod"] > 0);
        Assert.True(p["buffer"] > 0);
        Balanced(l);

        // Intangible: the game's intent already shows 1 per hit (the reader credits the other 5), self damage is capped
        // by the calculator; both land on one Intangible row.
        var capped = new List<ForecastItem>
        {
            new("Jab", ForecastKind.Attack, 3, 1, true, false,
                reductions: new[] { new ForecastReduction("intangible", "Intangible", 5, Me, "IntangiblePower") }),
            items[1],
        };
        var intangible = new ForecastInputs(50, 80, 0, 0, false, capped, intangible: true);
        var li = ForecastLedger.Build(DamageForecast.Compute(intangible), Me, Name);
        Assert.Equal(15 + 4, li.Prevented.Single(r => r.Key == "red:intangible").Amount);
        Assert.Equal(4, li.MinLoss);
        Balanced(li);
    }

    [Fact]
    public void OstyWuppyAndBeatingRemnantAreCreditedAndBalance()
    {
        var hits = new List<ForecastItem> { new("Smash", ForecastKind.Attack, 2, 9, true, false) };
        var osty = ForecastLedger.Build(DamageForecast.Compute(new ForecastInputs(40, 80, 3, 6, false, hits, ostyHp: 6)), Me, Name);
        var po = osty.Prevented.ToDictionary(r => r.Key, r => r.Amount);
        Assert.Equal(3, po[ForecastLedger.OwnBlockKey]);
        Assert.True(po["osty"] > 0);
        Balanced(osty);

        var wuppy = ForecastLedger.Build(DamageForecast.Compute(new ForecastInputs(40, 80, 0, 0, false, hits, wuppyHp: 5)), Me, Name);
        Assert.True(wuppy.Prevented.Single(r => r.Key == "wuppy").Amount > 0);
        Balanced(wuppy);

        var big = new List<ForecastItem> { new("Crush", ForecastKind.Attack, 1, 30, true, false) };
        var remnant = ForecastLedger.Build(DamageForecast.Compute(
            new ForecastInputs(60, 80, 0, 0, false, big, turnHpLossLimit: 20)), Me, Name);
        Assert.Equal(20, remnant.MinLoss);
        Assert.Equal(10, remnant.Prevented.Single(r => r.Key == "remnant").Amount);
        Balanced(remnant);
    }

    [Fact]
    public void ConditionalAndHiddenRowsStayOutOfTheTotalsAndRegenIsANote()
    {
        var items = new List<ForecastItem>
        {
            new("Bite", ForecastKind.Attack, 1, 6, true, false),
            new("Offering", ForecastKind.SelfCard, 1, 6, blockable: false, conditional: true),
            new("Unknown", ForecastKind.Hidden, 0, 0, false, false),
        };
        var inp = new ForecastInputs(30, 80, 0, 0, true, items, endTurnHeal: 4);
        var l = ForecastLedger.Build(DamageForecast.Compute(inp), Me, Name);
        Assert.Equal("if played", l.Incoming.Single(r => r.Label == "Offering").Tag);
        Assert.False(l.Incoming.Single(r => r.Label == "Offering").InTotal);
        Assert.Contains(l.Incoming, r => r.Art.Kind == LedgerArtKind.Hidden && !r.InTotal);
        var regen = l.Prevented.Single(r => r.Key == "regen");
        Assert.Equal((4, false), (regen.Amount, regen.InTotal));
        Assert.Equal((6, 12), (l.MinLoss, l.MaxLoss));
        Balanced(l);
        Assert.False(l.IsEmpty);
    }

    [Fact]
    public void NothingToShowIsEmpty()
    {
        var l = ForecastLedger.Build(DamageForecast.Compute(new ForecastInputs(30, 80, 5, 0, false, new List<ForecastItem>())), Me, Name);
        Assert.True(l.IsEmpty);   // PR #81: the hover stays hidden
        Assert.True(l.Safe);
    }

    [Fact]
    public void TwoEnemiesWithOneNameKeepTheirOwnRowsWhenOneDies()
    {
        List<ForecastItem> Lice(bool both)
        {
            var l = new List<ForecastItem>();
            if (both) l.Add(new ForecastItem("Louse", ForecastKind.Attack, 1, 5, true, false, source: "c1"));
            l.Add(new ForecastItem("Louse", ForecastKind.Attack, 1, 7, true, false, source: "c2"));
            return l;
        }
        var t = new ForecastChangeTracker();
        t.Observe(Ledger(0, items: Lice(true)), 3, 0);
        var c = t.Observe(Ledger(0, items: Lice(false)), 3, 10)!.Value;
        Assert.Equal((12, 7), (c.OldLoss, c.NewLoss));
        Assert.Equal("atk:c1", c.Cause!.Value.Key);   // the one that died, not the survivor
        Assert.Equal("gone", c.Cause.Value.Tag);
    }

    [Fact]
    public void AChangeInTheGuaranteedLossCountsWhileTheWorstCaseIsCapped()
    {
        // Beating Remnant caps the turn at 20: 15 certain + a 10 "if played" card reads 15–20. Block 5 takes the
        // certain part to 10 while the worst case stays 20; that is still a change.
        List<ForecastItem> Items() => new()
        {
            new("Slam", ForecastKind.Attack, 1, 15, true, false, source: "c1"),
            new("Offering", ForecastKind.SelfCard, 1, 10, blockable: false, conditional: true),
        };
        ForecastLedger At(int block) => ForecastLedger.Build(DamageForecast.Compute(
            new ForecastInputs(60, 80, block, 0, false, Items(), turnHpLossLimit: 20)), Me, Name);
        var before = At(0); var after = At(5);
        Assert.Equal((15, 20), (before.MinLoss, before.MaxLoss));
        Assert.Equal(20, after.MaxLoss);
        Assert.Equal(10, after.MinLoss);
        var t = new ForecastChangeTracker();
        t.Observe(before, 1, 0);
        var c = t.Observe(after, 1, 10);
        Assert.NotNull(c);
        Assert.Equal((15, 10), (c!.Value.OldLoss, c.Value.NewLoss));
        Assert.Equal(ForecastLedger.OwnBlockKey, c.Value.Cause!.Value.Key);
    }

    [Fact]
    public void AChangeWithoutANewRowNamesTheBiggestMoveTheSameWay()
    {
        var t = new ForecastChangeTracker();
        t.Observe(Ledger(5), 2, 0);
        var c = t.Observe(Ledger(9), 2, 10)!.Value;   // played a Defend: own Block 5 -> 9
        Assert.Equal((16, 12), (c.OldLoss, c.NewLoss));
        Assert.Equal(ForecastLedger.OwnBlockKey, c.Cause!.Value.Key);
        Assert.Equal("Your Block: 16 to 12", ForecastChangeTracker.Describe(c.Cause.Value, c, Me, Name));
        // An enemy's attack going up (Strength) is named as the attack row.
        var stronger = NobTurn();
        stronger[0] = new ForecastItem("Rush", ForecastKind.Attack, 1, 13, true, false, reductions: new[] { Tank(4) });
        var up = t.Observe(Ledger(9, items: stronger), 2, 20)!.Value;
        Assert.True(up.Delta > 0);
        Assert.Equal("atk:Rush", up.Cause!.Value.Key);   // no CombatId: the label stands in
        Assert.Equal("Rush's attack: 12 to 15", ForecastChangeTracker.Describe(up.Cause.Value, up, Me, Name));
    }
}
