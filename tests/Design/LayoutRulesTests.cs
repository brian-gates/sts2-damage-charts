using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using STS2_DamageCharts.Charts;
using STS2_DamageCharts.Forecast;
using STS2_DamageCharts.Share;
using STS2_DamageCharts.Tracking;
using STS2_DamageCharts.Ui;

// Layout checks from docs/superpowers/specs/2026-12-22-design-guidelines.md, run on each surface's pure layout code
// at the three window sizes the guidelines name (and two ui_scale values):
//   G2 nothing overlaps; G3 everything is inside its panel and the window; T3 every text box has room for its line
//   (the label ellipsizes the rest); B2 / B3 split bars share one centre line with the numbers 5-6 px from it;
//   B4 one-sided lists start their bars at one x with the number left of the bar; R3 chart icons are 16 / 20 / 28.
public class LayoutRulesTests
{
    private const float Eps = 0.01f;

    public static IEnumerable<object[]> Windows()
    {
        foreach (var (w, h) in new[] { (1280f, 720f), (1920f, 1080f), (3840f, 2160f) })
            foreach (var ui in new[] { 1f, 1.5f })
                yield return new object[] { w, h, ui };
    }

    private static bool Overlaps(Box a, Box b) =>
        a.X < b.Right - Eps && b.X < a.Right - Eps && a.Y < b.Bottom - Eps && b.Y < a.Bottom - Eps;

    private static bool Inside(Box inner, Box outer) =>
        inner.X >= outer.X - Eps && inner.Y >= outer.Y - Eps && inner.Right <= outer.Right + Eps && inner.Bottom <= outer.Bottom + Eps;

    private static void NoOverlaps(string where, params (string Name, Box Box)[] boxes)
    {
        var live = boxes.Where(b => !b.Box.IsEmpty).ToArray();
        for (int i = 0; i < live.Length; i++)
            for (int j = i + 1; j < live.Length; j++)
                Assert.False(Overlaps(live[i].Box, live[j].Box), $"G2 {where}: {live[i].Name} {live[i].Box} overlaps {live[j].Name} {live[j].Box}");
    }

    private static void AllInside(string where, Box outer, params (string Name, Box Box)[] boxes)
    {
        foreach (var (name, b) in boxes)
            if (!b.IsEmpty) Assert.True(Inside(b, outer), $"G3 {where}: {name} {b} is outside {outer}");
    }

    // T3: a text box is at least one line of its type size tall and holds an ellipsis plus two characters.
    // The log header (title left, "Collapse all" button right, nothing between): both fit its width uncut. The title
    // gets half the width (CombatLogView); 0.6 em a character, as the other width checks.
    private static void LogHeaderFits(string where, float w, float k)
    {
        Assert.True(w * 0.5f >= "Combat log".Length * Design.Type.Heading * 0.6f * k - Eps, $"T3 {where}: the log title is cut off");
        float button = "Collapse all".Length * Design.Type.Body * 0.6f * k + 2f * Design.Space.M * k;
        Assert.True(w * 0.5f - Design.Space.S * k >= button - Eps, $"T3 {where}: Collapse all doesn't fit beside the title");
    }

    private static void TextRoom(string where, string name, Box b, int size, float scale)
    {
        float line = SummaryLayout.LineH(size) * scale;
        float minW = 3f * size * CombatLogLayout.AmountCharW * scale;
        Assert.True(b.H >= line - Eps, $"T3 {where}: {name} is {b.H} tall, under a {size} px line ({line})");
        Assert.True(b.W >= minW - Eps, $"T3 {where}: {name} is {b.W} wide, under {minW}");
    }

    // ===== S3: the end-of-combat summary =====

    public static IEnumerable<object[]> SummaryCases()
    {
        foreach (var w in Windows())
        {
            yield return new[] { w[0], w[1], w[2], 3, 2, false };       // solo, short fight
            yield return new[] { w[0], w[1], w[2], 0, 0, false };       // nothing dealt or taken
            yield return new[] { w[0], w[1], w[2], 25, 14, true };      // long fight, every row capped
        }
        // Small summaries (ui_scale below 1): the title row and the message have the least room.
        foreach (var (w, h) in new[] { (1280f, 720f), (1920f, 1080f), (3840f, 2160f) })
            foreach (var ui in new[] { 0.5f, 0.75f })
                yield return new object[] { w, h, ui, 25, 14, true };
    }

    // Share fight's message in the summary as the game places it: anchored on the panel, width panel - 2 pad, its
    // text wrapped (about half an em per character, 1.25 em lines) at the largest font that fits below the title row.
    private static Box SummaryMessage(SummaryPlan p, Box shareAt, float sc, string text, bool getApp)
    {
        float pad = 12f * sc;
        float mw = Math.Min(420f * sc, Math.Max(0f, p.Panel.W - 2f * pad));
        float minTop = shareAt.Bottom + pad;
        float room = p.Panel.Bottom - pad - minTop;
        float HeightAt(int fs)
        {
            float textW = mw - 2f * pad - (fs + pad);
            int perLine = Math.Max(1, (int)(textW / (fs * 0.5f)));
            int lines = (text.Length + perLine - 1) / perLine;
            return ShareLayout.MessageH(lines * fs * 1.25f, pad, getApp ? 42f * sc : 0f);
        }
        int fsMax = (int)Math.Round(20 * sc);
        int fs = ShareLayout.FitFont(room, fsMax, Math.Min(fsMax, Design.Type.Small), HeightAt);
        Assert.True(fs >= Math.Min(fsMax, Design.Type.Small));
        return ShareLayout.InPanel(p.Panel, mw, HeightAt(fs), pad, minTop);
    }

