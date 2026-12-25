using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

// The live views (the C view and the end-of-combat summary) render the tracker's current fight: each such render
// must hand the view this fight's meta first, or the outcome line and the log's fold key (L2) come from an older
// fight. Checked on the mod's source, since the wiring isn't pure code.
public class LiveFightWiringTests
{
    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "STS2_DamageCharts.csproj"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    [Fact]
    public void EveryLiveRenderSetsThisFightsMeta()
    {
        var lines = File.ReadAllLines(Path.Combine(Root(), "DamageChartsMod.cs"));
        int renders = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            if (!Regex.IsMatch(lines[i], @"_detail\.Render\(_tracker\.SourceSnapshot\(\)")) continue;
            renders++;
            bool set = false, icons = false;
            for (int j = Math.Max(0, i - 6); j < i; j++)
            {
                set |= lines[j].Contains("_detail.LiveFight = _fightMeta");
                icons |= lines[j].Contains("_detail.PlayerIcons = _playerIcons");
            }
            Assert.True(set, $"DamageChartsMod.cs:{i + 1}: a live render without _detail.LiveFight = _fightMeta just before it");
            // Without the class icons the log's who column falls back to a plain disc (the Mac test showed a "T" for
            // The Ironclad on every summary row before the summary set them).
            Assert.True(icons, $"DamageChartsMod.cs:{i + 1}: a live render without _detail.PlayerIcons = _playerIcons just before it");
        }
        Assert.True(renders >= 2, "expected the C view and the summary renders");
    }
}
