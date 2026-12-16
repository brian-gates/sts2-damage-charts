using Xunit;
using STS2_DamageCharts.Forecast;

public class SelfHarmTextTests
{
    [Theory]
    [InlineData("Lose 6 HP. Gain 2 Energy.", 6)]
    [InlineData("Take 3 damage.", 3)]
    [InlineData("Exhaust. Lose 4 HP.", 4)]
    [InlineData("Retain. Take 5 damage. Draw 2 cards.", 5)]
    [InlineData("At the end of your turn, if this is in your hand, lose 2 HP.", 2)]
    [InlineData("Deal 10 damage. You lose 3 HP.", 3)]
    [InlineData("Deal 12 damage to ALL enemies. Lose 2 HP.", 2)]
    public void PlayerIsSubject_IsSelfHarm_WithAmountFromSelfClause(string desc, int amount)
    {
        Assert.True(SelfHarmText.TryMatch(desc, out int n, out _, out _));
        Assert.Equal(amount, n);
    }

    [Theory]
    [InlineData("Retain. Whenever you apply a debuff to an enemy, they take 9 damage.")] // Sleight of Flesh
    [InlineData("Deal 8 damage. Enemies lose 2 Strength.")]
    [InlineData("All enemies take 5 damage.")]
    [InlineData("it takes 4 damage")]
    [InlineData("Apply 2 Vulnerable. The target takes 3 damage.")]
    [InlineData("A random enemy takes 7 damage.")]
    [InlineData("Whenever you lose HP, gain 2 Strength.")]
    [InlineData("If you take damage this turn, draw 1 card.")]
    [InlineData("Deal 6 damage.")]
    [InlineData("")]
    public void SomeoneElseOrConditionOnly_IsNotSelfHarm(string desc)
    {
        Assert.False(SelfHarmText.TryMatch(desc, out _, out _, out _));
    }

    [Fact]
    public void SelfClauseWithoutNumber_MatchesWithZeroAmount()
    {
        Assert.True(SelfHarmText.TryMatch("Lose HP equal to the number of cards in your hand.", out int n, out _, out _));
        Assert.Equal(0, n);
    }

    [Fact]
    public void AmountComesFromSelfClause_NotAnEarlierEnemyClause()
    {
        Assert.True(SelfHarmText.TryMatch("Enemies take 9 damage. Lose 2 HP.", out int n, out _, out _));
        Assert.Equal(2, n);
    }

    [Theory]
    [InlineData("Unplayable. At the end of your turn, if this is in your Hand, take 3 damage.", 3, true)]
    [InlineData("Take 3 damage.", 3, true)]
    [InlineData("Lose 6 HP. Gain 2 Energy.", 6, false)]
    [InlineData("At the end of your turn, if this is in your hand, lose 2 HP.", 2, false)]
    public void Blockable_TakeDamageYes_LoseHpNo(string desc, int amount, bool blockable)
    {
        Assert.True(SelfHarmText.TryMatch(desc, out int a, out bool b, out _));
        Assert.Equal(amount, a);
        Assert.Equal(blockable, b);
    }

    [Fact]
    public void Disintegration_IsBlockableSelfDamage()
    {
        Assert.True(SelfHarmText.TryMatch("At the end of your turn, take 6 damage.", out int a, out bool b, out _));
        Assert.Equal(6, a);
        Assert.True(b);
    }

    // The game's text shows a value's preview, which can include the player's Weak (6 x 0.75 = 4.5, shown as 4).
    // Damage the player deals themselves (Disintegration) isn't an attack, so it lands at the value's base.
    [Fact]
    public void ShownAmount_MapsBackToItsBaseValue() =>
        Assert.Equal(6, SelfHarmText.BaseAmount(4, new[] { (Shown: 4m, Base: 6m) }));

    [Fact]
    public void ShownAmount_PicksTheValueTheTextShows() =>
        Assert.Equal(6, SelfHarmText.BaseAmount(4, new[] { (Shown: 9m, Base: 12m), (Shown: 4m, Base: 6m) }));

    [Fact]
    public void ShownAmount_KeptWhenNoValueMatches() =>
        Assert.Equal(4, SelfHarmText.BaseAmount(4, new[] { (Shown: 9m, Base: 12m) }));

    [Fact]
    public void ShownAmount_KeptWhenMatchesDisagree() =>
        Assert.Equal(4, SelfHarmText.BaseAmount(4, new[] { (Shown: 4m, Base: 6m), (Shown: 4m, Base: 5m) }));