    [Theory]
    [MemberData(nameof(SummaryCases))]
    public void SummaryFitsTheWindowWithShareFightInside(float vw, float vh, float ui, int dealt, int taken, bool potions)
    {
        var p = SummaryLayout.Plan(vw, vh, ui, dealt, taken, potions);
        float s = p.Scale;
        string at = $"S3 {vw}x{vh} ui {ui}";
        var window = new Box(0, 0, vw, vh);
        AllInside(at, window, ("panel", p.Panel), ("frame", p.Frame));
        Assert.True(Inside(p.Panel, p.Frame), $"G3 {at}: the panel is outside its frame");

        // Share fight is an icon-only square in the title row, left of the close button (checked inside the panel
        // below); its message panel goes inside the panel below the title row, so neither ever covers the game's screen.
        float game = Math.Clamp(vh / 1080f, 0.75f, 2f);
        var shareAt = new Box(p.Panel.X + p.Share.X, p.Panel.Y + p.Share.Y, p.Share.W, p.Share.H);
        var closeAt = new Box(p.Panel.X + p.Close.X, p.Panel.Y + p.Close.Y, p.Close.W, p.Close.H);
        var message = SummaryMessage(p, shareAt, game, ShareAction.NeedAppText, getApp: true);
        Assert.True(message.Y >= shareAt.Bottom - Eps && message.Y >= closeAt.Bottom - Eps,
            $"{at}: Share fight's message {message} covers the title row (Share {shareAt}, close {closeAt})");
        Assert.True(Inside(message, p.Panel), $"{at}: Share fight's message {message} is outside the summary {p.Panel}");
        Assert.True(p.Share.W >= p.Close.W - Eps && p.Share.W >= SummaryLayout.MinShare * game - Eps, $"{at}: Share fight {p.Share.W} px is too small a target");
        Assert.True(p.Share.Y <= p.Close.CenterY && p.Close.CenterY <= p.Share.Bottom, $"{at}: Share fight isn't in the close button's row");
        Assert.True(p.Share.Right <= p.Close.X - Eps, $"{at}: Share fight isn't left of the close button");
        Assert.True(p.Title.Right <= p.Share.X - Eps, $"{at}: the title runs under Share fight");
        // Without Share fight the title gets its room, up to the close button.
        var bare = SummaryLayout.Plan(vw, vh, ui, dealt, taken, potions, share: false);
        Assert.True(bare.Share.IsEmpty && bare.Title.W > p.Title.W && bare.Title.Right <= bare.Close.X - Eps, $"{at}: without Share fight the title {bare.Title} doesn't widen");

        // Share fight's hover label: by the button, in the window, off the close button and the top bar.
        var tip = ShareLayout.PlaceTip(shareAt, closeAt, 130f * game, 38f * game, vw, vh, game);
        Assert.True(Inside(tip, window), $"{at}: Share fight's label {tip} leaves the window");
        Assert.False(tip.Intersects(closeAt) || tip.Intersects(shareAt), $"{at}: Share fight's label {tip} covers a button");
        Assert.False(tip.Intersects(new Box(0, 0, vw, SummaryLayout.BandTop(vh))), $"{at}: Share fight's label {tip} covers the top bar");

        // The game's own screen: the left third holds the player frames in multiplayer, the rewards list is centred,
        // the top bar runs along the top and the Proceed / Skip arrow fills the bottom right corner.
        var players = new Box(0, 0, vw * 0.3f, vh);
        var rewards = new Box(vw * 0.37f, vh * 0.2f, vw * 0.26f, vh * 0.6f);
        var topBar = new Box(0, 0, vw, vh * 0.08f);
        var proceed = new Box(vw * 0.82f, vh * 0.7f, vw * 0.18f, vh * 0.12f);
        // The game's build watermark (version, seed, MODDED, HASH) in the top-right corner (raava test of PR #98).
        var watermark = ForecastLayout.Watermark(vw, vh);
        foreach (var (what, box) in new[] { ("summary", p.Frame), ("Share fight", shareAt), ("Share fight's message", message) })
            foreach (var (name, game2) in new[] { ("the player frames", players), ("the rewards list", rewards), ("the top bar", topBar), ("the Proceed arrow", proceed), ("the game's watermark", watermark) })
                Assert.False(Overlaps(box, game2), $"{at}: the {what} {box} covers {name} {game2}");

        // Inside the panel (panel-local px).
        var panel = new Box(0, 0, p.Panel.W, p.Panel.H);
        int dealtLines = Math.Max(1, p.DealtShown) + (p.DealtMore ? 1 : 0), takenLines = Math.Max(1, p.TakenShown) + (p.TakenMore ? 1 : 0);
        var dealtHead = new Box(p.Dealt.X, p.HeadY, p.Dealt.W, SummaryLayout.LineH(Design.Type.Heading) * s);
        var takenHead = new Box(p.Taken.X, p.HeadY, p.Taken.W, SummaryLayout.LineH(Design.Type.Heading) * s);
        var dealtRows = new Box(p.Dealt.X, p.RowsTop, p.Dealt.W, dealtLines * p.RowH);
        var takenRows = new Box(p.Taken.X, p.RowsTop, p.Taken.W, takenLines * p.RowH);
        var logHead = new Box(p.Log.X, p.LogHeadY, p.Log.W, p.Log.Y - p.LogHeadY);
        var boxes = new[]
        {
            ("title", p.Title), ("close", p.Close), ("Share fight", p.Share), ("dealt heading", dealtHead), ("taken heading", takenHead),
            ("dealt rows", dealtRows), ("taken rows", takenRows), ("potions", p.Potions), ("log header", logHead), ("log", p.Log),
        };
        AllInside(at, panel, boxes);
        NoOverlaps(at, boxes);
        TextRoom(at, "title", p.Title, Design.Type.Title, s);
        TextRoom(at, "dealt heading", dealtHead, Design.Type.Heading, s);
        // The log always has room for the last round's summary and three lines, so opening it needs no scrolling.
        Assert.True(p.Log.H >= SummaryLayout.LogMinH * s - Eps, $"{at}: the log is {p.Log.H} tall, under {SummaryLayout.LogMinH * s}");
        Assert.True(logHead.H >= Design.Icon.Large * s - Eps, $"{at}: the log header has no room for its button");
        LogHeaderFits(at, logHead.W, s);
        Assert.True(p.DealtShown <= Math.Max(dealt, 0) && p.TakenShown <= Math.Max(taken, 0));
        if (dealt > 0) Assert.True(p.DealtShown + (p.DealtMore ? 1 : 0) >= 1);
    }

    [Theory]
    [MemberData(nameof(Windows))]
    public void SummaryColumnsAreOneSidedLists(float vw, float vh, float ui)
    {
        var p = SummaryLayout.Plan(vw, vh, ui, 12, 6, true);
        float s = p.Scale;
        string at = $"S3 {vw}x{vh} ui {ui}";
        foreach (var (name, c) in new[] { ("dealt", p.Dealt), ("taken", p.Taken) })
        {
            // B4: every row's bar starts at the column's BarX (one x for the column), the number right-aligned just left
            // of it, the gap the split bars' gap; icon | name | number | bar in order inside the column.
            Assert.True(c.IconX >= c.X - Eps && c.IconX + Design.Icon.Small * s <= c.NameX + Eps, $"{at} {name}: icon");
            Assert.True(c.NameX + c.NameW <= c.NumberX + Eps, $"{at} {name}: name runs into the number");
            Assert.Equal(Design.Split.Gap * s, c.BarX - (c.NumberX + c.NumberW), 3);
            Assert.True(c.BarW > 0f && c.BarX + c.BarW <= c.X + c.W + Eps, $"{at} {name}: bar leaves the column");
            TextRoom(at, name + " name", new Box(c.NameX, 0, c.NameW, p.RowH), Design.Type.Body, s);
            // R3: the row is tall enough for its 16 px icon.
            Assert.True(p.RowH >= Design.Icon.Small * s - Eps);
        }
        Assert.True(p.Dealt.X + p.Dealt.W <= p.Taken.X - Design.Space.S * s + Eps, $"{at}: the columns touch");
    }

    // ===== The shared combat log's columns (S2 classic, S3 summary, S4 fight screen) =====

    public static IEnumerable<object[]> LogWidths()
    {
        foreach (var w in Windows())
        {
            float vw = (float)w[0], vh = (float)w[1], ui = (float)w[2];
            var sum = SummaryLayout.Plan(vw, vh, ui, 8, 4, true);
            yield return new object[] { "S3 summary", sum.Log.X, sum.Log.W, sum.Scale };
            foreach (var players in new[] { 1, 4 })
            {
                var f = ScreenLayout.Fight(vw, vh, ui, players, false, true, true);
                yield return new object[] { $"S4 fight {players}p {vw}x{vh} ui {ui}", f.Log.X, f.Log.W, f.K };
            }
            var fr = ClassicLayout.Frame(vw, 1.5f * Math.Clamp(vh / 1080f, 0.75f, 2f) * ui);
            yield return new object[] { $"S2 classic {vw}x{vh} ui {ui}", fr.LogX, fr.LogW, fr.U / 1.5f };
        }
    }

