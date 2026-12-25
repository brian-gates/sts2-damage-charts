using System.Linq;
using System.Collections.Generic;
using Xunit;
using STS2_DamageCharts.Tracking;

public class FightRoundsTests
{
    private static Hit Dealt(int round, int slot, string card, string target, long amount, string? icon = null) =>
        new(round, HitKind.Dealt, slot, card, null, slot, target, -1, amount, icon);

    private static Hit Taken(int round, int slot, string attacker, long amount, string? icon = null) =>
        new(round, HitKind.Taken, slot, attacker, null, -1, $"P{slot}", slot, amount, icon);

    [Fact]
    public void MergesRepeatedHitsOfOneDealerAbilityAndTargetPerRound()
    {
        var hits = new List<Hit>
        {
            Dealt(1, 0, "Shiv", "Nob", 4), Dealt(1, 0, "Shiv", "Nob", 4), Dealt(1, 1, "Bash", "Nob", 8),
            Dealt(1, 0, "Shiv", "Nob", 4), Taken(1, 1, "Nob", 14), Dealt(2, 0, "Shiv", "Nob", 4),
        };
        var v = FightRounds.Build(hits, 2);
        Assert.Equal(2, v.Rounds.Count);
        var r1 = v.Rounds[0];
        Assert.Equal(3, r1.Rows.Count);                 // Shiv x3, Bash, Nob's attack
        Assert.Equal("Shiv", r1.Rows[0].Ability);
        Assert.Equal(3, r1.Rows[0].Count);
        Assert.Equal(12, r1.Rows[0].Amount);
        Assert.Equal(new List<long> { 4, 4, 4 }, r1.Rows[0].Hits);
        Assert.Equal(20, r1.Dealt);
        Assert.Equal(14, r1.Taken);
        Assert.Single(v.Rounds[1].Rows);                // round 2 starts its own rows
    }

    [Fact]
    public void DifferentTargetsStaySeparateRows()
    {
        var v = FightRounds.Build(new List<Hit> { Dealt(1, 0, "Shiv", "Louse", 4), Dealt(1, 0, "Shiv", "Cultist", 4) }, 1);
        Assert.Equal(2, v.Rounds[0].Rows.Count);
        Assert.Equal("Louse", v.Rounds[0].Rows[0].TargetName);
    }

    [Fact]
    public void TakenRowsHaveTheAttackerAsWhoAndThePlayerAsTarget()
    {
        var v = FightRounds.Build(new List<Hit> { Taken(3, 1, "Gremlin Nob", 9), Taken(3, 1, "Poison", 3, "res://poison.tres") }, 2);
        var rows = v.Rounds[0].Rows;
        Assert.Equal(-1, rows[0].WhoSlot);
        Assert.Equal("Gremlin Nob", rows[0].WhoName);
        Assert.Null(rows[0].Ability);                   // a plain attack draws as the attack intent
        Assert.Equal(1, rows[0].TargetSlot);
        Assert.Equal("Poison", rows[1].Ability);        // a hit with its own art names its power
        Assert.Equal(12, v.Taken[1]);
        Assert.Equal(0, v.Taken[0]);
    }

    [Fact]
    public void TracksPlayerTotalsAndScales()
    {
        var hits = new List<Hit> { Dealt(1, 0, "A", "X", 10), Dealt(2, 1, "B", "X", 30), Dealt(2, 1, "B", "X", 30), Taken(2, 0, "X", 7) };
        var v = FightRounds.Build(hits, 2);
        Assert.Equal(new long[] { 10, 60 }, v.Dealt);
        Assert.Equal(60, v.MaxRowAmount);
        Assert.Equal(60, v.MaxRoundDealt);
        Assert.Equal(7, v.MaxRoundTaken);
        Assert.Equal(60, v.MaxPlayer);
        Assert.Equal(70, v.TotalDealt);
    }

    [Fact]
    public void KeepsOnlyTheFirstHitsButCountsThemAll()
    {
        var hits = new List<Hit>();
        for (int i = 0; i < FightRounds.HitsKept + 5; i++) hits.Add(Dealt(1, 0, "Shiv", "Nob", 2));
        var row = FightRounds.Build(hits, 1).Rounds[0].Rows[0];
        Assert.Equal(FightRounds.HitsKept + 5, row.Count);
        Assert.Equal(FightRounds.HitsKept, row.Hits.Count);
        Assert.Equal(2L * (FightRounds.HitsKept + 5), row.Amount);
    }

