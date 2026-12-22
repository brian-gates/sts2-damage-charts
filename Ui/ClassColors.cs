namespace STS2_DamageCharts.Ui;

// The website's class colours (spire-ui theme --color-class-*, as Spire Sync draws players), so a player is the same
// colour in the mod's charts and on the site. Pure: a character model id ("CHARACTER.SILENT") or its entry to a hex,
// null for a character the site has no colour for (the Fool, modded characters): the caller keeps the game's own
// name colour, then the seat palette.
internal static class ClassColors
{
    public static string? Hex(string? characterId) => GameArt.Entry(characterId) switch
    {
        "ironclad" => "#ec6a5e",
        "silent" => "#6fbf68",
        "defect" => "#5fb0e8",
        "regent" => "#e8a944",
        "necrobinder" => "#c49ae6",
        _ => null,
    };
}