    [Fact]
    public void ShownAmount_UnchangedWithoutModifiers() =>
        Assert.Equal(6, SelfHarmText.BaseAmount(6, new[] { (Shown: 6m, Base: 6m) }));

    [Fact]
    public void ShownAmount_IgnoresValuesWithNoBase() =>
        Assert.Equal(4, SelfHarmText.BaseAmount(4, new[] { (Shown: 4m, Base: 0m) }));

    [Fact]
    public void ShownAmount_MatchesAFractionalPreviewByItsWholePart() =>
        Assert.Equal(6, SelfHarmText.BaseAmount(4, new[] { (Shown: 4.5m, Base: 6m) }));

    // Regret: the number is per card in hand, not the total.
    [Theory]
    [InlineData("At the end of your turn, if this is in your [gold]Hand[/gold], lose 1 HP for each card in your [gold]Hand[/gold].")]
    [InlineData("At the end of your turn, if this is in your hand, lose 1 HP for each card in your hand.")]
    [InlineData("Lose HP equal to the number of cards in your hand.")]
    [InlineData("Lose 2 HP per card in your hand.")]
    [InlineData("Lose 1 HP for every card in your [color=#ffd700]hand[/color].")]
    public void PerCardInHand_Yes(string desc) => Assert.True(SelfHarmText.PerCardInHand(desc));

    [Theory]
    [InlineData("At the end of your turn, if this is in your hand, lose 2 HP.")]
    [InlineData("Lose 3 HP. Draw 1 card for each card in your hand.")]   // the per-card part is another sentence
    [InlineData("Deal 2 damage for each card in your hand.")]            // not self-harm at all
    [InlineData("Lose 3 HP, then deal 2 damage for each card in your hand.")]
    [InlineData("Lose 3 HP and draw 1 card per card in your hand.")]
    [InlineData("")]
    public void PerCardInHand_No(string desc) => Assert.False(SelfHarmText.PerCardInHand(desc));

    [Theory]
    [InlineData(1, 5, 5)]    // Regret with 5 cards in hand (itself included)
    [InlineData(1, 1, 1)]    // Regret alone
    [InlineData(0, 4, 4)]    // "equal to the number of cards": no number in the clause, 1 per card
    [InlineData(2, 3, 6)]
    [InlineData(1, 0, 0)]
    public void HandScaledAmount(int perCard, int handSize, int expected) =>
        Assert.Equal(expected, SelfHarmText.PerCardAmount(perCard, handSize));

    // A power's static text can carry a placeholder number: Constrict's reads "take 1 damage" whatever its
    // stacks. A keyword DoT's Amount is its damage; the text's number only counts for powers found by text.
    [Theory]
    [InlineData(true, 3, 1, 3)]     // Constrict 3: Amount, not the text's 1
    [InlineData(true, 25, 20, 25)]  // Magic Bomb with a higher Amount than its text's 20
    [InlineData(true, 0, 20, 20)]   // keyword without a readable Amount: the text
    [InlineData(false, 1, 6, 6)]    // Disintegration (found by text): the text's base value
    [InlineData(false, 4, 0, 4)]    // text without a number: Amount
    public void PowerDamage_KeywordAmountBeatsText(bool keyword, int amount, int textBase, int expected) =>
        Assert.Equal(expected, SelfHarmText.PowerDamage(keyword, amount, textBase));

    [Theory]
    [InlineData("Gain 2 Energy. Draw 2 cards. Lose 2 Max HP.", 2)] // Brightest Flame
    [InlineData("Lose 3 Maximum HP. Gain 1 Strength.", 3)]
    [InlineData("Lose 2 [gold]Max[/gold] HP.", 2)]          // a tag between Max and HP
    [InlineData("Lose 2 [gold]Max HP[/gold].", 2)]
    public void MaxHpLoss_IsFlaggedAndUnblockable(string desc, int amount)
    {
        Assert.True(SelfHarmText.TryMatch(desc, out int a, out bool blockable, out bool maxHp));
        Assert.Equal(amount, a);
        Assert.True(maxHp);
        Assert.False(blockable);
    }

    [Fact]
    public void GainingMaxHpOrATriggerOnLosingIt_IsNotSelfHarm()
    {
        Assert.False(SelfHarmText.TryMatch("Gain 2 Max HP.", out _, out _, out _));
        Assert.False(SelfHarmText.TryMatch("Whenever you lose Max HP, gain 1 Strength.", out _, out _, out _));
    }

