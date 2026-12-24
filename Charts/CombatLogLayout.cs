using System;
using System.Collections.Generic;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Charts;

// Pure (unit-tested) column geometry of the shared combat log (rule L1: the C view, the end-of-combat summary and the
// fight screen all draw it with CombatLogView). Every row of a log uses the same columns, so all split bars share one
// centre line (B2) and the left-column icons line up (G4). Sizes are layout px (Design tokens) times k, the
// surface's scale; x is the log's left edge in screen px.
//
//   summary row:  [chevron][Round N] | taken room | dealt room | cards ... enemy hits | N lines
//   line row:       [who][ability][target] | taken room | dealt room |
internal readonly record struct LogColumns(
    float X, float W, float K, bool Wide,
    float ChevronX, float LabelX, float LabelW,
    float WhoX, float AbilityX, float TargetX, float LeftEnd,
    float Mid, float TakenRoom, float DealtRoom,
    float StripX, float StripEnd, float LinesX, float LinesW)
{
    public float Right => X + W;
    public float Gap => Design.Split.Gap * K;
    public float NumberSlot => Design.Split.NumberSlot * K;
    // A number's slot beside the centre line (B3): left of it for taken, right of it for dealt.
    public (float From, float To) TakenNumber => (Mid - Gap - NumberSlot, Mid - Gap);
    public (float From, float To) DealtNumber => (Mid + Gap, Mid + Gap + NumberSlot);
}

internal static class CombatLogLayout
{
    // The left column (layout px): room for the chevron and "Round 99", and for a line's three icons.
    public const float WideLeft = 140f, NarrowLeft = 84f;
    public const float LinesCol = 56f;          // "N lines", wide logs only
    public const float WideAt = 720f;           // log width (layout px) from which the wide columns apply
    public const float TakenShare = 150f / 410f; // the taken room's share of the two rooms (the mockup's 150 | 260)
    public const float AmountCharW = 0.6f;      // a digit's advance per px of font size, for fitting only

    public static LogColumns Columns(float x, float w, float k)
    {
        k = k > 0f ? k : 1f;
        float u = Math.Max(0f, w / k);
        bool wide = u >= WideAt;
        float pad = Design.Space.PanelPad, gap = Design.Space.M;
        float left = wide ? WideLeft : NarrowLeft;
        float lines = wide ? LinesCol : 0f;
        float minStrip = wide ? 200f : 120f;
        float room = Math.Max(0f, u - 2f * pad - left - 2f * gap - lines - (lines > 0f ? Design.Space.S : 0f));
        float zones = Math.Clamp(room - minStrip, wide ? 200f : 120f, wide ? 410f : 260f);
        zones = Math.Min(zones, room);
        float tz = zones * TakenShare, dz = zones - tz;

        float colL = pad;
        float chevron = colL, label = colL + Design.Icon.Small + Design.Space.XS;
        float who = colL + (wide ? Design.Space.L : Design.Space.XS);
        float iconGap = wide ? Design.Space.S : Design.Space.XS;
        float ability = who + Design.Icon.Medium + iconGap;
        float target = ability + Design.Icon.Medium + iconGap;
        float mid = colL + left + gap + tz;
        float stripX = mid + dz + gap;
        float linesX = u - pad - lines;
        float stripEnd = lines > 0f ? linesX - Design.Space.S : u - pad;
        return new LogColumns(x, w, k, wide,
            x + chevron * k, x + label * k, (left - Design.Icon.Small - Design.Space.XS) * k,
            x + who * k, x + ability * k, x + target * k, x + (colL + left) * k,
            x + mid * k, tz * k, dz * k,
            x + stripX * k, x + Math.Max(stripX, stripEnd) * k, x + linesX * k, lines * k);
    }

    // An enemy-hit group in a summary row: the intent sword, the target's face, the amount (Small type).
    public static float FoeHitWidth(long amount, float k) =>
        (Design.Icon.Small + Design.Space.XS + Design.Icon.Small + Design.Space.XS
         + amount.ToString().Length * Design.Type.Small * AmountCharW) * k;

    public static float CardStep(float k) => (Design.Icon.Medium + Design.Space.S) * k;

    // What a summary row's strip shows: enemy hits (right-aligned, up to half the strip) and cards (from the left,
    // in what is left; the last slot becomes "+N" when some don't fit). Returns how many of each and the hits' width.
    public static (int Foes, float FoesW, int Cards, bool More) FitStrip(LogColumns c, IReadOnlyList<long> foeAmounts, int cardCount)
    {
        float room = Math.Max(0f, c.StripEnd - c.StripX), k = c.K;
        int foes = 0;
        float foesW = 0f;
        foreach (var a in foeAmounts)
        {
            float w = FoeHitWidth(a, k) + (foes > 0 ? Design.Space.S * k : 0f);
            if (foesW + w > room * 0.5f) break;
            foesW += w; foes++;
        }
        float cardsRoom = room - foesW - (foes > 0 ? Design.Space.M * k : 0f);
        int fit = Math.Max(0, (int)((cardsRoom + Design.Space.S * k) / CardStep(k)));
        if (cardCount <= fit) return (foes, foesW, cardCount, false);
        return (foes, foesW, Math.Max(0, fit - 1), fit > 0);
    }
}
