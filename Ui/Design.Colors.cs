using Godot;

namespace STS2_DamageCharts.Ui;

// The Godot side of the design tokens: every colour the views draw, built once from Design.Hex.
internal static partial class Design
{
    private static Color C(string hex) { try { return new Color(hex); } catch { return Colors.White; } }

    public static readonly Color Ink = C(Hex.Ink), Muted = C(Hex.Muted), Gold = C(Hex.Gold);
    public static readonly Color Taken = C(Hex.Taken), TakenText = C(Hex.TakenText), Dealt = C(Hex.Dealt);
    public static readonly Color TakenDark = C(Hex.TakenDark), TakenSmall = C(Hex.TakenSmall);
    public static readonly Color SlotPassed = C(Hex.SlotPassed), SlotAhead = C(Hex.SlotAhead), SlotUnknown = C(Hex.SlotUnknown);
    public static readonly Color Healed = C(Hex.Healed), Saved = C(Hex.Saved);
    public static readonly Color Panel = C(Hex.Panel), Track = C(Hex.Track), Edge = C(Hex.Edge);
    public static readonly Color Axis = C(Hex.Axis), Rule = C(Hex.Rule), Raised = C(Hex.Raised), Hover = C(Hex.Hover);
    public static readonly Color Inset = C(Hex.Inset), Backdrop = C(Hex.Backdrop), Button = C(Hex.Button);
    public static readonly Color FoeFill = C(Hex.FoeFill), Rest = C(Hex.Rest), BrandGold = C(Hex.BrandGold);
    public static readonly Color TileDealt = C(Hex.TileDealt), TileTaken = C(Hex.TileTaken), TileHealed = C(Hex.TileHealed),
        TileSaved = C(Hex.TileSaved), TakenTile = C(Hex.TakenTile);
    public static readonly Color Gray = C(Hex.Gray), Border = C(Hex.Border), Outline = C(Hex.Outline);
    public static readonly Color Shadow = C(Hex.Shadow), HpTrack = C(Hex.HpTrack);
    public static readonly Color ShareInk = C(Hex.ShareInk), ShareHover = C(Hex.ShareHover), SharePressed = C(Hex.SharePressed),
        ShareRim = C(Hex.ShareRim), ShareShadow = C(Hex.ShareShadow);
    public static readonly Color LethalTint = C(Hex.LethalTint), HpOutline = C(Hex.HpOutline),
        ScrollTint = C(Hex.ScrollTint);
    // Osty's badge ring (Necrobinder's summon): the Necrobinder's class colour.
    public static readonly Color OstyRing = C(ClassHex("necrobinder") ?? Hex.Gold);
    // A modulate above white: brightens a texture (the Share icon on hover).
    public static readonly Color Lit = new(1.25f, 1.25f, 1.25f);
    // A colour from a token hex string (Design.Hex), for code that picks a token by name.
    public static Color FromHex(string hex) => C(hex);
    public static readonly Color[] Seats = { C(Hex.Seats[0]), C(Hex.Seats[1]), C(Hex.Seats[2]), C(Hex.Seats[3]) };

    // A token at another alpha (highlights, washes, dimmed rounds).
    public static Color Alpha(Color c, float a) => new(c.R, c.G, c.B, a);

    // A stat tile's background for a colour (the DEALT tile in the dealer's class colour, C1): the panel washed
    // toward it, as the fixed Tile* tokens are for their colours.
    public static Color TileOf(Color c) => Panel.Lerp(new Color(c.R, c.G, c.B, 1f), 0.2f);

    // A player's colour (C1): the website class colour, else the game's name colour, else the seat colour.
    public static Color Class(string? characterId, Color? nameColor, int seat) =>
        ClassHex(characterId) is { } hex ? C(hex) : nameColor ?? Seats[((seat % Seats.Length) + Seats.Length) % Seats.Length];
}
