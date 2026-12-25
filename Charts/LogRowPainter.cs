using System;
using System.Collections.Generic;
using Godot;
using STS2_DamageCharts.Ui;

namespace STS2_DamageCharts.Charts;

// The combat log's row drawing, shared by every log surface (the fight screen, the end-of-combat summary, the C view)
// and the forecast hover, which draws the coming enemy turn as a round of the log. Each surface hands it a canvas over
// its own node pools; geometry comes from CombatLogLayout (LogColumns), colours and sizes from Design.
internal enum LogTextRole { Body, Bold, Numeric }

internal interface ILogCanvas
{
    float K { get; }
    void Box(float x, float y, float w, float h, Color bg, Color border, float borderW, float radius, bool left = true, bool right = true);
    void Rect(float x, float y, float w, float h, Color c);
    void Icon(Texture2D tex, float x, float y, float w, float h, bool cover);
    // Draws a label at (x, y) and returns the text's own width. width > 0: the label box is that wide and the text is
    // aligned in it (so a right-aligned number ends at x + width whatever its length).
    float Text(string text, float x, float y, int size, Color color, LogTextRole role, float width = 0f,
               HorizontalAlignment align = HorizontalAlignment.Left);
    float LineHeight(int size);
}

internal static class LogRowPainter
{
    // A player's round badge: the class icon in a ring of the player's colour, else a plain disc in that colour.
    // Never a letter (R2): the colour still says who it is.
    public static void PlayerBadge(ILogCanvas cv, Texture2D? classIcon, Color color, float x, float y, float d)
    {
        if (classIcon != null)
        {
            float ring = Math.Max(1.5f, d * 0.09f);
            cv.Box(x, y, d, d, Design.Inset, color, ring, d * 0.5f);
            float inset = ring + d * 0.04f;
            cv.Icon(classIcon, x + inset, y + inset, d - 2f * inset, d - 2f * inset, cover: false);
            return;
        }
        cv.Box(x, y, d, d, color, default, 0f, d * 0.5f);
    }

    // An enemy's square badge: dark red with an HP-red edge, the fight's room art (or the intent sword) inside, else
    // empty. Never letters (R2).
    public static void FoeBadge(ILogCanvas cv, Texture2D? art, float x, float y, float d)
    {
        cv.Box(x, y, d, d, Design.FoeFill, Design.TakenText, 1f, d * 0.22f);
        if (art != null)
        {
            float inset = d * 0.1f;
            cv.Icon(art, x + inset, y + inset, d - 2f * inset, d - 2f * inset, cover: false);
        }
    }

    // The ability / source slot: its art (a card portrait cropped to cover, framed), else an empty button-coloured
    // square; "×N" on the corner when the row merges N hits.
    public static void Ability(ILogCanvas cv, Texture2D? tex, bool cover, int count, float x, float y, float d, Color? frame = null)
    {
        float k = cv.K;
        if (tex != null)
        {
            if (cover || frame != null) cv.Box(x - 1f, y - 1f, d + 2f, d + 2f, Design.Inset, frame ?? Design.Edge, 1f, Design.Space.XS * k);
            cv.Icon(tex, x, y, d, d, cover);
        }
        else cv.Box(x, y, d, d, Design.Button, frame ?? Design.Edge, 1f, Design.Space.XS * k);
        if (count > 1)
        {
            // Centred on the slot's corner: the text first (its width sizes the plate under it).
            float nh = cv.LineHeight(Design.Type.Small), ny = y + d - nh * 0.5f;
            float tw = cv.Text($"×{count}", x + d * 0.5f, ny, Design.Type.Small, Design.Ink, LogTextRole.Bold, d, HorizontalAlignment.Center);
            float nw = tw + Design.Space.XS * k;
            cv.Box(x + d - nw * 0.5f, ny, nw, nh, Design.Inset, default, 0f, Design.Space.XS * k);
        }
    }

    // The split bar every log row uses (B2, B3, B5): a centre line at c.Mid the row's height, the left value's number
    // Design.Split.Gap from the line and its bar growing outward from there, the right value mirrored. One
    // px-per-damage for both sides (FightLog.PxPerDamage); a bar never leaves its side's room.
    public static void Split(ILogCanvas cv, LogColumns c, float y, float rowH, float barH, long left, long right, float pxPer,
                             Color leftBar, Color leftNum, Color rightBar, Color rightNum, bool showZero = false,
                             string? leftText = null, string? rightText = null, LogTextRole role = LogTextRole.Numeric,
                             IReadOnlyList<(long Amount, Color Color)>? rightParts = null)
    {
        float mid = c.Mid, gap = c.Gap;
        float cy = y + rowH * 0.5f, ly = cy - cv.LineHeight(Design.Type.Body) * 0.5f, by = cy - barH * 0.5f;
        if (left > 0 || showZero || leftText != null)
        {
            // Right-aligned in the taken room so it ends Gap left of the line; the canvas returns the text's width.
            float room = Math.Max(1f, c.TakenRoom - gap);
            float w = cv.Text(leftText ?? left.ToString(), mid - gap - room, ly, Design.Type.Body, leftNum, role, room,
                HorizontalAlignment.Right);
            float bw = Math.Min(left * pxPer, Math.Max(0f, c.TakenRoom - w - 2f * gap));
            if (bw > 0f) cv.Box(mid - gap - w - gap - bw, by, bw, barH, leftBar, default, 0f, barH * 0.5f, right: false);
        }
        if (right > 0 || showZero || rightText != null)
        {
            float w = cv.Text(rightText ?? right.ToString(), mid + gap, ly, Design.Type.Body, rightNum, role);
            float bw = Math.Min(right * pxPer, Math.Max(0f, c.DealtRoom - w - 2f * gap));
            float bx = mid + gap + w + gap;
            if (bw > 0f && rightParts is { Count: > 1 })
            {
                // Split by dealer (a round where several players dealt): each part in its own colour, in order.
                long total = 0;
                foreach (var p in rightParts) total += Math.Max(0, p.Amount);
                for (int i = 0; i < rightParts.Count && total > 0; i++)
                {
                    float pw = bw * Math.Max(0, rightParts[i].Amount) / total;
                    bool last = i == rightParts.Count - 1;
                    if (pw > 0f) cv.Box(bx, by, pw, barH, rightParts[i].Color, default, 0f, barH * 0.5f, left: false, right: last);
                    bx += pw;
                }
            }
            else if (bw > 0f) cv.Box(bx, by, bw, barH, rightParts is { Count: 1 } ? rightParts[0].Color : rightBar, default, 0f,
                barH * 0.5f, left: false);
        }
        cv.Rect(mid - 0.5f, y, Math.Max(1f, cv.K), rowH, Design.Axis);
    }
}
