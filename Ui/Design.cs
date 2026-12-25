using System;

namespace STS2_DamageCharts.Ui;

// The design tokens every surface draws with (docs/superpowers/specs/2026-12-22-design-guidelines.md): colours, the
// four type sizes, the three icon sizes and the spacing steps. Colour values live only here (rule C: no hex or
// colour literals elsewhere; DesignRulesTests checks the source). Pure, so the tests compile it; the Godot colours
// are built from these hex values in Design.Colors.cs. Sizes are in the surface's own px at ui_scale 1 (the fight
// screen and recap: mockup px; the summary and the in-combat chart: screen px), scaled by the surface.
internal static partial class Design
{
    public static class Hex
    {
        // Core tokens (the guidelines' table).
        public const string Ink = "fff6e2";         // body text, numbers for damage dealt
        public const string Muted = "a9b8b8";       // secondary text, counts, axis labels
        public const string Gold = "efc851";        // titles, headings, the highlight band
        public const string Taken = "ff5555";       // bars for damage taken / by enemies: always striped (TakenFill)
        public const string TakenDark = "5a1f22";   // the taken bars' dark stripe
        public const string TakenSmall = "b8383a";  // a taken bar too small for stripes: solid darker red
        public const string TakenText = "ff8a80";   // numbers for damage taken (4.5:1 on the panels)
        public const string Dealt = "7fc4ef";       // bars for damage dealt when no player colour applies
        public const string Healed = "9fe39b";      // heals
        public const string Saved = "a8d8ff";       // HP saved by Buffer
        public const string Panel = "12222a";       // panel / card background
        public const string Track = "1d2f36";       // empty bar tracks, the lighter panel tint
        public const string Edge = "3b5560";        // borders, button edges

        // Supporting tokens (shades of the core ones, for structure only; never carry meaning).
        public const string Axis = "6f8488";        // the split bars' centre line, faint hints
        public const string Rule = "24363d";        // card / block borders, dividers
        public const string SlotPassed = "4b6470";  // the act chart: a dashed slot for a floor passed without a fight
        public const string SlotAhead = "2f444c";   // the act chart: a dashed slot for a floor still ahead (fainter)
        public const string SlotUnknown = "56676c"; // the act chart: a floor from before tracking began (solid line)
        public const string Raised = "1a2b32";      // an open log block
        public const string Hover = "22363f";       // a hovered row
        public const string Inset = "0a1115";       // badge interiors, dark insets
        public const string Backdrop = "0a0d14";    // the summary's dark panel, the flat panel style
        public const string Button = "18262d";      // button face
        public const string FoeFill = "4a2620";     // an enemy badge / the intent sword's plate
        public const string Rest = "4a5f66";        // "Everything else" bars
        public const string BrandGold = "f2b632";   // the mod's brand gold (the Share button's face)
        public const string TileDealt = "1d3440", TileTaken = "33242a", TileHealed = "1f3328", TileSaved = "1e3142";
        public const string TakenTile = "2a1719";   // the classic layout's Taken tile
        public const string Gray = "bfbfbf";
        public const string Border = "8c99b84d";    // the flat panel style's border (30% alpha)
        public const string Outline = "000000d9";   // text outline (85%)
        public const string Shadow = "00000040";    // the game's hover-tip title shadow (25%)
        public const string HpTrack = "0000008c";   // the health bar's dark track (55%)
        // Game-matched skins outside the redesign's palette: the Share buttons, the intent forecast, the game's frames.
        public const string ShareInk = "211405";        // label on the gold Share face
        public const string ShareHover = "ffcc5c", SharePressed = "d6991f", ShareRim = "6b4008";
        public const string ShareShadow = "0000008c";   // the Share button's drop shadow (55%)
        public const string LethalTint = "ff8080";      // the forecast panel's tint when the hit is lethal
        public const string HpOutline = "900000";       // the game's HP label outline
        public const string ScrollTint = "2a4a52";      // the game's scrollbar track

        // Seat colours: only for a character with no class colour (C1).
        public static readonly string[] Seats = { "87ceeb", "ffa518", "ee82ee", "7fff00" };
    }

    // The website's class colours (spire-ui theme --color-class-*, as Spire Sync draws players), so a player is the
    // same colour in the mod and on the site (C1). Null for a character the site has no colour for (the Fool, modded
    // characters): the caller keeps the game's own name colour, then the seat colour.
    public static string? ClassHex(string? characterId) => GameArt.Entry(characterId) switch
    {
        "ironclad" => "ec6a5e",
        "silent" => "6fbf68",
        "defect" => "5fb0e8",
        "regent" => "e8a944",
        "necrobinder" => "c49ae6",
        _ => null,
    };

    // Type roles (T): the only font sizes.
    public static class Type
    {
        public const int Display = 28;   // bold: one headline number (the incoming forecast's predicted loss)
        public const int Title = 16;     // bold, gold: a panel / screen title
        public const int Heading = 13;   // bold, gold: a section ("Combat log", "Dealt")
        public const int Body = 12;      // regular, ink: rows, numbers
        public const int Small = 10;     // regular, muted: counts, axis, "N lines"; the floor after scaling (T1)
    }

    // Icon sizes (R3): the only icon sizes.
    public static class Icon
    {
        public const float Small = 16f, Medium = 20f, Large = 28f;
    }

    // Spacing steps (G1). Panel padding is M.
    // The taken fill (C2): every bar for damage taken is red striped at 135°, Taken and TakenDark alternating,
    // Width px each (scaled with the surface), so dealt in a red class colour (Ironclad) never reads as taken. A bar
    // under MinBar px on its short side can't show stripes and is solid TakenSmall instead.
    public static class Stripe
    {
        public const float Width = 3f;
        public const float MinBar = 6f;
        public static bool Fits(float w, float h, float scale) => Math.Min(w, h) >= MinBar * Math.Max(1f, scale) - 0.01f;
    }

    // The act chart's dashed slots (S5): dashes Dash px long with Gap px between, Width px thick, scaled.
    public static class Dashes
    {
        public const float Dash = 3f, Gap = 2f, Width = 1f;
    }

    public static class Space
    {
        public const float XS = 4f, S = 8f, M = 12f, L = 16f;
        public const float PanelPad = M;
    }

    // The split bars (B3): the gap between a number and the centre line, and the slot kept for the number.
    public static class Split
    {
        public const float Gap = 5f, NumberSlot = 34f;
    }
}
