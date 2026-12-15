using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace STS2_DamageCharts.Forecast;

// Classifies resolved card text as costing the player HP. Pure (no Godot/game refs) so it is unit-tested.
//
// Only a clause whose subject is the player counts: an imperative at the start of the text or of a clause
// ("Lose 6 HP.", "Exhaust. Take 3 damage.", "..., if this is in your hand, lose 2 HP.") or an explicit
// "you take"/"you lose". Text where someone else takes the damage ("they take 9 damage", "All enemies take
// 5 damage", "it takes 4 damage") is not self-harm, nor is a trigger condition ("Whenever you lose HP, ...").
internal static class SelfHarmText
{
    // take/lose ... damage/HP/health within one sentence, where take/lose is either the first word of a
    // clause (text start, or after . ! ? ; : , or a line break) or follows "you" that isn't a
    // whenever/when/if/after/each time/every time condition. Group "n" spans the self clause up to the
    // damage/HP word; the amount is the first number in it.
    private const string Tail = @"(?<v>take|lose)\b(?<n>[^.!?;\n]{0,40}?)\b(?<u>damage|hp|health)\b";
    private static readonly Regex Rx = new(
        @"(?:^|[.!?;:,\n])\s*" + Tail
        + @"|(?<!\b(?:whenever|when|if|after|each\s+time|every\s+time)\s+)\byou\s+" + Tail,
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex NumRx = new(@"\d+");

    // True when the text has a self-harm clause; amount is the number in that clause (0 when it has none,
    // e.g. "lose HP equal to ..."; callers then fall back to the card's fields).
    public static bool TryMatch(string? desc, out int amount) => TryMatch(desc, out amount, out _);

    // blockable: "take N damage" is ordinary damage that Block absorbs; "lose N HP/health" bypasses Block.
    public static bool TryMatch(string? desc, out int amount, out bool blockable) =>
        TryMatch(desc, out amount, out blockable, out _);

    // maxHp: the clause costs Max HP ("Lose 2 Max HP."), not HP. Losing Max HP only costs HP that is above the new
    // maximum (see MaxHpCost), so callers must not count `amount` as HP lost.
    public static bool TryMatch(string? desc, out int amount, out bool blockable, out bool maxHp)
    {
        amount = 0;
        blockable = false;
        maxHp = false;
        if (string.IsNullOrEmpty(desc)) return false;
        var m = Rx.Match(desc);
        if (!m.Success) return false;
        string clause = m.Groups["n"].Value;
        var n = NumRx.Match(clause);
        if (n.Success && int.TryParse(n.Value, out int v)) amount = v;
        maxHp = MaxRx.IsMatch(clause);
        blockable = !maxHp
            && m.Groups["v"].Value.Equals("take", System.StringComparison.OrdinalIgnoreCase)
            && m.Groups["u"].Value.Equals("damage", System.StringComparison.OrdinalIgnoreCase);
        return true;
    }

    // "max" (or "maximum") directly before the HP/health word of the self clause.
    private static readonly Regex MaxRx = new(@"\bmax(?:imum)?\.?\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // The HP that losing `lost` Max HP costs at `hp` / `maxHp`: CreatureCmd.LoseMaxHp deals unblockable damage only
    // for the HP above the new maximum (hp - (maxHp - lost)), then sets the maximum. Below that, nothing.
    public static int MaxHpCost(int hp, int maxHp, int lost) => System.Math.Max(0, hp - (maxHp - System.Math.Max(lost, 0)));

    public static bool IsSelfHarm(string? desc) => TryMatch(desc, out _);

    private static readonly Regex TagRx = new(@"\[/?[a-z][^\]]*\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    // Directly after the self clause ("lose 1 HP" / "lose HP"): the count is per card in hand.
    private static readonly Regex PerCardRx = new(
        @"\G\s*(?:(?:for\s+(?:each|every)|per)\s+card|equal\s+to\s+the\s+number\s+of\s+cards)\s+in\s+your\s+hand\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // Whether the self-harm clause's number counts once per card in the player's hand: Regret's "lose 1 HP for each
    // card in your Hand", or "lose HP equal to the number of cards in your hand". The phrase must follow the self
    // clause directly, so "Lose 3 HP, then deal 2 damage for each card in your hand." is a flat 3. Tags are ignored.
    public static bool PerCardInHand(string? desc)
    {
        if (string.IsNullOrEmpty(desc)) return false;
        string plain = TagRx.Replace(desc, "");
        var m = Rx.Match(plain);
        return m.Success && PerCardRx.IsMatch(plain, m.Index + m.Length);
    }

    // The HP a per-card clause costs with `handSize` cards in hand; a clause without a number is 1 per card.
    public static int PerCardAmount(int perCard, int handSize) => System.Math.Max(perCard, 1) * System.Math.Max(handSize, 0);

    // A damaging power's damage this turn. A keyword DoT's (Constrict, Magic Bomb) Amount is its damage; its
    // static text may show a placeholder (Constrict's always says "take 1 damage"), so the text's number
    // (textBase, already mapped to its base value) only counts for powers found by text, or when there's no Amount.
    public static int PowerDamage(bool keyword, int amount, int textBase) =>
        keyword && amount > 0 ? amount : textBase > 0 ? textBase : amount;

    // The game's text shows each value's preview (DynamicVar.ShownValue), which applies modifiers such as the
    // player's own Weak. Damage the player takes from their own powers and cards isn't an attack, so it lands at the
    // value's base (DynamicVar.BaseValue). Returns the base of the one value the text is showing as `shown`; `shown`
    // itself when no value shows it, or when values that show it disagree on their base.
    public static int BaseAmount(int shown, IEnumerable<(decimal Shown, decimal Base)> values)
    {
        int? found = null;
        foreach (var (s, b) in values)
        {
            // A calculated value can carry no base of its own (0): that's no evidence of what the text shows.
            if (decimal.Truncate(s) != shown || b <= 0) continue;
            int baseAmount = (int)decimal.Round(b, System.MidpointRounding.AwayFromZero);
            if (found is int f && f != baseAmount) return shown;
            found = baseAmount;
        }
        return found ?? shown;
    }
}