    [Fact]
    public void PlainHpLoss_IsNotMaxHp()
    {
        Assert.True(SelfHarmText.TryMatch("Lose 2 HP.", out _, out _, out bool maxHp));
        Assert.False(maxHp);
    }

    [Theory]
    [InlineData(76, 85, 2, 0)] // the reported case: 76/85 loses 2 Max HP -> 76/83, no HP lost
    [InlineData(85, 85, 2, 2)] // full HP: 85/85 -> 83/83
    [InlineData(84, 85, 2, 1)]
    [InlineData(83, 85, 2, 0)]
    [InlineData(85, 85, 0, 0)]
    public void MaxHpCost_IsOnlyTheHpAboveTheNewMaximum(int hp, int max, int lost, int cost) =>
        Assert.Equal(cost, SelfHarmText.MaxHpCost(hp, max, lost));

    [Theory]
    [InlineData("Take 50% more damage from enemies. Allies take X% less damage from enemies.")] // Tank
    [InlineData("At the start of your turn, lose 1 HP and gain 7 Block.")]                       // Crimson Mantle
    [InlineData("At the start of your turn, lose 1 HP. Whenever you lose HP on your turn, deal 6 damage to ALL enemies.")] // Inferno
    [InlineData("[gold]At the start of your turn[/gold], lose 1 HP.")]
    [InlineData("At the start of your next turn, lose 3 HP.")]
    [InlineData("Gain 3 Block. At the start of your turn, you lose 1 HP.")]  // skipped clause in a later sentence
    public void RatesAndStartOfTurnTriggers_AreNotSelfHarm(string desc) =>
        Assert.False(SelfHarmText.TryMatch(desc, out _, out _, out _));

    [Theory]
    [InlineData("Take 50% more damage from enemies. Lose 2 HP.", 2)]
    [InlineData("At the start of your turn, gain 3 Block. Lose 4 HP.", 4)]
    [InlineData("At the end of your turn, take 6 damage.", 6)]
    public void ALaterRealClause_StillCounts(string desc, int amount)
    {
        Assert.True(SelfHarmText.TryMatch(desc, out int a, out bool blockable, out bool maxHp));
        Assert.Equal(amount, a);
        Assert.False(maxHp);
        Assert.Equal(desc.Contains("take 6"), blockable);
    }

    [Fact]
    public void AShareOfHp_IsStillACost()   // only "N% more/less" is a rate
    {
        Assert.True(SelfHarmText.TryMatch("Lose 10% of your HP.", out int a, out _, out _));
        Assert.Equal(10, a);
    }

    [Fact]
    public void PerCardInHand_UsesTheRealClause() =>
        Assert.True(SelfHarmText.PerCardInHand("Take 50% more damage. Lose 1 HP for each card in your Hand."));

    // Insatiable Dominion: the plain text has no number; the tooltip ("take 5 damage") does, and Block absorbs it.
    [Fact]
    public void PowerWithoutNumber_TakesTheTooltipsClause()
    {
        Assert.True(SelfHarmText.TryMatchPower("At the end of your turn, take damage based on the turn count.",
            () => "At the end of your turn, take 5 damage and increase the damage by one.",
            out string text, out int a, out bool b, out bool m));
        Assert.Equal(5, a);
        Assert.True(b);
        Assert.False(m);
        Assert.Contains("end of your turn", text);
    }

    [Fact]
    public void PowerWithNumber_DoesNotReadTheTooltip()
    {
        Assert.True(SelfHarmText.TryMatchPower("At the end of your turn, take 6 damage.",
            () => throw new System.InvalidOperationException("tooltip read"), out _, out int a, out _, out _));
        Assert.Equal(6, a);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("At the end of your turn, take damage based on the turn count.")]
    public void PowerWithoutNumber_KeepsThePlainResultWhenTheTooltipHasNone(string? tooltip)
    {
        const string plain = "At the end of your turn, take damage based on the turn count.";
        Assert.True(SelfHarmText.TryMatchPower(plain, () => tooltip, out string text, out int a, out bool b, out _));
        Assert.Equal(0, a);
        Assert.True(b);
        Assert.Equal(plain, text);
    }

    [Fact]
    public void PowerWithoutSelfHarm_IsNotMatchedByItsTooltip() =>
        Assert.False(SelfHarmText.TryMatchPower("Whenever you lose HP, gain 1 Strength.",
            () => "Take 5 damage.", out _, out _, out _, out _));
}
