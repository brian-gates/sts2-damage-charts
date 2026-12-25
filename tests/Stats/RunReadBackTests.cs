using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;
using STS2_DamageCharts.Stats;
using STS2_DamageCharts.Tracking;

// After Continue the recap is rebuilt from the runs file (RunStatsFile.ReadBack / Seed): what the file keeps comes back
// on the same player slots, the run floor is placed in its act, and floors before the first recorded fight are the
// only "no data" ones.
public class RunReadBackTests
{
    private const string A = "76561198000000001", B = "76561198000000002", Run = "ba18b6e0404293b2";

    private static PlayerSources P(long dealt, long taken, string card, string foe, long heal = 0)
    {
        var ps = new PlayerSources { HealTotal = heal, BlockTotal = 5 };
        ps.Dealt.Add(new SourceEntry(card, dealt, "res://x.png", 2, "CARD." + card.ToUpperInvariant()));
        ps.DealtTotal = dealt;
        if (taken > 0) { ps.Taken.Add(new SourceEntry(foe, taken, null, 1)); ps.TakenTotal = taken; }
        ps.Potions.Add(new SourceEntry("Fire Potion", 2, null));
        return ps;
    }

    private static List<JsonObject> File(params (int Floor, FightKind Kind, string Name, long Dealt)[] fights)
    {
        var list = new List<JsonObject>();
        foreach (var f in fights)
        {
            var meta = new FightMeta { Floor = f.Floor, Kind = f.Kind, Rounds = 3, Name = f.Name };
            var hits = new List<Hit>
            {
                new(1, HitKind.Dealt, 0, "Strike", "CARD.STRIKE", 0, f.Name, -1, f.Dealt),
                new(1, HitKind.Taken, 1, f.Name, null, -1, "P1", 1, 7),
                new(2, HitKind.Dealt, 1, null, null, 0, f.Name, -1, 0),   // a ref source: another player
                new(3, HitKind.Healed, 0, "Burning Blood", "RELIC.BURNING_BLOOD", -1, "P0", 0, 6),
            };
            var fight = RunStatsFile.BuildFight(meta, new[] { P(f.Dealt, 0, "Strike", f.Name, heal: 6), P(4, 7, "Zap", f.Name) },
                new[] { A, B }, hits);
            RunStatsFile.Upsert(list, fight, 0);
        }
        // Through the real text, as the mod reads it.
        string text = RunStatsFile.Serialize(Run, A, "1.7.0", 1, list);
        return RunStatsFile.ParseFights(text, Run)!;
    }

    [Fact]
    public void AFightComesBackOnTheSamePlayerSlots()
    {
        var back = RunStatsFile.ReadBack(File((3, FightKind.Elite, "Gremlin Nob", 40)), new[] { A, B });
        var f = Assert.Single(back);
        Assert.Equal((3, FightKind.Elite, "Gremlin Nob", 3), (f.Meta.Floor, f.Meta.Kind, f.Meta.Name, f.Meta.Rounds));
        Assert.Equal((40L, 6L, 5L), (f.PerPlayer[0]!.DealtTotal, f.PerPlayer[0]!.HealTotal, f.PerPlayer[0]!.BlockTotal));
        Assert.Equal(("Strike", "CARD.STRIKE", 2), (f.PerPlayer[0]!.Dealt[0].Name, f.PerPlayer[0]!.Dealt[0].Id, f.PerPlayer[0]!.Dealt[0].Hits));
        Assert.Equal(("Fire Potion", 2L), (f.PerPlayer[0]!.Potions[0].Name, f.PerPlayer[0]!.Potions[0].Total));
        Assert.Equal(7L, f.PerPlayer[1]!.TakenTotal);
        Assert.True(f.HasLog);
        Assert.Equal(4, f.Hits.Count);
        Assert.Equal(new Hit(1, HitKind.Dealt, 0, "Strike", "CARD.STRIKE", 0, "Gremlin Nob", -1, 40), f.Hits[0]);
        Assert.Equal(new Hit(1, HitKind.Taken, 1, "Gremlin Nob", null, -1, null, 1, 7), f.Hits[1]);
        Assert.Equal((1, 0), (f.Hits[2].Slot, f.Hits[2].SourceSlot));   // the ref to the other player
        Assert.Equal(("Burning Blood", 0, 6L), (f.Hits[3].Source, f.Hits[3].TargetSlot, f.Hits[3].Amount));
    }