    [Theory]
    [MemberData(nameof(LogWidths))]
    public void LogColumnsKeepOneCentreLineAndNeverOverlap(string at, float x, float w, float k)
    {
        var c = CombatLogLayout.Columns(x, w, k);
        // G3: every column inside the log.
        Assert.True(c.ChevronX >= x - Eps && c.StripEnd <= x + w + Eps, $"G3 {at}: columns leave the log");
        if (c.Wide) Assert.True(c.LinesX + c.LinesW <= x + w + Eps && c.StripEnd <= c.LinesX + Eps, $"G2 {at}: strip runs into 'N lines'");
        // G2: left column (chevron | label; who | ability | target icons), then the taken room, the centre line, the
        // dealt room, then the strip.
        Assert.True(c.ChevronX + Design.Icon.Small * k <= c.LabelX + Eps, $"G2 {at}: chevron / label");
        Assert.True(c.LabelX + c.LabelW <= c.LeftEnd + Eps, $"G2 {at}: label runs past the left column");
        Assert.True(c.WhoX + Design.Icon.Medium * k <= c.AbilityX + Eps && c.AbilityX + Design.Icon.Medium * k <= c.TargetX + Eps,
            $"G2 {at}: line icons overlap");
        Assert.True(c.TargetX + Design.Icon.Small * k <= c.LeftEnd + Eps, $"G2 {at}: target icon leaves the left column");
        Assert.True(c.LeftEnd <= c.Mid - c.TakenRoom + Eps, $"G2 {at}: the taken room starts inside the left column");
        Assert.True(c.Mid + c.DealtRoom <= c.StripX + Eps, $"G2 {at}: the dealt room runs into the strip");
        TextRoom(at, "round label", new Box(c.LabelX, 0, c.LabelW, FightLog.SummaryH * k), Design.Type.Body, k);

        // B2: one centre line, Mid, for the round summaries and the lines (both draw through SplitAt at c.Mid).
        // B3: numbers 5-6 px from it at ui_scale 1, each number slot inside its room.
        float gap = c.Gap / k;
        Assert.InRange(gap, 5f, 6f);
        Assert.Equal(c.Mid - c.Gap, c.TakenNumber.To, 3);
        Assert.Equal(c.Mid + c.Gap, c.DealtNumber.From, 3);
        Assert.True(c.TakenNumber.From >= c.Mid - c.TakenRoom - Eps, $"B3 {at}: taken number leaves its room");
        Assert.True(c.DealtNumber.To <= c.Mid + c.DealtRoom + Eps, $"B3 {at}: dealt number leaves its room");
        // B5 / B3: the bars have room beyond the number slots.
        Assert.True(c.TakenRoom > c.NumberSlot + c.Gap && c.DealtRoom > c.NumberSlot + c.Gap, $"{at}: no room for bars");
    }

    [Theory]
    [MemberData(nameof(LogWidths))]
    public void SummaryStripFitsItsCardsAndHits(string at, float x, float w, float k)
    {
        var c = CombatLogLayout.Columns(x, w, k);
        float room = c.StripEnd - c.StripX;
        var hitSets = new[] { new long[0], new long[] { 6 }, new long[] { 123, 45, 6789, 12, 999, 3 } };
        foreach (var hits in hitSets)
            for (int cards = 0; cards <= 24; cards++)
            {
                var (foes, foesW, shown, more) = CombatLogLayout.FitStrip(c, hits, cards);
                float cardsW = (shown + (more ? 1 : 0)) * CombatLogLayout.CardStep(k) - (shown + (more ? 1 : 0) > 0 ? Design.Space.S * k : 0f);
                float used = foesW + (foes > 0 && cardsW > 0f ? Design.Space.M * k : 0f) + cardsW;
                Assert.True(used <= room + Eps, $"G2 {at}: {foes} hits + {shown} cards{(more ? " + more" : "")} need {used} of {room}");
                Assert.True(shown + (more ? 1 : 0) <= cards || cards == 0);
                Assert.True(shown == cards || more || shown == 0);
            }
    }

    // ===== S2 / S4: the fight screen =====

    public static IEnumerable<object[]> FightCases()
    {
        foreach (var w in Windows())
            foreach (var players in new[] { 1, 2, 4 })
                foreach (var live in new[] { true, false })
                    yield return new[] { w[0], w[1], w[2], players, live };
    }

    [Theory]
    [MemberData(nameof(FightCases))]
    public void FightScreenFitsTheWindow(float vw, float vh, float ui, int players, bool live)
    {
        var p = ScreenLayout.Fight(vw, vh, ui, players, live, !live, !live);
        float k = p.K;
        string at = $"S4 {vw}x{vh} ui {ui} {players}p {(live ? "live" : "stored")}";
        var (back, _) = ScreenLayout.BackButton(vw, vh, ui);
        var boxes = new[]
        {
            ("back to recap", p.Back), ("previous fight", p.Prev), ("next fight", p.Next), ("title", p.Title), ("subtitle", p.Subtitle),
            ("totals", p.Totals), ("per-round chart", p.Chart), ("log header", p.LogHeader), ("log", p.Log), ("takeover back button", back),
        };
        AllInside(at, new Box(0, 0, vw, vh), boxes);
        NoOverlaps(at, boxes);
        TextRoom(at, "title", p.Title, Design.Type.Title, k);
        LogHeaderFits(at, p.LogHeader.W, k);
        TextRoom(at, "subtitle", p.Subtitle, Design.Type.Body, k);
        // The totals' rows fit their panel; the chart, when shown, ends above the back button.
        Assert.True(p.TotalsRowsY + players * p.TotalsPitch <= p.Totals.Bottom + Eps, $"G3 {at}: totals rows leave their panel");
        Assert.True(p.TotalsPitch >= (SummaryLayout.LineH(Design.Type.Body) + Design.Space.S) * k - Eps, $"T3 {at}: a totals row has no room for name and bar");
        if (!p.Chart.IsEmpty) Assert.True(p.Chart.Bottom <= back.Y + Eps);
        // The log has room for at least one round summary (L3: only the log scrolls).
        Assert.True(p.Log.H >= FightLog.SummaryH * k - Eps, $"{at}: the log has no room");
    }

    // A long fight: 40 rounds, every round open (expand all). The log shows whole items that fit its height, and
    // scrolling reaches the last one (L3). Checked at the summary's and the fight screen's log heights.
    [Theory]
    [MemberData(nameof(Windows))]
    public void LongFightScrollsWithinTheLog(float vw, float vh, float ui)
    {
        var hits = new List<Hit>();
        for (int r = 1; r <= 40; r++)
            for (int s = 0; s < 4; s++)
            {
                hits.Add(new Hit(r, HitKind.Dealt, s, $"Strike{s}", null, s, "Jaw Worm", -1, 6 + r));
                hits.Add(new Hit(r, HitKind.Taken, s, "Jaw Worm", null, -1, $"P{s}", s, 3 + r % 7));
            }
        var fv = FightRounds.Build(hits, 4);
        var items = FightLog.Items(fv.Rounds, _ => true, outcome: true);
        var sum = SummaryLayout.Plan(vw, vh, ui, 10, 5, true);
        var fight = ScreenLayout.Fight(vw, vh, ui, 4, false, true, true);
        foreach (var (name, viewH) in new[] { ("S3", sum.Log.H / sum.Scale), ("S4", fight.Log.H / fight.K) })
        {
            int last = FightLog.LastStart(items, viewH);
            Assert.Equal(last, FightLog.ClampFirst(items, int.MaxValue, viewH));
            for (int first = 0; first <= last; first += 7)
            {
                int n = FightLog.VisibleCount(items, first, viewH);
                Assert.True(n >= 1, $"{name}: nothing visible at {first}");
                Assert.True(FightLog.Height(items, first, first + n - 1) <= viewH + Eps, $"G3 {name}: items from {first} overflow the log");
            }
            int tail = FightLog.VisibleCount(items, last, viewH);
            Assert.Equal(items.Count, last + tail);
        }
    }

    // ===== S5: the run recap =====

