namespace STS2_DamageCharts.Ui;

// The website's class colours; the values live in Design (the token file). Kept as the name callers and tests use.
internal static class ClassColors
{
    public static string? Hex(string? characterId) => Design.ClassHex(characterId) is { } h ? "#" + h : null;
}
