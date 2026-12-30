using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;
using STS2_DamageCharts.Ui;

// Static checks from docs/superpowers/specs/2026-12-22-design-guidelines.md: a scan of the mod's source.
//   C  colours are Design tokens: no colour literal outside Ui/Design*.cs.
//   T  font sizes are Design.Type roles; T1 every font-size helper floors at Small; T3 nothing shrinks text to fit.
//   R1 no "→" in drawn strings.   R3 icon sizes come from Design.Icon.   G1 spacing comes from Design.Space.
//   L1 one log renderer.          B6 one per-round chart (RoundChart).
// Files the redesign has converted are held to zero. Older views that still carry literals are on a ratchet: their
// count may only go down (Legacy below; lower a number when you clean a file). Each is listed with its rule ID in the
// guidelines' status section.
public class DesignRulesTests
{
    private static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "STS2_DamageCharts.csproj"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("repo root (STS2_DamageCharts.csproj) not found");
    }

    // The mod's own source: not the tests, build output or the token file.
    private static IEnumerable<string> Sources() =>
        Directory.EnumerateFiles(Root, "*.cs", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(Root, p).Replace('\\', '/'))
            .Where(p => !p.StartsWith("tests/") && !p.StartsWith("obj/") && !p.StartsWith("bin/") && !p.StartsWith("out/") && !p.StartsWith("dist/"))
            .OrderBy(p => p, StringComparer.Ordinal);

    private static string Code(string rel)
    {
        // Comments out (line comments only; the code base doesn't use block comments for prose), strings kept.
        var lines = File.ReadAllLines(Path.Combine(Root, rel));
        return string.Join("\n", lines.Select(StripComment));
    }

    private static string StripComment(string line)
    {
        bool inStr = false;
        for (int i = 0; i < line.Length - 1; i++)
        {
            char c = line[i];
            if (c == '"' && (i == 0 || line[i - 1] != '\\')) inStr = !inStr;
            else if (!inStr && c == '/' && line[i + 1] == '/') return line[..i];
        }
        return line;
    }

    private static int Count(string code, Regex re) => re.Matches(code).Count;

    // The redesign's surfaces and their layout code: held to zero literals.
    private static readonly string[] Converted =
    {
        "Charts/CombatLogView.cs", "Charts/CombatLogLayout.cs", "Charts/SummaryLayout.cs", "Charts/ScreenLayout.cs",
        "Charts/DamageDetailView.Screens.cs", "Charts/RoundChartPainter.cs", "Charts/RoundChart.cs", "Charts/LogPalette.cs",
        "Ui/UiTheme.cs", "Ui/ClassColors.cs", "Tracking/FightLog.cs", "Charts/DamageDetailView.cs",
        "Charts/LogRowPainter.cs", "Forecast/DamageForecastView.cs", "Forecast/ForecastLedgerView.cs", "Forecast/ForecastLayout.cs",
        "Forecast/ForecastLedger.cs", "Forecast/ForecastChange.cs", "Forecast/ForecastArt.cs",
    };

    private static readonly Regex ColorLiteral = new(
        @"new\s+(Godot\.)?Color\s*\(\s*(""|[0-9.]+f?\s*,)|new\s*\(\s*(""[0-9a-fA-F]{6,8}""|[0-9.]+f\s*,\s*[0-9.]+f\s*,)|Color\.(FromHtml|Color8)\s*\(|""#[0-9a-fA-F]{6}",
        RegexOptions.Compiled);

    // Older views still carrying colour literals (C1-C3): may only go down.
    // Older views still carrying colour literals (C1-C3): may only go down. Empty: every file uses Design tokens.
    private static readonly Dictionary<string, int> LegacyColors = new();

    // C2: every taken bar is striped. Bars are filled in Charts/ and Forecast/ only by setting a ColorRect's Color or
    // a StyleBox's BgColor; a fill that can be taken (any variable) must come from TakenFill.Paint, which stripes the
    // taken red (or uses the small-bar red), and no fill names the solid Taken token directly.
    private static readonly Regex FillAssign = new(@"(\.Color|\bBgColor)\s*=\s*(?<v>[^;}]+)", RegexOptions.Compiled);

    // The assigned value up to the first comma outside parentheses (object initializers list several).
    private static string FillValue(string v)
    {
        int depth = 0;
        for (int i = 0; i < v.Length; i++)
        {
            if (v[i] == '(') depth++;
            else if (v[i] == ')') depth--;
            else if (v[i] == ',' && depth == 0) return v[..i].Trim();
        }
        return v.Trim();
    }
    private static readonly Regex TokenFill = new(@"^(Design\.\w+|Design\.Alpha\(Design\.\w+,\s*[0-9.]+f\)|S[A-Z]\w*)$", RegexOptions.Compiled);
    private static readonly HashSet<string> FillExceptions = new()
    {
        "Forecast/DamageForecastView.cs: tex != null ? Design.Inset : c.Ring",   // the chip's class ring, not a bar
        "Forecast/DamageForecastView.cs: dies ? Design.TakenTile : Design.HpTrack",   // Osty's bar track (empty part), not a taken fill
    };

    [Fact]
    public void TakenBarsAreStriped()
    {
        var bad = new List<string>();
        foreach (var f in Sources().Where(p => p.StartsWith("Charts/") || p.StartsWith("Forecast/")))
        {
            var lines = Code(f).Split('\n');
            for (int i = 0; i < lines.Length; i++)
                foreach (Match m in FillAssign.Matches(lines[i]))
                {
                    string v = FillValue(m.Groups["v"].Value);
                    if (v.Contains("TakenFill.Paint(")) continue;
                    if (TokenFill.IsMatch(v) && !Regex.IsMatch(v, @"\bDesign\.Taken\b|\bSTaken\b|\bETaken\b")) continue;
                    // A variable painted a few lines up (the Box primitives: bg = TakenFill.Paint(...); ... BgColor = bg).
                    if (Regex.IsMatch(v, @"^\w+$") && lines.Skip(Math.Max(0, i - 15)).Take(Math.Min(i, 15))
                            .Any(l => Regex.IsMatch(l, $@"\b{v}\s*=\s*TakenFill\.Paint\("))) continue;
                    if (FillExceptions.Contains($"{f}: {v}")) continue;
                    bad.Add($"{f}:{i + 1}: {lines[i].Trim()}");
                }
        }
        Assert.True(bad.Count == 0, "C2: bar fills must go through TakenFill.Paint (taken is always striped)\n" + string.Join("\n", bad));
    }

    // C1: dealt is the dealer's class colour on every log surface (the Mac test of 7d49d9c showed log rows and round
    // headers in a fixed light blue while the totals above were salmon). In the log files the fixed Design.Dealt is
    // allowed only as ClassColor's fallback for a hit with no player behind it.
    [Fact]
    public void LogRowsDrawDealtInTheDealersClassColour()
    {
        var bad = new List<string>();
        foreach (var f in new[] { "Charts/CombatLogView.cs", "Charts/LogRowPainter.cs", "Forecast/ForecastLedgerView.cs" })
        {
            var lines = Code(f).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (!Regex.IsMatch(lines[i], @"\bDesign\.Dealt\b|\bHex\.Dealt\b|\bLogPalette\.Dealt\b")) continue;
                bool fallback = Regex.IsMatch(lines[i], @"palette\[.*\]\s*:\s*Design\.Dealt;");
                if (!fallback) bad.Add($"{f}:{i + 1}: {lines[i].Trim()}");
            }
        }
        Assert.True(bad.Count == 0, "C1: a log path draws dealt in a fixed colour instead of the dealer's class colour\n" + string.Join("\n", bad));
        // Every dealt bar in the log resolves its colour through ClassColor(palette, slot).
        string log = Code("Charts/CombatLogView.cs");
        Assert.Contains("ClassColor(palette, row.WhoSlot)", log);
        Assert.Contains("ClassColor(palette, slot)", log);
    }

    // C1 on the recap card and the fight sidebar: the DEALT tile is the player's class colour (Design.TileOf over the
    // palette entry); the other tiles keep their tokens (the 4K recap screenshot showed a fixed light-blue DEALT tile).
    [Fact]
    public void DealtTilesAreTheClassColour()
    {
        string screens = Code("Charts/DamageDetailView.Screens.cs"), view = Code("Charts/DamageDetailView.cs");
        Assert.Contains("i == 0 ? Design.TileOf(dealer) : STiles[i].Bg", screens);
        Assert.Contains("i == 0 ? dealer : STiles[i].Value", screens);
        Assert.Contains("palette[Math.Clamp(slot, 0, palette.Length - 1)] : Design.Dealt", screens);
        Assert.Contains("tile with { Bg = Design.TileOf(_sidebarDealer), Value = _sidebarDealer }", view);
        Assert.Contains("_sidebarDealer = color;", view);
        // Nothing else draws a tile straight from the fixed Dealt tokens.
        foreach (var (f, src) in new[] { ("Screens", screens), ("view", view) })
            foreach (Match m in Regex.Matches(src, @"Box\([^;]*(Design\.TileDealt|STiles\[0\]|ETiles\[0\])"))
                Assert.Fail($"{f}: a tile drawn in the fixed dealt colour: {m.Value}");
        Assert.Contains("(\"HEALED\", Design.TileHealed, Design.Healed)", screens);
        Assert.Contains("(\"SAVED\", Design.TileSaved, Design.Saved)", screens);
    }

    // P1: every panel (the in-combat panel and its two hover cards, the full chart, the summary, the takeover's panels,
    // the Share message) gets its frame from the one shared helper, PanelFrame: no game StyleBox, no hover-tip bevel,
    // no lifted nine-patch. The banned frame APIs are checked across the whole mod, not a list of views.
    [Fact]
    public void EveryPanelFrameComesFromPanelFrame()
    {
        var bad = new List<string>();
        var banned = new[]
        {
            @"\bMakePanel\(", @"\bRestylePanel\(", @"\bNativePanel(Shadow)?\(", @"\bHoverTipBox\(", @"\bEnsurePanelStyle\(",
            @"\bNinePatchRect\b", @"hover_tip\.png", @"\bEnsureFrame\(", @"\bLayoutFrame\(", @"\bMakeFramePanel\(",
        };
        foreach (var f in Sources().Where(p => p != "Ui/PanelFrame.cs"))
        {
            var lines = Code(f).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                foreach (var b in banned)
                    if (Regex.IsMatch(lines[i], b)) bad.Add($"{f}:{i + 1}: {lines[i].Trim()}");
                // A StyleBoxTexture is the game's scrollbar art only (GameAssets.ScrollTrackStyle / ScrollGrabberStyle),
                // never a panel's background.
                if (Regex.IsMatch(lines[i], @"new\s+StyleBoxTexture\b"))
                {
                    string? method = null;
                    for (int j = i; j >= 0 && method == null; j--)
                        if (Regex.Match(lines[j], @"static\s+StyleBoxTexture\?\s+(\w+)\(") is { Success: true } m) method = m.Groups[1].Value;
                    if (f != "Ui/GameAssets.cs" || method == null || !method.StartsWith("Scroll"))
                        bad.Add($"{f}:{i + 1}: a StyleBoxTexture outside the scrollbar art: {lines[i].Trim()}");
                }
            }
        }
        // Every framed view draws its frame with the helper.
        foreach (var f in new[]
                 {
                     "Forecast/DamageForecastView.cs", "Forecast/ForecastLedgerView.cs", "Charts/DamageChartView.cs",
                     "Charts/DamageTooltipView.cs", "Charts/DamageDetailView.cs", "Share/ShareButton.cs",
                 })
        {
            string c = Code(f);
            if (!c.Contains("PanelFrame.Make()") || !c.Contains("PanelFrame.Apply(")) bad.Add($"{f}: doesn't use PanelFrame");
        }
        // The forecast and its hover no longer style their own frame.
        foreach (var f in new[] { "Forecast/DamageForecastView.cs", "Forecast/ForecastLedgerView.cs" })
            if (Regex.IsMatch(Code(f), @"_bgStyle\.")) bad.Add($"{f}: styles its own frame");
        // The helper itself: the flat tokens.
        string h = Code("Ui/PanelFrame.cs");
        foreach (var t in new[] { "Design.Panel", "Design.Edge", "Design.Taken", "Design.Space.S" })
            if (!h.Contains(t)) bad.Add($"PanelFrame: {t}");
        Assert.True(bad.Count == 0, "P1: a panel frame not from PanelFrame\n" + string.Join("\n", bad));
    }

    // P1 for what sits inside a panel: the takeover's inner cards, tiles, highlights and the back button take their
    // corners from Design.Space (as PanelFrame does), not literal pixel radii.
    [Fact]
    public void InnerCardsTakeTheirCornersFromDesignSpace()
    {
        var bad = new List<string>();
        foreach (var f in new[] { "Charts/DamageDetailView.cs", "Charts/DamageDetailView.Screens.cs", "Charts/CombatLogView.cs" })
        {
            var lines = Code(f).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                // Box(ref boxCur, x, y, w, h, bg, border, borderW, radius...): a literal radius ("8f * k", "4f * u").
                var m = Regex.Match(lines[i], @"Box\(ref boxCur,.*,\s*(?<r>\d+(\.\d+)?f\s*\*\s*[ku])\s*(,\s*(true|false)\s*,\s*(true|false))?\);");
                if (m.Success) bad.Add($"{f}:{i + 1}: {lines[i].Trim()}");
                if (Regex.IsMatch(lines[i], @"SetCornerRadiusAll\(\d+\)")) bad.Add($"{f}:{i + 1}: {lines[i].Trim()}");
            }
        }
        Assert.True(bad.Count == 0, "P1: an inner card with a literal corner radius\n" + string.Join("\n", bad));
    }

    // The safe turn is a green heart (the game's top-bar heart, else a drawn one), never the words "0 safe".
    [Fact]
    public void TheSafeTurnIsAHeartNotText()
    {
        string v = Code("Forecast/DamageForecastView.cs");
        Assert.DoesNotContain("\"safe\"", v);
        Assert.Contains("ForecastLayout.ShowsHeart(", v);
        Assert.Contains("GameAssets.HeartIcon", v);
        Assert.Contains("if (heart) { _number.Visible = false; _unit.Visible = false; }", v);
    }

    // R2: rows use game art, never letter badges. The painter's badges draw no text at all, and the act chart's floor
    // labels are numbers (no "B" / "E").
    [Fact]
    public void BadgesHaveNoLetters()
    {
        string painter = Code("Charts/LogRowPainter.cs");
        foreach (var name in new[] { "PlayerBadge", "FoeBadge" })
        {
            int at = painter.IndexOf($"public static void {name}(", StringComparison.Ordinal);
            Assert.True(at >= 0, name);
            int end = painter.IndexOf("\n    }", at, StringComparison.Ordinal);
            Assert.DoesNotContain("cv.Text(", painter[at..end]);
        }
        Assert.DoesNotContain("FightKind.Boss => \"B\"", Code("Charts/DamageDetailView.Screens.cs"));
        Assert.DoesNotContain("Initial(", Code("Forecast/ForecastLedgerView.cs"));
    }

    [Fact]
    public void TheTakenStripeIsTheApprovedOne()
    {
        Assert.Equal(("ff5555", "5a1f22"), (Design.Hex.Taken, Design.Hex.TakenDark));
        Assert.Equal(3f, Design.Stripe.Width);
        // Too small for stripes under 6 px on the short side (scaled), and then the darker solid red, which is
        // neither the stripe red nor Ironclad's class red.
        Assert.True(Design.Stripe.Fits(40, 6, 1f));
        Assert.False(Design.Stripe.Fits(40, 5, 1f));
        Assert.False(Design.Stripe.Fits(5, 40, 1f));
        Assert.False(Design.Stripe.Fits(40, 10, 2f));
        Assert.True(Design.Stripe.Fits(40, 12, 2f));
        Assert.NotEqual(Design.Hex.Taken, Design.Hex.TakenSmall);
        Assert.True(LogPaletteContrast(Design.Hex.TakenSmall, "ec6a5e") > 1.3, "the small-bar red must differ from Ironclad's");
        // The shader carries no colour of its own: both stripe colours come from the tokens.
        string fill = Code("Ui/TakenFill.cs");
        Assert.Contains("Design.Taken)", fill);
        Assert.Contains("Design.TakenDark)", fill);
    }

    private static double LogPaletteContrast(string a, string b) => STS2_DamageCharts.Charts.LogPalette.Contrast(a, b);

    [Fact]
    public void ColoursAreDesignTokens()
    {
        var bad = new List<string>();
        foreach (var f in Sources())
        {
            if (f.StartsWith("Ui/Design")) continue;
            int n = Count(Code(f), ColorLiteral);
            int allowed = LegacyColors.TryGetValue(f, out var a) ? a : 0;
            if (n > allowed) bad.Add($"{f}: {n} colour literal(s), allowed {allowed}");
        }
        Assert.True(bad.Count == 0, "C: colours must come from Ui/Design.cs\n" + string.Join("\n", bad));
    }

    [Fact]
    public void TheLegacyRatchetIsTight()
    {
        // A cleaned file must lower its number here, so the ratchet keeps tracking what is left.
        foreach (var (f, allowed) in LegacyColors)
            Assert.True(Count(Code(f), ColorLiteral) == allowed, $"{f} now has {Count(Code(f), ColorLiteral)} colour literals: set LegacyColors to that");
    }

    [Fact]
    public void TheTokensAreTheGuidelinesValues()
    {
        Assert.Equal("fff6e2", Design.Hex.Ink);
        Assert.Equal("a9b8b8", Design.Hex.Muted);
        Assert.Equal("efc851", Design.Hex.Gold);
        Assert.Equal("ff5555", Design.Hex.Taken);
        Assert.Equal("ff8a80", Design.Hex.TakenText);
        Assert.Equal("7fc4ef", Design.Hex.Dealt);
        Assert.Equal("9fe39b", Design.Hex.Healed);
        Assert.Equal("a8d8ff", Design.Hex.Saved);
        Assert.Equal("12222a", Design.Hex.Panel);
        Assert.Equal("1d2f36", Design.Hex.Track);
        Assert.Equal("3b5560", Design.Hex.Edge);
        Assert.Equal((28, 16, 13, 12, 10), (Design.Type.Display, Design.Type.Title, Design.Type.Heading, Design.Type.Body, Design.Type.Small));
        Assert.Equal((16f, 20f, 28f), (Design.Icon.Small, Design.Icon.Medium, Design.Icon.Large));
        Assert.Equal((4f, 8f, 12f, 16f, 12f), (Design.Space.XS, Design.Space.S, Design.Space.M, Design.Space.L, Design.Space.PanelPad));
    }

    // C3: every text token reaches 4.5:1 on the panels text is drawn on.
    [Fact]
    public void TextTokensReachContrastOnThePanels()
    {
        static double Lum(string hex)
        {
            double Ch(int i) { double c = Convert.ToInt32(hex.Substring(i, 2), 16) / 255.0; return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
            return 0.2126 * Ch(0) + 0.7152 * Ch(2) + 0.0722 * Ch(4);
        }
        static double Ratio(string a, string b) { double x = Lum(a), y = Lum(b); return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05); }
        var text = new[] { ("Ink", Design.Hex.Ink), ("Muted", Design.Hex.Muted), ("Gold", Design.Hex.Gold), ("TakenText", Design.Hex.TakenText),
                           ("Dealt", Design.Hex.Dealt), ("Healed", Design.Hex.Healed), ("Saved", Design.Hex.Saved) };
        var panels = new[] { ("Panel", Design.Hex.Panel), ("Track", Design.Hex.Track), ("Raised", Design.Hex.Raised), ("Hover", Design.Hex.Hover),
                             ("Backdrop", Design.Hex.Backdrop), ("Button", Design.Hex.Button) };
        foreach (var (tn, t) in text)
            foreach (var (pn, bg) in panels)
                Assert.True(Ratio(t, bg) >= 4.5, $"C3: {tn} on {pn} is {Ratio(t, bg):0.00}:1");
    }

    // A literal font size passed to a label helper: `, 13, SInk` / `, 12, Design.Muted` / `Next(ref cur, 13, ...`.
    private static readonly Regex SizeLiteral = new(
        @"(,\s*[1-9]\d?\s*,\s*(S[A-Z]\w*|Design\.|UiTheme\.|LogPalette\.|palette\b|lc\b|num\b|bar\b))|Next\(ref \w+,\s*\d{1,2}\s*,|UiTheme\.Apply\([^,]+,\s*\d{1,2}\s*,",
        RegexOptions.Compiled);

    [Fact]
    public void FontSizesAreTypeRolesOnTheRedesignedSurfaces()
    {
        var bad = new List<string>();
        foreach (var f in Converted)
        {
            var lines = Code(f).Split('\n');
            for (int i = 0; i < lines.Length; i++)
                if (SizeLiteral.IsMatch(lines[i]) && !(f == "Charts/DamageDetailView.cs" && !InSummary(lines, i)))
                    bad.Add($"{f}:{i + 1}: {lines[i].Trim()}");
        }
        Assert.True(bad.Count == 0, "T: font sizes must be Design.Type roles\n" + string.Join("\n", bad));
    }

    // DamageDetailView.cs: the summary branch and its column renderers are redesigned; the classic sidebar isn't (T2,
    // listed in the guidelines' status).
    private static bool InSummary(string[] lines, int i)
    {
        for (int j = i; j >= 0; j--)
        {
            if (lines[j].Contains("----- Summary (S3)") || lines[j].Contains("private void RenderSourceColumn") || lines[j].Contains("private void RenderPotionRow")) return true;
            if (Regex.IsMatch(lines[j], @"^\s{4}(private|public|internal)\s") && !lines[j].Contains("RenderSourceColumn") && !lines[j].Contains("RenderPotionRow"))
                return false;
        }
        return false;
    }

    [Fact]
    public void TextIsNeverBelowSmallAndNeverShrunkToFit()
    {
        // T1: every font-size helper floors at Design.Type.Small.
        var floor = new Regex(@"static int F\([^)]*\)\s*=>\s*Math\.Max\((?<min>[^,]+),", RegexOptions.Compiled);
        foreach (var f in Sources())
            foreach (Match m in floor.Matches(Code(f)))
                Assert.True(m.Groups["min"].Value.Trim() == "Design.Type.Small", $"T1 {f}: F() floors at {m.Groups["min"].Value}");
        Assert.Contains("Math.Max(Design.Type.Small, (int)Math.Round(fontSize * _fontScale))", Code("Charts/DamageDetailView.cs"));
        // T3: no shrink-to-fit helper left; a label that doesn't fit is ellipsized (Next / Text with a width).
        foreach (var f in Sources())
            Assert.DoesNotMatch(new Regex(@"\bFit(Font)?Size\s*\("), Code(f));
    }

    // R1: no "→" in drawn strings. Hit.cs and LogText.cs build the stored log's plain-text lines (data for the run
    // history; nothing draws them since the round cards went).
    private static readonly string[] PlainTextData = { "Tracking/Hit.cs", "Tracking/LogText.cs" };

    [Fact]
    public void NoArrowsInDrawnText()
    {
        var bad = Sources().Where(f => !PlainTextData.Contains(f) && Code(f).Contains('→')).ToList();
        Assert.True(bad.Count == 0, "R1: \"→\" in drawn text: " + string.Join(", ", bad));
    }

    [Fact]
    public void IconSizesComeFromDesignIcon()
    {
        // R3: in the log and the summary, an icon's size is a Design.Icon size (times the scale), never a literal.
        foreach (var f in new[] { "Charts/CombatLogView.cs", "Charts/CombatLogLayout.cs", "Charts/SummaryLayout.cs" })
        {
            var code = Code(f);
            Assert.DoesNotMatch(new Regex(@"(icon|isz|Icon)\w*\s*=\s*\d+f\s*\*"), code);
            Assert.DoesNotMatch(new Regex(@"SetSize\(new Vector2\(\d"), code);
        }
        var dv = Code("Charts/DamageDetailView.cs");
        Assert.Contains("float icon = Design.Icon.Small * s", dv);
        Assert.Contains("IconFor(barW", Code("Charts/RoundChart.cs"));   // chart icons snap to 16 / 20 / 28
    }

    // G1: spacing in the log component and the layout code is Design.Space (times the scale). Allowed bare factors:
    // hairlines and halves (0.5, 1, 1.5, 2, 3) and alphas.
    private static readonly Regex SpacingLiteral = new(@"(?<![\w.])(?<n>\d+(\.\d+)?)f\s*\*\s*(k|s|u|sc)\b", RegexOptions.Compiled);
    private static readonly HashSet<string> Hairlines = new() { "0.5", "1", "1.5", "2", "3" };

    [Fact]
    public void SpacingComesFromDesignSpace()
    {
        var bad = new List<string>();
        foreach (var f in new[] { "Charts/CombatLogView.cs", "Charts/CombatLogLayout.cs", "Charts/SummaryLayout.cs" })
        {
            var lines = Code(f).Split('\n');
            for (int i = 0; i < lines.Length; i++)
                foreach (Match m in SpacingLiteral.Matches(lines[i]))
                    if (!Hairlines.Contains(m.Groups["n"].Value)) bad.Add($"{f}:{i + 1}: {m.Value}");
        }
        Assert.True(bad.Count == 0, "G1: spacing must come from Design.Space\n" + string.Join("\n", bad));
    }

    [Fact]
    public void OneLogRenderer()
    {
        // L1: the shared collapsible log (CombatLogView) is the only log renderer; the round cards are gone.
        var defs = Sources().Where(f => Regex.IsMatch(Code(f), @"void\s+RenderCombatLog\s*\(")).ToList();
        Assert.Equal(new[] { "Charts/CombatLogView.cs" }, defs);
        Assert.False(File.Exists(Path.Combine(Root, "Charts/RoundCards.cs")));
        foreach (var f in Sources())
            Assert.DoesNotMatch(new Regex(@"\b(RoundCards|RenderCards|RenderSummaryLog|CardItem)\b"), Code(f));
        // Every surface with a log calls it: the summary, the classic view and the fight screen.
        Assert.Equal(2, Regex.Matches(Code("Charts/DamageDetailView.cs"), @"RenderCombatLog\(").Count);
        Assert.Single(Regex.Matches(Code("Charts/DamageDetailView.Screens.cs"), @"RenderCombatLog\("));
    }

    [Fact]
    public void OnePerRoundChart()
    {
        // B6: per-round charts are built only by RoundChart (laid out) and RoundChartPainter (drawn).
        var builders = Sources().Where(f => Regex.IsMatch(Code(f), @"RoundChart\.Build\(")).ToList();
        Assert.Equal(new[] { "Charts/DamageChartView.cs", "Charts/DamageDetailView.Screens.cs" }, builders);
        foreach (var f in builders) Assert.Contains("RoundChartPainter.", Code(f));
        Assert.DoesNotMatch(new Regex(@"void\s+Render\w*RoundChart\w*\s*\("), string.Join("\n", Sources().Select(Code)));
    }
}