    // C out of combat with no fight yet: the title row, one line in a panel where the cards go, and the act chart.
    [Theory]
    [MemberData(nameof(Windows))]
    public void TheEmptyRecapFitsTheWindow(float vw, float vh, float ui)
    {
        var (p, msg) = ScreenLayout.RecapEmpty(vw, vh, ui);
        string at = $"empty recap {vw}x{vh} ui {ui}";
        var window = new Box(0, 0, vw, vh);
        AllInside(at, window, ("title", p.Title), ("subtitle", p.Subtitle), ("panel", p.Cards[0]), ("chart", p.Chart));
        AllInside(at, p.Cards[0], ("message", msg));
        NoOverlaps(at, ("title", p.Title), ("subtitle", p.Subtitle), ("panel", p.Cards[0]), ("chart", p.Chart));
        Assert.False(p.Chart.Intersects(ScreenLayout.BackButton(vw, vh, ui).Rect), $"{at}: the chart covers the back button");
        // The line fits on one line at Body size (T3: nothing shrinks to fit).
        Assert.True(msg.W >= ScreenLayout.EmptyRecapLine.Length * Design.Type.Body * 0.6f * p.K - Eps,
            $"{at}: the empty line doesn't fit");
        Assert.True(p.Chart.H >= ScreenLayout.RecapChartMin * p.K - Eps, $"{at}: the chart is under its minimum");
    }

    // The recap card's potions row: icons (no label), "×N", and "+N" past the card's width; 0, 1 and many potions.
    [Theory]
    [MemberData(nameof(Windows))]
    public void RecapPotionIconsFitTheCard(float vw, float vh, float ui)
    {
        foreach (int players in new[] { 1, 4 })
        {
            var counts = Enumerable.Repeat(14, players).ToArray();
            float k = ScreenLayout.RecapK(vw, vh, ui, RecapRows.FitCards(players, counts, counts, true, 0f).Height);
            var fit = RecapRows.FitCards(players, counts, counts, true, ScreenLayout.RecapCardsRoom(vh, k));
            var card = ScreenLayout.Recap(vw, vh, ui, players, fit.Height * k, k).Cards[0];
            float inner = card.W - 2f * 14f * k;   // RenderPlayerCard's padding
            Assert.True(RecapRows.PotionsLine * k >= Design.Icon.Small * k - Eps, "the row holds an icon");
            foreach (int n in new[] { 0, 1, 3, 25 })
            {
                string at = $"recap potions {vw}x{vh} ui {ui} {players}p {n} potions";
                var (shown, more) = RecapRows.PotionFit(n, inner, k);
                float used = shown * RecapRows.PotionStep(k) - (shown > 0 ? Design.Space.S * k : 0f) + (more ? RecapRows.PotionMoreW(k) + Design.Space.S * k : 0f);
                Assert.True(used <= inner + Eps, $"{at}: {shown} icons{(more ? " and +N" : "")} take {used} of {inner}");
                if (n == 0) Assert.Equal((0, false), (shown, more));
                if (n == 1) Assert.Equal((1, false), (shown, more));
                if (more) Assert.True(shown >= 1 && shown < n, $"{at}: more without any shown");
                if (!more) Assert.Equal(n, shown);
            }
        }
    }

    [Theory]
    [MemberData(nameof(FightCases))]
    public void RecapFitsTheWindow(float vw, float vh, float ui, int players, bool _)
    {
        var counts = Enumerable.Repeat(14, players).ToArray();
        float k = ScreenLayout.RecapK(vw, vh, ui, RecapRows.FitCards(players, counts, counts, true, 0f).Height);
        Assert.True(k <= ScreenLayout.K(vw, vh, ui) + Eps);
        var fit = RecapRows.FitCards(players, counts, counts, true, ScreenLayout.RecapCardsRoom(vh, k));
        var p = ScreenLayout.Recap(vw, vh, ui, players, fit.Height * k, k);
        string at = $"S5 {vw}x{vh} ui {ui} {players}p";
        var (back, _) = ScreenLayout.BackButton(vw, vh, ui);
        var boxes = new List<(string, Box)> { ("title", p.Title), ("subtitle", p.Subtitle), ("chart", p.Chart), ("back button", back) };
        for (int i = 0; i < p.Cards.Length; i++) boxes.Add(($"card {i + 1}", p.Cards[i]));
        AllInside(at, new Box(0, 0, vw, vh), boxes.ToArray());
        NoOverlaps(at, boxes.ToArray());
        TextRoom(at, "title", p.Title, Design.Type.Title, k);
    }

    // ===== S5: the recap's act chart (one slot per floor of the act) =====

    public static IEnumerable<object[]> ActCases()
    {
        foreach (var w in Windows())
            foreach (var (floors, maxD, maxT) in new[] { (17, 40L, 15L), (17, 0L, 0L), (17, 300L, 120L), (15, 95L, 60L), (19, 12L, 400L) })
                yield return new object[] { w[0], w[1], w[2], floors, maxD, maxT };
    }

    [Theory]
    [MemberData(nameof(ActCases))]
    public void ActChartFitsItsPanel(float vw, float vh, float ui, int floors, long maxDealt, long maxTaken)
    {
        foreach (int players in new[] { 1, 4 })
        {
            var counts = Enumerable.Repeat(14, players).ToArray();
            float k = ScreenLayout.RecapK(vw, vh, ui, RecapRows.FitCards(players, counts, counts, true, 0f).Height);
            var fit = RecapRows.FitCards(players, counts, counts, true, ScreenLayout.RecapCardsRoom(vh, k));
            var chart = ScreenLayout.Recap(vw, vh, ui, players, fit.Height * k, k).Chart;
            var p = ScreenLayout.ActChart(chart, k, floors, maxDealt, maxTaken);
            string at = $"S5 act chart {vw}x{vh} ui {ui} {players}p {floors} floors {maxDealt}/{maxTaken}";

            AllInside(at, chart, ("title", p.Title), ("caption", p.Caption), ("plot", p.Plot), ("note", p.Note));
            NoOverlaps(at, ("title", p.Title), ("caption", p.Caption), ("plot", p.Plot), ("note", p.Note));
            TextRoom(at, "title", p.Title, Design.Type.Heading, k);
            TextRoom(at, "caption", p.Caption, Design.Type.Small, k);
            TextRoom(at, "note", p.Note, Design.Type.Small, k);
            Assert.True(p.Note.W >= ActChart.Note(true).Length * Design.Type.Small * 0.6f * k - Eps, $"T3 {at}: the legend is cut off");
            Assert.True(p.Caption.W >= "floor 17 of 17".Length * Design.Type.Small * 0.6f * k - Eps, $"T3 {at}: caption too narrow");

            // One slot per floor, all the same width whatever the number of fights, side by side across the plot.
            Assert.Equal(floors, p.Slots.Length);
            float w0 = p.Slots[0].W;
            Assert.True(w0 > 0f, $"{at}: empty slots");
            for (int i = 0; i < floors; i++)
            {
                Assert.Equal(w0, p.Slots[i].W, 3);
                AllInside(at, p.Plot, ($"slot {i + 1}", p.Slots[i]));
                AllInside(at, p.Slots[i], ($"ghost {i + 1}", p.Ghosts[i]));
                AllInside(at, chart, ($"label {i + 1}", p.Labels[i]));
                Assert.True(p.Labels[i].Y >= p.Plot.Bottom - Eps && p.Labels[i].Bottom <= p.Note.Y + Eps, $"G2 {at}: label {i + 1} leaves its row");
                Assert.True(Math.Abs(p.Ghosts[i].Bottom - p.LineY) < 0.01f, $"{at}: ghost {i + 1} doesn't stand on the line");
                if (i > 0) Assert.False(Overlaps(p.Slots[i - 1], p.Slots[i]), $"G2 {at}: slots {i} and {i + 1} overlap");
            }
            Assert.True(p.Slots[^1].Right <= p.Plot.Right + Eps && p.Slots[^1].Right >= p.Plot.Right - 1f, $"{at}: slots don't span the plot");
            Assert.True(p.LineY >= p.Plot.Y - Eps && p.LineY <= p.Plot.Bottom + Eps, $"{at}: centre line outside the plot");
            // One damage per pixel on both sides: the biggest bars end at the plot's edges.
            if (maxDealt + maxTaken > 0)
            {
                Assert.Equal(p.Plot.Y, (float)(p.LineY - maxDealt * p.PxPerDamage), 2);
                Assert.Equal(p.Plot.Bottom, (float)(p.LineY + maxTaken * p.PxPerDamage), 2);
            }
            // Floor numbers that aren't skipped fit two digits; skipped ones leave every LabelEvery-th.
            Assert.True(p.Labels[0].H >= SummaryLayout.LineH(Design.Type.Small) * k - Eps, $"T3 {at}: floor labels too short");
            Assert.True(p.Labels[0].W * p.LabelEvery + (p.LabelEvery - 1) * ScreenLayout.ActSlotGap * k >= 2f * Design.Type.Small * 0.6f * k - Eps,
                $"T3 {at}: labelled floors too close");
        }
    }