    [Fact]
    public void PotionsHaveNoAmountOrBarScale()
    {
        var p = new Hit(1, HitKind.Potion, 0, "Fire Potion", null, 0, "Nob", -1, -1);
        var v = FightRounds.Build(new List<Hit> { p }, 1);
        Assert.False(v.Rounds[0].Rows[0].HasAmount);
        Assert.Equal(0, v.Rounds[0].Rows[0].Amount);
        Assert.Equal(0, v.MaxRowAmount);
    }

    [Theory]
    [InlineData(14, 1, 1, 6, 6, "Rounds 7–12 of 14")]
    [InlineData(14, -1, 2, 12, 2, "Rounds 13–14 of 14")]
    [InlineData(14, 9, 2, 12, 2, "Rounds 13–14 of 14")]
    [InlineData(6, 0, 0, 0, 6, "Rounds 1–6 of 6")]
    [InlineData(7, -1, 1, 6, 1, "Round 7 of 7")]
    public void PagesBySixAndSaysWhereYouAre(int rounds, int page, int wantPage, int wantFirst, int wantCount, string label)
    {
        var p = FightRounds.Page(rounds, page);
        Assert.Equal(wantPage, p.Page);
        Assert.Equal(wantFirst, p.First);
        Assert.Equal(wantCount, p.Count);
        Assert.Equal(label, p.Label);
    }

    [Fact]
    public void EmptyFightHasOnePageWithNoRounds()
    {
        var p = FightRounds.Page(0, 3);
        Assert.Equal(0, p.Count);
        Assert.Equal(1, p.Pages);
    }

    [Theory]
    [InlineData(5, 7, 5, 0)]
    [InlineData(7, 7, 7, 0)]
    [InlineData(10, 7, 6, 4)]
    [InlineData(3, 0, 0, 3)]
    public void FitRowsSpendsTheLastLineOnMore(int rows, int cap, int shown, int more)
    {
        var (s, m) = FightRounds.FitRows(rows, cap);
        Assert.Equal(shown, s);
        Assert.Equal(more, m);
    }

    [Theory]
    [InlineData("Gremlin Nob", "GN")]
    [InlineData("Cultist", "C")]
    [InlineData("The Big Bad Wolf", "TB")]
    [InlineData("", "?")]
    public void EnemyInitials(string name, string want) => Assert.Equal(want, FightRounds.Initials(name));

    [Theory]
    [InlineData("HereŦi©™", "H")]
    [InlineData("  clownsh0es", "C")]
    [InlineData("™", "?")]
    public void PlayerInitial(string label, string want) => Assert.Equal(want, FightRounds.Initial(label));

    [Fact]
    public void ToChartRowsMatchesTheLiveChartRows()
    {
        var hits = new List<Hit>
        {
            Dealt(1, 0, "Shiv", "Nob", 4, "shiv.png"), Dealt(1, 0, "Shiv", "Nob", 4, "shiv.png"), Taken(1, 1, "Nob", 9),
            new(1, HitKind.Absorbed, 1, "Nob", null, -1, "Osty", 1, 5),   // a pet's loss is not the player's taken
            Dealt(3, 1, "Bash", "Nob", 8),
        };
        var rows = FightRounds.ToChartRows(hits, 2);
        Assert.Equal(new[] { 1, 2, 3 }, rows.Select(r => r.Round).ToArray());   // round 2 kept, empty
        Assert.Equal(8, rows[0].Dealt[0]);
        Assert.Equal(2, rows[0].DealtSegs[0].Count);
        Assert.Equal("shiv.png", rows[0].DealtSegs[0][0].Icon);
        Assert.Equal(9, rows[0].Taken[1]);
        Assert.Equal(0, rows[1].Dealt[0] + rows[1].Dealt[1]);
        Assert.Equal(8, rows[2].Dealt[1]);
        Assert.Empty(FightRounds.ToChartRows(new List<Hit>(), 1));
    }

    [Fact]
    public void RowDetailNamesWhoTargetAndEachHit()
    {
        var v = FightRounds.Build(new List<Hit> { Dealt(2, 0, "Shiv", "Nob", 10), Dealt(2, 0, "Shiv", "Nob", 10), Dealt(2, 0, "Shiv", "Nob", 10) }, 1);
        var d = FightRounds.RowDetail(v.Rounds[0].Rows[0], 2, s => "Brian");
        Assert.Equal("Shiv ×3", d.Title);
        Assert.Equal("Brian on Nob · Round 2", d.Players[0].Label);
        Assert.Equal(30, d.Players[0].DealtTotal);
        Assert.Equal(3, d.Players[0].Dealt.Count);
        Assert.Equal("Hit 1", d.Players[0].Dealt[0].Name);
    }

