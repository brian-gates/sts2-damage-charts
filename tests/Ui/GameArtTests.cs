using System.Collections.Generic;
using Xunit;
using STS2_DamageCharts.Tracking;
using STS2_DamageCharts.Ui;

public class GameArtTests
{
    [Theory]
    [InlineData("CHARACTER.SILENT", "res://images/ui/top_panel/character_icon_silent.png")]
    [InlineData("NECROBINDER", "res://images/ui/top_panel/character_icon_necrobinder.png")]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("CHARACTER.", null)]
    public void ClassIconFollowsCharacterModelIconTexturePath(string? id, string? want) => Assert.Equal(want, GameArt.ClassIconPath(id));

    [Fact]
    public void OrbIconFollowsOrbModelIconPath() =>
        Assert.Equal("res://images/orbs/lightning_orb.png", GameArt.OrbIconPath("ORB.LIGHTNING_ORB"));

    [Theory]
    [InlineData("res://images/atlases/card_atlas.sprites/silent/shiv.tres", true)]
    [InlineData("res://images/packed/card_portraits/silent/beta/shiv.png", true)]
    [InlineData("res://images/atlases/power_atlas.sprites/poison_power.tres", false)]
    [InlineData(null, false)]
    public void RecognisesCardPortraits(string? path, bool want) => Assert.Equal(want, GameArt.IsCardPortrait(path));

    [Fact]
    public void BossPrefersItsMapIconThenRunHistoryIcon()
    {
        var c = GameArt.EnemyIconCandidates(FightKind.Boss, "ENCOUNTER.KAISER_CRAB_BOSS", "res://images/map/placeholder/kaiser_crab_boss_icon");
        Assert.Equal(new List<string>
        {
            "res://images/map/placeholder/kaiser_crab_boss_icon.png",
            "res://images/ui/run_history/kaiser_crab_boss.png",
        }, c);
        Assert.Empty(GameArt.EnemyIconCandidates(FightKind.Boss, null, null));
    }

    [Fact]
    public void EliteAndOtherFightsUseRoomIcons()
    {
        Assert.Equal(new List<string> { "res://images/ui/run_history/elite.png" }, GameArt.EnemyIconCandidates(FightKind.Elite, "X", "y"));
        Assert.Equal(new List<string> { "res://images/ui/run_history/monster.png" }, GameArt.EnemyIconCandidates(FightKind.Normal, null, null));
        Assert.Equal(new List<string> { "res://images/ui/run_history/monster.png" }, GameArt.EnemyIconCandidates(FightKind.Unknown, null, null));
    }

    [Fact]
    public void MarkersOnlyForBossAndElite()
    {
        Assert.Empty(GameArt.MarkerCandidates(new FightMeta { Kind = FightKind.Normal }));
        Assert.Empty(GameArt.MarkerCandidates(null));
        Assert.Single(GameArt.MarkerCandidates(new FightMeta { Kind = FightKind.Elite }));
        Assert.Equal("res://images/ui/run_history/queen_boss.png",
            GameArt.MarkerCandidates(new FightMeta { Kind = FightKind.Boss, EncounterId = "QUEEN_BOSS" })[0]);
    }

    [Fact]
    public void FirstExistingSkipsMissesAndThrows()
    {
        var c = new[] { "a", "b", "c" };
        Assert.Equal("c", GameArt.FirstExisting(c, p => p == "b" ? throw new System.Exception() : p == "c"));
        Assert.Null(GameArt.FirstExisting(c, _ => false));
    }

    [Fact]
    public void CloneKeepsArtFields()
    {
        var m = new FightMeta { EncounterId = "E", BossNodePath = "p" }.Clone();
        Assert.Equal("E", m.EncounterId);
        Assert.Equal("p", m.BossNodePath);
    }
}