    // ===== S1 / S4: the per-round chart =====

    private static ChartRow Row(int round, int players, int dealt, int taken)
    {
        var segs = new List<DealtSeg>[players];
        var d = new int[players]; var t = new int[players];
        for (int s = 0; s < players; s++)
        {
            segs[s] = new List<DealtSeg> { new(dealt, "res://card.png", "Strike"), new(dealt / 3 + 1, "res://bash.png", "Bash"), new(2, null, "Thorns") };
            d[s] = segs[s].Sum(g => g.Amount);
            t[s] = taken;
        }
        return new ChartRow(round, d, t, segs);
    }

    [Theory]
    [MemberData(nameof(FightCases))]
    public void RoundChartStaysInItsPlotWithStandardIcons(float vw, float vh, float ui, int players, bool compact)
    {
        float sc = compact ? Math.Clamp(vh / 1080f, 0.75f, 2f) * ui : ScreenLayout.K(vw, vh, ui);
        float w = (compact ? 216f : ScreenLayout.SideW) * sc, h = (compact ? 92f : players > 1 ? 200f : 170f) * sc;
        var plot = RoundChart.PlotRect(w, h, sc, 6f * sc, 5f * sc, compact, legend: !compact && players > 1);
        var rows = Enumerable.Range(1, 12).Select(r => Row(r, players, 4 + r * 5, r % 3 == 0 ? 0 : 3 + r)).ToList();
        int cap = compact ? RoundChart.CompactMaxGroups : RoundChart.MaxGroups;
        var L = RoundChart.Build(rows, players, plot, sc, compact, rows.Count - cap, cap, cap);
        string at = $"S1 {vw}x{vh} ui {ui} {players}p {(compact ? "compact" : "full")}";
        var area = new ChartBox(0, 0, w, h);
        static bool In(ChartBox a, ChartBox b) => a.X >= b.X - Eps && a.Y >= b.Y - Eps && a.X + a.W <= b.X + b.W + Eps && a.Y + a.H <= b.Y + b.H + Eps;
        float[] sizes = { Design.Icon.Small * sc, Design.Icon.Medium * sc, Design.Icon.Large * sc };
        foreach (var s in L.Segs)
        {
            Assert.True(In(s.Bar, plot), $"G3 {at}: a dealt bar {s.Bar} leaves the plot {plot}");
            if (s.Icon == null) continue;
            Assert.True(In(s.IconBox, s.Bar), $"G3 {at}: an icon {s.IconBox} leaves its bar {s.Bar}");
            Assert.Contains(sizes, z => Math.Abs(z - s.IconBox.W) < 0.01f);
        }
        foreach (var t in L.Taken) Assert.True(In(t.Bar, plot), $"G3 {at}: a taken bar leaves the plot");
        foreach (var l in L.Labels) Assert.True(l.X >= area.X - Eps && l.X + l.W <= area.X + area.W + Eps && l.Y <= area.H, $"G3 {at}: round label outside");
        // G2: groups don't overlap each other.
        var groups = L.Cells.Select(c => c.Box).OrderBy(b => b.X).ToList();
        for (int i = 1; i < groups.Count; i++)
            Assert.True(groups[i].X >= groups[i - 1].X + groups[i - 1].W - Eps, $"G2 {at}: chart cells overlap");
    }

    // ===== S7: the incoming forecast (panel and hover) =====

    // Solo: a few attacks and Block; co-op: more rows (ally Tank, Lift, Hibernate) and a Changed line.
    public static IEnumerable<object[]> ForecastCases()
    {
        foreach (var w in Windows())
            foreach (var (inc, prev, coop) in new[] { (2, 1, false), (4, 5, true), (12, 12, true) })
                yield return new object[] { w[0], w[1], w[2], inc, prev, coop };
    }

    [Theory]
    [MemberData(nameof(Windows))]
    public void ForecastPanelFitsAndNothingOverlaps(float vw, float vh, float ui)
    {
        foreach (var (chip, revive) in new[] { (false, false), (true, false), (true, true) })
        {
            var p = ForecastLayout.Panel(vw, vh, ui, chip, revive);
            string at = $"forecast panel {vw}x{vh} ui {ui} chip {chip} revive {revive}";
            AllInside(at, p.Frame, ("number", p.Number), ("unit", p.Unit), ("bar", p.Bar), ("chip", p.Chip), ("revive", p.Revive));
            AllInside(at, p.Chip, ("chip text", p.ChipText), ("ring", p.ChipRing), ("art", p.ChipArt));
            NoOverlaps(at, ("number", p.Number), ("unit", p.Unit), ("bar", p.Bar), ("chip", p.Chip), ("revive", p.Revive));
            NoOverlaps(at, ("chip text", p.ChipText), ("ring", p.ChipRing), ("art", p.ChipArt));
            TextRoom(at, "number", p.Number, Design.Type.Display, p.Scale);
            TextRoom(at, "unit", p.Unit, Design.Type.Heading, p.Scale);
            if (chip) TextRoom(at, "chip text", p.ChipText, Design.Type.Body, p.Scale);
            if (revive) TextRoom(at, "revive", p.Revive, Design.Type.Small, p.Scale);
            if (chip) Assert.Equal(Design.Icon.Small * p.Scale, p.ChipRing.W, 3);
            // A range with "+?" fits the number box at Display size: "99–99 +?".
            Assert.True(p.Number.W >= 8 * ForecastLayout.Px(Design.Type.Display, p.Scale) * 0.6f - Eps, $"T3 {at}: number too narrow");
            var window = new Box(0, 0, vw, vh);
            foreach (var anchor in new Box?[] { null, new Box(vw * 0.2f, vh * 0.5f, 120, 200), new Box(vw - 60, vh - 80, 60, 80) })
                AllInside(at, window, ("placed", ForecastLayout.PlacePanel(p.Frame, anchor, null, vw, vh, p.Scale)));
        }
    }

    // The in-combat panel (option B): forecast + round chart in one frame, either section optional. combat_panel
    // "merged" is forecast + chart, "compact" the forecast alone (chart off); forecast off frames the chart alone.
    public static IEnumerable<object[]> CombatCases()
    {
        foreach (var w in Windows())
            foreach (var (f, c, players, rounds) in new[]
            {
                (true, true, 1, 1), (true, true, 1, 14), (true, true, 4, 3), (true, true, 4, 14),   // merged
                (false, true, 1, 6), (false, true, 4, 14),                                              // forecast off
                (true, false, 1, 0), (true, false, 4, 0),                                               // compact
            })
                yield return new object[] { w[0], w[1], w[2], f, c, players, rounds };
    }