    [Fact]
    public void RowDetailForAnAttackOnAPlayer()
    {
        var v = FightRounds.Build(new List<Hit> { Taken(1, 0, "Cultist", 6) }, 1);
        var d = FightRounds.RowDetail(v.Rounds[0].Rows[0], 1, s => "Brian");
        Assert.Equal("Attack", d.Title);
        Assert.Equal("Cultist on Brian · Round 1", d.Players[0].Label);
        // An attack on a player is taken: only the taken side shows.
        Assert.Equal(6, d.Players[0].TakenTotal);
        Assert.Single(d.Players[0].Taken);
        Assert.False(d.ShowsDealt(d.Players[0]));
        Assert.True(d.ShowsTaken(d.Players[0]));
    }

    [Fact]
    public void RowDetailForADealtRowHidesTheTakenSide()
    {
        var v = FightRounds.Build(new List<Hit> { Dealt(1, 0, "Sky Shot", "Toadpole", 23) }, 1);
        var d = FightRounds.RowDetail(v.Rounds[0].Rows[0], 1, s => "The Fool");
        Assert.True(d.ShowsDealt(d.Players[0]));
        Assert.False(d.ShowsTaken(d.Players[0]));
        Assert.Equal("Dealt", d.Players[0].DealtLabel);
    }

    [Fact]
    public void RowDetailLabelsHealsAndCountsDroppedHits()
    {
        var hits = new List<Hit>();
        for (int i = 0; i < FightRounds.HitsKept + 1; i++)
            hits.Add(new Hit(1, HitKind.Healed, 0, "Reaper", null, 0, null, -1, 2));
        var d = FightRounds.RowDetail(FightRounds.Build(hits, 1).Rounds[0].Rows[0], 1, s => "Brian");
        Assert.Equal("Healed", d.Players[0].DealtLabel);
        Assert.Equal("Heal 1", d.Players[0].Dealt[0].Name);
        Assert.Equal("+ 1 more hit", d.Players[0].Dealt[^1].Name);
    }

    // A heal carries what healed (the mod stamps the relic / power / potion / card): its row is labelled with it, and
    // two sources in one round stay apart (the Mac test showed Burning Blood's +6 as a bare green +).
    [Fact]
    public void AHealRowIsLabelledWithItsSource()
    {
        const string blood = "res://images/relics/burning_blood.png";
        var hits = new List<Hit>
        {
            new(4, HitKind.Healed, 0, "Burning Blood", "RELIC.BURNING_BLOOD", -1, "The Ironclad", 0, 6, blood),
            new(4, HitKind.Healed, 0, "Blood Potion", "POTION.BLOOD_POTION", -1, "The Ironclad", 0, 10, "res://p.png"),
            new(4, HitKind.Healed, 0, null, null, -1, "The Ironclad", 0, 2),
        };
        var rows = FightRounds.Build(hits, 1).Rounds[0].Rows;
        Assert.Equal(3, rows.Count);
        Assert.Equal(("Burning Blood", blood, "RELIC.BURNING_BLOOD", 6L), (rows[0].Ability, rows[0].Icon, rows[0].AbilityId, rows[0].Amount));
        Assert.Equal("Burning Blood", FightRounds.RowDetail(rows[0], 4, _ => "The Ironclad").Title);
        Assert.Null(rows[2].Ability);   // unknown source: the generic heal
        Assert.Equal("Heal", FightRounds.RowDetail(rows[2], 4, _ => "The Ironclad").Title);
    }

    // A round's dealt bar is split by dealer so each part takes its player's class colour (C1).
    [Fact]
    public void ARoundsDealtIsSplitByDealer()
    {
        var v = FightRounds.Build(new List<Hit>
        {
            Dealt(1, 0, "Strike", "Nob", 6), Dealt(1, 2, "Zap", "Nob", 3), Dealt(1, 0, "Bash", "Nob", 8), Taken(1, 1, "Nob", 9),
            Dealt(2, 1, "Shiv", "Nob", 4),
        }, 3);
        Assert.Equal(new[] { (14L, 0), (3L, 2) }, v.Rounds[0].Dealers());
        Assert.Equal(new[] { (4L, 1) }, v.Rounds[1].Dealers());
        Assert.Equal(17L, v.Rounds[0].Dealt);
    }
}
