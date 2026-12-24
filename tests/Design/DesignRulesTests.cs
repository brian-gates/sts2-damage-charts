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