    [Theory]
    [MemberData(nameof(CombatCases))]
    public void TheCombatPanelFitsAndKeepsItsSectionsApart(float vw, float vh, float ui, bool forecast, bool chart, int players, int rounds)
    {
        string at = $"combat panel {vw}x{vh} ui {ui} forecast {forecast} chart {chart} players {players} rounds {rounds}";
        var p = ForecastLayout.Combat(vw, vh, ui, forecast, chart, players);
        var frame = p.Frame;
        Assert.Equal((forecast, chart), (p.HasForecast, p.HasChart));
        var parts = new List<(string, Box)>();
        if (forecast) parts.AddRange(new[] { ("number", p.Number), ("unit", p.Unit), ("bar", p.Bar) });
        if (forecast && chart) parts.AddRange(new[] { ("range", p.Range), ("chip", p.Chip) });
        if (chart) parts.Add(("chart", p.Chart));
        AllInside(at, frame, parts.ToArray());
        NoOverlaps(at, parts.ToArray());
        if (chart) AllInside(at, p.Chart, ("plot", p.Plot));
        if (forecast)
        {
            if (chart)
            {
                AllInside(at, p.Chip, ("chip text", p.ChipText), ("ring", p.ChipRing), ("art", p.ChipArt));
                NoOverlaps(at, ("chip text", p.ChipText), ("ring", p.ChipRing), ("art", p.ChipArt));
                Assert.Equal(p.Range, p.Revive);   // a revive replaces the HP line, it never adds a row
            }
            else
            {
                // Compact: the number line and the HP bar, nothing else (the change and a revive are in the hover card).
                Assert.True(p.Range.IsEmpty && p.Chip.IsEmpty && p.Revive.IsEmpty, $"{at}: compact has only the number and the bar");
                float pad = Design.Space.PanelPad * p.Scale;
                Assert.True(Math.Abs(p.Frame.H - (pad + p.Number.H + Design.Space.S * p.Scale + p.Bar.H + pad)) < Eps, $"{at}: compact is two rows tall");
                // Wide enough for the widest number it shows (checked below for both modes) beside "safe", and no wider.
                var merged = ForecastLayout.Combat(vw, vh, ui, true, true, players);
                Assert.True(p.Frame.W < merged.Frame.W * 0.6f && p.Frame.W <= 208f * p.Scale, $"{at}: compact {p.Frame.W} isn't compact");
            }
            TextRoom(at, "number", p.Number, Design.Type.Display, p.Scale);
            // Both modes fit the widest loss, "−99–99", in the number's slot (the minus is part of the worst case).
            Assert.True(p.Number.W >= ForecastLayout.Px(Design.Type.Display, p.Scale) * 0.6f * ForecastLayout.CompactChars - Eps,
                $"{at}: no room for the widest loss");
            // The HP bar runs the panel's full inner width, under both sections.
            Assert.True(Math.Abs(p.Bar.W - (frame.W - 2f * Design.Space.PanelPad * p.Scale)) < Eps, $"{at}: the HP bar isn't full width");
            if (chart) Assert.True(p.Bar.Y >= p.Chart.Bottom - Eps && p.Bar.Y >= p.Chip.Bottom - Eps, $"{at}: the bar isn't under both");
        }
        if (chart)
        {
            Assert.True(p.Capacity >= 2, $"{at}: room for a past round and this round");
            Assert.True(p.Plot.W / p.Capacity >= ForecastLayout.GroupMin(players) * p.Scale - Eps, $"{at}: round columns too narrow");
            // The chart: the most recent rounds that fit, then this round with the forecast, all inside the plot.
            var rows = Enumerable.Range(1, rounds).Select(r => Row(r, players, 6 + r, 3 + r % 4)).ToList();
            var cc = RoundChart.BuildCombat(rows, players, new ChartBox(p.Plot.X, p.Plot.Y, p.Plot.W, p.Plot.H), p.LabelsY, p.Scale,
                p.Capacity, rounds + 1, forecast ? 9 : null, 0, RoundChart.ScaleFloor(80));
            var plot = new Box(p.Plot.X, p.Plot.Y, p.Plot.W, p.Plot.H + Eps * 10);
            foreach (var sg in cc.Bars.Segs) AllInside(at, plot, ("dealt", new Box(sg.Bar.X, sg.Bar.Y, sg.Bar.W, sg.Bar.H)));
            foreach (var t in cc.Bars.Taken) AllInside(at, plot, ("taken", new Box(t.Bar.X, t.Bar.Y, t.Bar.W, t.Bar.H)));
            if (cc.Ghost is { } g) AllInside(at, plot, ("forecast column", new Box(g.X, g.Y, g.W, g.H)));
            AllInside(at, plot, ("this round's column", new Box(cc.GhostCell.X, cc.GhostCell.Y, cc.GhostCell.W, cc.GhostCell.H)));
            int columns = cc.Bars.Cells.Select(c => c.Round).Distinct().Count() + 1;
            Assert.True(columns <= p.Capacity, $"{at}: {columns} columns for {p.Capacity}");
            if (forecast) Assert.Equal(rounds + 1, cc.GhostLabel!.Value.Round);
            if (rounds > p.Capacity) Assert.Equal(rounds, cc.Bars.Cells.Max(c => c.Round));   // the most recent kept
        }
        // Placed anywhere, never over the game's watermark, inside the window.
        var wm = ForecastLayout.Watermark(vw, vh);
        foreach (var hb in new Box?[] { null, new Box(vw - 220, vh * 0.04f, 200, 160), new Box(vw * 0.3f, vh * 0.5f, 160, 260) })
            foreach (var fr in new[] { (1f, 0f), (0.02f, 0.02f), (0.5f, 0.6f) })
            {
                var placed = ForecastLayout.PlaceDocked(frame.W, frame.H, hb, fr, vw, vh, p.Scale, 0.08f * vh);
                Assert.False(placed.Intersects(wm), $"{at}: placed {placed} over the watermark");
                AllInside(at, new Box(0, 0, vw, vh), ("placed", placed));
            }
    }

    // A safe turn: a green heart the number's cap height in the number's slot, in both modes; the slot doesn't move.
    [Theory]
    [MemberData(nameof(Windows))]
    public void TheSafeHeartSitsInTheNumbersSlot(float vw, float vh, float ui)
    {
        foreach (bool chart in new[] { true, false })
            foreach (int players in new[] { 1, 4 })
            {
                var p = ForecastLayout.Combat(vw, vh, ui, true, chart, players);
                string at = $"{vw}x{vh} ui {ui} chart {chart} {players}p";
                var h = ForecastLayout.Heart(p.Number, p.Scale);
                AllInside(at, p.Number, ("heart", h));
                Assert.Equal(ForecastLayout.Px(Design.Type.Display, p.Scale) * 0.7f, h.H, 3);
                Assert.Equal(h.W, h.H, 3);
                foreach (var (x, y) in ForecastLayout.HeartShape(h))
                    Assert.True(x >= h.X - Eps && x <= h.Right + Eps && y >= h.Y - Eps && y <= h.Bottom + Eps, $"{at}: the drawn heart leaves its box");
            }
    }