    [Fact]
    public void PlayersAreMatchedBySteamIdNotFileOrder()
    {
        var back = RunStatsFile.ReadBack(File((3, FightKind.Normal, "Louse", 40)), new[] { B, A });
        Assert.Equal(40L, back[0].PerPlayer[1]!.DealtTotal);
        Assert.Equal(0, back[0].Hits[1].Slot);   // B's taken hit, now slot 0
        // Nobody of this run in the file: nothing read.
        Assert.Empty(RunStatsFile.ReadBack(File((3, FightKind.Normal, "Louse", 40)), new[] { "76561198000000009" }));
    }

    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(17, 0, 17)]
    [InlineData(18, 1, 1)]
    [InlineData(20, 1, 3)]
    public void ARunFloorIsPlacedInItsAct(int runFloor, int act, int actFloor)
    {
        Assert.Equal((act, actFloor), ActChart.Locate(runFloor, new[] { 17, 5 }));
    }

    [Fact]
    public void SeedingRebuildsTheRecapWithActsAndRestoredFights()
    {
        var run = new RunAggregate();
        var back = RunStatsFile.ReadBack(File((5, FightKind.Normal, "Louse", 10), (12, FightKind.Elite, "Lagavulin", 30),
            (19, FightKind.Normal, "Byrd", 8)), new[] { A, B });
        var first = RunStatsFile.Seed(run, back, new[] { "The Ironclad", "The Defect" }, 0, new[] { 17, 4 });
        Assert.Equal((0, 5), first);
        Assert.Equal(3, run.FightCount);
        var cols = run.FightColumns();
        Assert.Equal((0, 12, true), (cols[1].Meta.Act, cols[1].Meta.ActFloor, cols[1].Meta.Restored));
        Assert.Equal((1, 2), (cols[2].Meta.Act, cols[2].Meta.ActFloor));
        Assert.Equal(48L + 12L, run.RunSourceSnapshot().PerPlayer[0].DealtTotal + run.RunSourceSnapshot().PerPlayer[1].DealtTotal);
        Assert.Equal(4, run.FightHits(1).Count);   // the click-through has the log
        // Act 2 is charted with its fight; act 1's floors before floor 5 would be "no data" (TrackStart from `first`).
        var act = ActChart.Pick(new ActInfo(1, 17, 4), new Dictionary<int, ActInfo>(), cols, new TrackStart(0, 4, false));
        Assert.Equal(1, act.Index);
        Assert.Equal(0, act.UnknownThrough);
        var act1 = ActChart.Pick(new ActInfo(0, 17, 17), new Dictionary<int, ActInfo>(), cols, new TrackStart(0, 4, false));
        var kinds = ActChart.Slots(act1, cols).Kinds;
        Assert.Equal(FloorSlot.Unknown, kinds[3]);
        Assert.Equal(FloorSlot.Fight, kinds[4]);
        Assert.Equal(FloorSlot.Passed, kinds[5]);
    }

    [Fact]
    public void SeedingGivesRestoredSourcesAndPotionsTheirArt()
    {
        var run = new RunAggregate();
        var back = RunStatsFile.ReadBack(File((5, FightKind.Normal, "Louse", 10)), new[] { A, B });
        var asked = new List<(string, string?, bool)>();
        RunStatsFile.Seed(run, back, new[] { "The Ironclad", "The Defect" }, 0, new[] { 17 },
            (name, id, potion) => { asked.Add((name, id, potion)); return name == "Louse" ? "res://wrong.png" : "res://art/" + name + ".png"; });
        var me = run.RunSourceSnapshot().PerPlayer[0];
        Assert.Equal("res://art/Strike.png", me.Dealt[0].Icon);           // the file keeps no art: resolved by name and id
        Assert.Equal("res://art/Fire Potion.png", me.Potions[0].Icon);
        Assert.Null(run.RunSourceSnapshot().PerPlayer[1].Taken[0].Icon);   // enemy sources keep the drawn badge
        Assert.Contains(("Strike", "CARD.STRIKE", false), asked);
        Assert.Contains(("Fire Potion", (string?)null, true), asked);
        var hits = run.FightHits(1);
        Assert.Equal("res://art/Strike.png", hits.First(h => h.Kind == HitKind.Dealt && h.Source == "Strike").Icon);
        Assert.Null(hits.First(h => h.Kind == HitKind.Taken).Icon);
    }
}