    // No layout shift (Brian, live): the panel and every section stay put whether a change chip, a revive, "safe" or a
    // lethal turn is showing, and whether the forecast column (ghost) is there. The plan takes none of those as input
    // (so the chip row and the HP line are always reserved), and the chart's columns don't move with the ghost.
    [Theory]
    [MemberData(nameof(Windows))]
    public void TheCombatPanelNeverShifts(float vw, float vh, float ui)
    {
        var combat = typeof(ForecastLayout).GetMethod(nameof(ForecastLayout.Combat))!;
        foreach (var prm in combat.GetParameters())
            Assert.DoesNotMatch("(?i)chip|revive|safe|lethal|ghost|round", prm.Name!);
        foreach (var (f, c) in new[] { (true, true), (true, false), (false, true) })
            foreach (int players in new[] { 1, 4 })
            {
                string at = $"{vw}x{vh} ui {ui} forecast {f} chart {c} players {players}";
                var p = ForecastLayout.Combat(vw, vh, ui, f, c, players);
                Assert.Equal(p, ForecastLayout.Combat(vw, vh, ui, f, c, players));
                if (f && c) Assert.True(p.Chip.H > 0f && p.Range.H > 0f, $"{at}: merged reserves the chip row and the HP line");
                // Compact: the bar sits right under the number line, whatever shows.
                if (f && !c) Assert.True(Math.Abs(p.Bar.Y - (p.Number.Bottom + Design.Space.S * p.Scale)) < Eps, $"{at}: something between the number and the bar");
                if (!c) continue;
                // The ghost on or off, before or after this round's first bar: every column in the same place.
                var past = Enumerable.Range(1, 20).Select(r => Row(r, players, 6 + r, 3 + r % 4)).ToList();
                var now = past.Append(Row(21, players, 9, 0)).ToList();
                var plot = new ChartBox(p.Plot.X, p.Plot.Y, p.Plot.W, p.Plot.H);
                var all = new[]
                {
                    RoundChart.BuildCombat(past, players, plot, p.LabelsY, p.Scale, p.Capacity, 21, 9, 0, 10),
                    RoundChart.BuildCombat(past, players, plot, p.LabelsY, p.Scale, p.Capacity, 21, null, 0, 10),
                    RoundChart.BuildCombat(now, players, plot, p.LabelsY, p.Scale, p.Capacity, 21, 9, 0, 10),
                    RoundChart.BuildCombat(now, players, plot, p.LabelsY, p.Scale, p.Capacity, 21, null, 0, 10),
                };
                var cols = all[0].Bars.Cells.Where(x => x.Round < 21).Select(x => (x.Round, x.Slot, x.Box.X)).ToList();
                foreach (var l in all)
                {
                    Assert.Equal(all[0].GhostCell, l.GhostCell);
                    Assert.Equal(cols, l.Bars.Cells.Where(x => x.Round < 21).Select(x => (x.Round, x.Slot, x.Box.X)).ToList());
                }
            }
    }

    // The game draws its build watermark (version, seed, MODDED, HASH: four small lines) in the top-right corner; the
    // docked panel must never cover it, wherever the player stands or the panel was saved (Mac test of 7d49d9c).
    [Theory]
    [MemberData(nameof(Windows))]
    public void ForecastPanelStaysOutOfTheGamesWatermark(float vw, float vh, float ui)
    {
        var wm = ForecastLayout.Watermark(vw, vh);
        var window = new Box(0, 0, vw, vh);
        Assert.True(wm.W >= 0.15f * vh && wm.H >= 0.15f * vh, "the reserved corner covers four lines under the top bar");
        foreach (bool chip in new[] { false, true })
        {
            var p = ForecastLayout.Panel(vw, vh, ui, chip, revive: false);
            float inset = 0.08f * vh;   // under the relic row
            var hitboxes = new Box?[]
            {
                null, new Box(vw * 0.25f, vh * 0.45f, 160, 260), new Box(vw - 200, vh * 0.05f, 180, 160),
                new Box(vw - p.Frame.W - 40, 0, 120, p.Frame.H), new Box(10, vh * 0.5f, 120, 200),
            };
            var fracs = new[] { (0.01f, 0.01f), (1f, 0f), (0.9f, 0.05f), (0.5f, 0.6f), (1f, 1f) };
            foreach (var hb in hitboxes)
                foreach (var f in fracs)
                {
                    var placed = ForecastLayout.PlaceDocked(p.Frame.W, p.Frame.H, hb, f, vw, vh, p.Scale, inset);
                    string at = $"forecast panel {vw}x{vh} ui {ui} chip {chip} hitbox {hb} frac {f}";
                    Assert.False(placed.Intersects(wm), $"{at}: {placed} covers the game's watermark {wm}");
                    AllInside(at, window, ("placed", placed));
                    Assert.True(placed.Y >= inset - Eps, $"{at}: over the relic row");
                }
        }
    }

    // A left click anywhere on the in-combat panel opens combat stats, merged and compact; outside it doesn't.
    [Theory]
    [MemberData(nameof(Windows))]
    public void AClickAnywhereOnThePanelOpensCombatStats(float vw, float vh, float ui)
    {
        foreach (int players in new[] { 1, 4 })
            foreach (var (f, c) in new[] { (true, true), (true, false), (false, true) })
            {
                var p = ForecastLayout.Combat(vw, vh, ui, f, c, players);
                string at = $"panel click {vw}x{vh} ui {ui} {players}p forecast {f} chart {c}";
                var parts = new[] { ("number", p.Number), ("unit", p.Unit), ("HP line", p.Range), ("chip", p.Chip),
                    ("bar", p.Bar), ("chart", p.Chart) };
                foreach (var (name, b) in parts)
                {
                    if (b.W <= 0f || b.H <= 0f) continue;
                    Assert.True(ForecastLayout.OpensStats(p, b.X + b.W * 0.5f, b.Y + b.H * 0.5f), $"{at}: a click on the {name} misses");
                    Assert.True(ForecastLayout.OpensStats(p, b.X, b.Y) && ForecastLayout.OpensStats(p, b.Right, b.Bottom), $"{at}: the {name}'s corners miss");
                }
                if (f) Assert.True(p.Number.W > 0f && p.Bar.W > 0f, $"{at}: no number or bar to click");
                Assert.True(ForecastLayout.OpensStats(p, p.Frame.X + 1f, p.Frame.Y + 1f), $"{at}: the padding misses");
                Assert.False(ForecastLayout.OpensStats(p, p.Frame.Right + 2f, p.Frame.Y + 2f), $"{at}: right of the panel hits");
                Assert.False(ForecastLayout.OpensStats(p, p.Frame.X + 2f, p.Frame.Bottom + 2f), $"{at}: below the panel hits");
            }
    }

    // Osty's row (Necrobinder): under the HP bar, inside the frame, badge | bar | text apart, the text slot wide enough for
    // "Osty −99" at least (the HP part drops in compact), the bar thick enough for stripes. Nothing above it moves.
    [Theory]
    [MemberData(nameof(Windows))]
    public void OstysRowFitsUnderTheHpBar(float vw, float vh, float ui)
    {
        foreach (var chart in new[] { true, false })
        {
            string at = $"osty row {vw}x{vh} ui {ui} chart {chart}";
            var without = ForecastLayout.Combat(vw, vh, ui, true, chart, 1);
            var p = ForecastLayout.Combat(vw, vh, ui, true, chart, 1, osty: true);
            Assert.False(p.Osty.IsEmpty, at);
            AllInside(at, p.Frame, ("osty", p.Osty), ("bar", p.Bar));
            AllInside(at, p.Osty, ("badge", p.OstyBadge), ("osty bar", p.OstyBar), ("text", p.OstyText));
            NoOverlaps(at, ("badge", p.OstyBadge), ("osty bar", p.OstyBar), ("text", p.OstyText), ("hp bar", p.Bar));
            Assert.True(p.Osty.Y >= p.Bar.Bottom - Eps, $"{at}: under the HP bar");
            Assert.True(p.OstyBar.W > 0f && Design.Stripe.Fits(p.OstyBar.W, p.OstyBar.H, p.Scale), $"{at}: his bar stripes");
            Assert.True(p.OstyBar.H <= p.Bar.H && p.OstyBar.W < p.Bar.W, $"{at}: his bar is the smaller one");
            // The longest short form the view falls back to (the badge names him): a range with a hidden intent.
            float need = "−99–99 +?".Length * ForecastLayout.Px(Design.Type.Body, p.Scale) * 0.6f;
            Assert.True(p.OstyText.W >= need - Eps, $"{at}: text {p.OstyText.W} < {need}");
            // Only the frame grows; every other section keeps its place.
            Assert.Equal(without with { Frame = p.Frame }, p with { Osty = default, OstyBadge = default, OstyBar = default, OstyText = default });
            Assert.True(p.Frame.H > without.Frame.H && p.Frame.H - without.Frame.H <= (Design.Icon.Small + 2f * Design.Space.XS) * p.Scale + Eps,
                $"{at}: grows by one small row");
        }
        // No forecast, no Osty row.
        Assert.True(ForecastLayout.Combat(vw, vh, ui, false, true, 1, osty: true).Osty.IsEmpty);
    }

    [Theory]
    [MemberData(nameof(Windows))]
    public void TheForecastHoverHoldsOstysRows(float vw, float vh, float ui)
    {
        foreach (var rows in new[] { 1, 3, 10 })
        {
            var p = ForecastLayout.Hover(vw, vh, ui, 3, 2, changed: true, osty: rows);
            string at = $"forecast hover osty {vw}x{vh} ui {ui} rows {rows}";
            AllInside(at, new Box(0, 0, vw, vh), ("placed", ForecastLayout.PlaceHover(p.Frame, vw * 0.5f, vh * 0.5f, vw, vh, p.Scale)));
            var parts = new List<(string, Box)> { ("total", p.Total), ("osty label", p.OstyLabel), ("osty total", p.OstyTotal),
                ("osty more", p.OstyMore), ("footer", p.Footer) };
            for (int i = 0; i < p.Osty!.Count; i++) parts.Add(($"osty {i}", p.Osty[i]));
            for (int i = 0; i < p.Incoming.Count; i++) parts.Add(($"incoming {i}", p.Incoming[i]));
            AllInside(at, p.Frame, parts.ToArray());
            NoOverlaps(at, parts.ToArray());
            Assert.True(p.OstyShown >= 1 && p.OstyShown <= rows, at);
            Assert.True(p.OstyLabel.Y >= p.Total.Bottom - Eps, $"{at}: under your total");
            TextRoom(at, "osty total label", p.OstyTotalLabel, Design.Type.Heading, p.Scale);
            TextRoom(at, "osty total HP", p.OstyTotalHp, Design.Type.Body, p.Scale);
        }
        var none = ForecastLayout.Hover(vw, vh, ui, 3, 2, changed: true);
        Assert.True(none.OstyLabel.IsEmpty && none.OstyTotal.IsEmpty && none.OstyShown == 0);
    }

    // The card's footer says how to open combat stats (and toggle the chart), on one line at Small size.
    [Theory]
    [MemberData(nameof(Windows))]
    public void TheForecastFooterHintFits(float vw, float vh, float ui)
    {
        var p = ForecastLayout.Hover(vw, vh, ui, 3, 2, changed: true);
        foreach (var (chart, compact) in new[] { (true, false), (true, true), (false, false) })
        {
            string hint = ForecastLayout.PanelHint(chart, compact);
            Assert.StartsWith(ForecastLayout.StatsHint, hint);
            float need = hint.Length * ForecastLayout.Px(Design.Type.Small, p.Scale) * 0.6f;
            Assert.True(p.Footer.W >= need - Eps, $"forecast hint {vw}x{vh} ui {ui} '{hint}': {need} in {p.Footer.W}");
            Assert.True(p.Footer.H >= ForecastLayout.Line(Design.Type.Small, p.Scale) - Eps);
            AllInside($"forecast hint {vw}x{vh} ui {ui}", p.Frame, ("footer", p.Footer));
        }
        Assert.Contains("Right-click: compact", ForecastLayout.PanelHint(true, false));
        Assert.Contains("Right-click: round chart", ForecastLayout.PanelHint(true, true));
        Assert.DoesNotContain("Right-click", ForecastLayout.PanelHint(false, false));
    }

    [Theory]
    [MemberData(nameof(ForecastCases))]
    public void ForecastHoverIsOneLogRoundInsideTheWindow(float vw, float vh, float ui, int incoming, int prevented, bool coop)
    {
        var p = ForecastLayout.Hover(vw, vh, ui, incoming, prevented, changed: coop);
        string at = $"forecast hover {vw}x{vh} ui {ui} rows {incoming}/{prevented}";
        var window = new Box(0, 0, vw, vh);
        foreach (var (mx, my) in new[] { (vw * 0.5f, vh * 0.5f), (vw - 4, vh - 4), (4f, 4f) })
            AllInside(at, window, ("placed", ForecastLayout.PlaceHover(p.Frame, mx, my, vw, vh, p.Scale)));
        Assert.True(p.Columns.Wide, $"{at}: the hover's log columns should be the wide ones");

        var parts = new List<(string, Box)>
        {
            ("title", p.Title), ("legend", p.Legend), ("changed", p.Changed), ("incoming label", p.IncomingLabel),
            ("incoming more", p.IncomingMore), ("prevented label", p.PreventedLabel), ("prevented more", p.PreventedMore), ("total", p.Total),
        };
        for (int i = 0; i < p.Incoming.Count; i++) parts.Add(($"incoming {i}", p.Incoming[i]));
        for (int i = 0; i < p.Prevented.Count; i++) parts.Add(($"prevented {i}", p.Prevented[i]));
        AllInside(at, p.Frame, parts.ToArray());
        NoOverlaps(at, parts.ToArray());
        if (coop)
        {
            AllInside(at, p.Changed, ("changed label", p.ChangedLabel), ("ring", p.ChangedRing), ("art", p.ChangedArt), ("text", p.ChangedText));
            NoOverlaps(at, ("changed label", p.ChangedLabel), ("ring", p.ChangedRing), ("art", p.ChangedArt), ("text", p.ChangedText));
            TextRoom(at, "changed text", p.ChangedText, Design.Type.Body, p.Scale);
        }
        TextRoom(at, "title", p.Title, Design.Type.Title, p.Scale);
        TextRoom(at, "legend", p.Legend, Design.Type.Small, p.Scale);
        TextRoom(at, "total label", p.TotalLabel, Design.Type.Heading, p.Scale);
        TextRoom(at, "total HP", p.TotalHp, Design.Type.Body, p.Scale);
        AllInside(at, p.Total, ("total label", p.TotalLabel), ("total HP", p.TotalHp));
        Assert.True(p.TotalLabel.Right <= p.Columns.Mid - p.Columns.TakenRoom + Eps, $"G2 {at}: 'You lose' runs into the split");

        // Every row is a combat-log line: icons in the left column, the note right of the dealt room, inside the row.
        foreach (var row in p.Incoming.Concat(p.Prevented))
        {
            var note = p.Note(row);
            float med = Design.Icon.Medium * p.Scale;
            var who = new Box(p.Columns.WhoX, row.Y, med, med);
            var target = new Box(p.Columns.TargetX, row.Y, Design.Icon.Small * p.Scale, Design.Icon.Small * p.Scale);
            AllInside(at, row, ("who", who), ("target", target), ("note", note));
            Assert.True(target.Right <= p.Columns.LeftEnd + Eps, $"G2 {at}: icons run into the split");
            Assert.True(note.X >= p.Columns.Mid + p.Columns.DealtRoom - Eps, $"G2 {at}: the note overlaps the split");
            Assert.True(row.H >= ForecastLayout.Line(Design.Type.Body, p.Scale) + ForecastLayout.Line(Design.Type.Small, p.Scale) * 0.9f,
                $"T3 {at}: a row can't hold its label over its tag");
            TextRoom(at, "note", note with { H = ForecastLayout.Line(Design.Type.Body, p.Scale) }, Design.Type.Body, p.Scale);
        }
        Assert.Equal(incoming > p.IncomingShown, !p.IncomingMore.IsEmpty);
        Assert.Equal(prevented > p.PreventedShown, !p.PreventedMore.IsEmpty);
    }
}
