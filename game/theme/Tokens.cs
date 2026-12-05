using Godot;

namespace Majik.Client.Game.Theme;

/// <summary>
/// Every colour and size of the Nightglass look, in one place. The <see cref="NightglassTheme"/>
/// resource and the few nodes that draw for themselves (glows, arrows, the table) read only
/// from here. Values come from the owner-approved mockups (docs/superpowers/specs/nightglass-mockups).
/// </summary>
public static class Tokens
{
    // ── Table ────────────────────────────────────────────────────────────
    public static readonly Color TableCentre = Rgb(0x23566b);
    public static readonly Color TableMid = Rgb(0x143246);
    public static readonly Color TableOuter = Rgb(0x0a1826);
    public static readonly Color TableEdge = Rgb(0x05090f);
    public static readonly Color VictoryCentre = Rgb(0x7a5a1c); // mockup End: a warm amber glow behind the result
    public static readonly Color DefeatCentre = Rgb(0x1d3a5a);
    public static readonly Color DrawCentre = Rgb(0x3a3f46);
    /// <summary>The result word and the final-blow card's ring (#20): warm for a win, cool blue for a
    /// loss, grey for a draw (mockup End: "a loss uses the same layout in cool blue").</summary>
    public static readonly Color VictoryInk = Rgb(0xffe2aa);
    public static readonly Color DefeatInk = Rgb(0xa9d4ff);
    public static readonly Color DrawInk = Rgb(0xcfd8e3);
    public static readonly Color VictoryHalo = new(1f, 0.745f, 0.353f, 0.55f);
    public static readonly Color DefeatHalo = new(0.45f, 0.68f, 1f, 0.5f);
    public static readonly Color DrawHalo = new(0.8f, 0.85f, 0.9f, 0.25f);
    public static readonly Vector2 ResultHalo = new(640, 170); // the soft glow behind the result word (mockup text-shadow 0 0 40px)
    public const int StatMinWidth = 158;       // one stat on the game-over screen
    public const int EndButtonMinWidth = 186;  // a secondary button on the game-over screen
    public const int FinalBlowLineWidth = 300; // the final-blow sentence beside the card
    /// <summary>The game-end banner's line (#31): at least this wide; one line up to the maximum
    /// (48 characters of the 26 px title fit), else two balanced lines.</summary>
    public const int EndBannerMin = 420, EndBannerMax = 720;

    // ── Text ─────────────────────────────────────────────────────────────
    public static readonly Color Text = Rgb(0xeef3f8);
    public static readonly Color TextSoft = Rgb(0xcfd8e3);
    public static readonly Color TextSub = Rgb(0xaebccd);
    public static readonly Color TextMuted = Rgb(0x9fb0c4);
    public static readonly Color TextFaint = Rgb(0x8496ab);
    public static readonly Color TextOnGold = Rgb(0x1e1204);
    public static readonly Color TextOnEmber = Rgb(0x240a02);
    public static readonly Color TextOnGreen = Rgb(0x04200f);
    public static readonly Color YouName = Rgb(0x8fd0e6);
    public static readonly Color BotName = Rgb(0xf39a6b);
    public static readonly Color Danger = Rgb(0xffb999);

    /// <summary>"Legal target" under a player's name (mockup #9fe6ff, semibold).</summary>
    public static readonly Color TargetCaption = Rgb(0x9fe6ff);

    // ── Brass inlay and surfaces ─────────────────────────────────────────
    public static readonly Color Brass = Rgb(0xffe2aa);
    public static readonly Color BrassLine = new(1f, 0.886f, 0.667f, 0.28f);
    public static readonly Color BrassLineStrong = new(1f, 0.886f, 0.667f, 0.45f);
    public static readonly Color Surface = new(0.039f, 0.063f, 0.102f, 0.62f);
    public static readonly Color SurfaceStrong = new(0.024f, 0.039f, 0.071f, 0.88f);
    public static readonly Color ButtonSurface = new(0.039f, 0.063f, 0.102f, 0.72f);
    public static readonly Color ButtonSurfaceHover = new(0.08f, 0.13f, 0.19f, 0.85f);
    public static readonly Color Scrim = new(0.01f, 0.02f, 0.04f, 0.62f);

    /// <summary>Behind a full sheet (the opening hand): the board all but gone.</summary>
    public static readonly Color SheetScrim = new(0.01f, 0.02f, 0.04f, 0.88f);
    public static readonly Color CardBack = Rgb(0x0b0e15);

    // ── Meaning (fixed): gold = playable now, cyan = selectable / targeted,
    //    ember = attacking / on the stack, green = assigned blocker ─────────
    public static readonly Color Gold = Rgb(0xffd27a);
    public static readonly Color GoldGlow = new(1f, 0.745f, 0.353f, 0.65f);
    public static readonly Color GoldDeep = Rgb(0xf0a13c);
    public static readonly Color GoldLight = Rgb(0xffe09a);
    public static readonly Color Cyan = Rgb(0x7fe3ff);
    public static readonly Color CyanBright = Rgb(0xc9f4ff);
    public static readonly Color CyanGlow = new(0.498f, 0.89f, 1f, 0.6f);
    public static readonly Color Ember = Rgb(0xff9a6b);
    public static readonly Color EmberGlow = new(1f, 0.47f, 0.275f, 0.6f);
    public static readonly Color EmberDeep = Rgb(0xf0703c);
    public static readonly Color Green = Rgb(0x8fdba6);
    public static readonly Color GreenGlow = new(0.47f, 0.863f, 0.627f, 0.55f);
    public static readonly Color GreenDeep = Rgb(0x5fbf85);
    public static readonly Color Focus = Rgb(0xc9f4ff);

    // ── Mana pips (CR 105.1, CR 107.4): the five colours, generic / colourless, the ink on a pip ─
    public static readonly Color ManaW = Rgb(0xf7f0cf);
    public static readonly Color ManaU = Rgb(0x8cc4ec);
    public static readonly Color ManaB = Rgb(0xb3a7a3);
    public static readonly Color ManaR = Rgb(0xf19676);
    public static readonly Color ManaG = Rgb(0x8fcf9c);
    public static readonly Color ManaGeneric = Rgb(0xcdc8c2);
    public static readonly Color ManaInk = Rgb(0x17130f);
    public static readonly Color ManaRim = new(0f, 0f, 0f, 0.55f);

    // ── Painted frame (a card without an image, Nightglass board E) ──────
    /// <summary>One colour's paint: the frame body gradient (160deg, light to dark) and the art
    /// window (a radial glow: highlight, mid at <see cref="ColourPaint.ArtMidAt"/>, deep).</summary>
    public sealed record ColourPaint(string BodyLight, string BodyDark, string ArtHigh, string ArtMid, string ArtDeep,
        float ArtCx, float ArtCy, float ArtMidAt = 0.42f, string LandHigh = "", string LandMid = "");

    // Red and green are the mockup's values; the others are the same family.
    public static readonly ColourPaint PaintW = new("#d6c793", "#6b5c36", "#fffaf0", "#dcc98f", "#3e331c", 0.5f, 0.28f, 0.42f, "#fff3d1", "#bca56a");
    public static readonly ColourPaint PaintU = new("#3d78c4", "#163364", "#cfe8ff", "#3d78c4", "#081428", 0.65f, 0.3f, 0.42f, "#a9d4ff", "#2f5f9e");
    public static readonly ColourPaint PaintB = new("#5b4a63", "#1b141f", "#c9b3d6", "#4a3456", "#0b070e", 0.35f, 0.65f, 0.42f, "#c3b0cf", "#4a3a55");
    public static readonly ColourPaint PaintR = new("#c9512f", "#6d1d12", "#ffd08a", "#d8572a", "#2b0b08", 0.28f, 0.3f, 0.42f, "#f2b56b", "#a8502a");
    public static readonly ColourPaint PaintG = new("#3f9a5b", "#17472b", "#9ff0c0", "#237a48", "#06190f", 0.4f, 0.7f, 0.45f, "#b8efc4", "#3c7d4c");
    public static readonly ColourPaint PaintGold = new("#d9a441", "#6b4612", "#fff0b8", "#d29a2e", "#2a1a05", 0.5f, 0.35f);
    public static readonly ColourPaint PaintColourless = new("#8c8478", "#3a352e", "#ece6dc", "#8a8070", "#1a1714", 0.45f, 0.35f, 0.45f, "#d9cdb8", "#7a6b55");

    /// <summary>A land's body (mockup <c>.lnd</c>) and the lower stops of its art (<c>.a5</c>).</summary>
    public const string LandLight = "#8d7650", LandDark = "#3f3220", LandArtLow = "#3a2a25", LandArtFloor = "#17110f";

    public static ColourPaint PaintOf(char colour) => colour switch
    {
        'W' => PaintW,
        'U' => PaintU,
        'B' => PaintB,
        'R' => PaintR,
        'G' => PaintG,
        _ => PaintColourless,
    };

    /// <summary>Name bar, type bar and text box: dark glass on the frame (mockup <c>.nm</c>).</summary>
    public static readonly Color FrameBar = new(8 / 255f, 10 / 255f, 16 / 255f, 0.55f);
    public static readonly Color FrameInk = Rgb(0xfff6e6);
    public static readonly Color FrameHairline = new(1f, 0.886f, 0.667f, 0.35f);

    /// <summary>Painted frame corner radius and padding at the canonical card size (mockup 10 px / 5 px at 116 wide).</summary>
    public const int FrameRadius = 12;
    public const int FramePad = 6;

    /// <summary>Every card's drop shadow (mockup <c>0 12px 26px rgba(0,0,0,.55-.6)</c>).</summary>
    public static readonly Color CardShadow = new(0, 0, 0, 0.58f);
    public const int CardShadowOffset = 12;
    public const int CardShadowBlur = 26;

    // ── Primary buttons (mockup: gradient, inset pale ring, dark lip, coloured glow) ──
    public sealed record ButtonPaint(string Top, string Mid, string Bottom, string Ring, string Lip, Color Glow);

    public static readonly ButtonPaint PrimaryGold = new("#ffe09a", "#f0a13c", "#c9731c", "#fff0c8", "#7a4410", new Color(240 / 255f, 140 / 255f, 40 / 255f, 0.45f));
    public static readonly ButtonPaint PrimaryEmber = new("#ffc49a", "#f0703c", "#b9431c", "#ffe0cc", "#6a2410", new Color(240 / 255f, 100 / 255f, 40 / 255f, 0.45f));
    public static readonly ButtonPaint PrimaryGreen = new("#c6f3d4", "#5fbf85", "#2f8a55", "#e4fbec", "#17502f", new Color(80 / 255f, 200 / 255f, 130 / 255f, 0.4f));

    // ── Buttons (#28): one component (ButtonBox), one outline per variant ──────────
    // Every variant is a ButtonLook: fill, lip and ring all derive from the button's rect and
    // radius (Pill = half the height); the ring is inset, so its outer edge is the button's edge;
    // the glow is never offset. States (Ui.Paint.ButtonSkin): hover lightens the face 8% and
    // brightens the ring; pressed collapses the lip to 1 px and moves the face 1 px down; disabled
    // is flat and hatched (no lip, glow or highlight) with a paler ring; on (a toggle that is on)
    // uses OnRing / OnGlow. Focus: a ring 2 px wide, 2 px outside, same shape. Hit area: at least
    // ButtonHitMin tall (content margins enforce it); a smaller VisualHeight is centred in it, and
    // the hit area reaches at most ButtonSkin.HitSlop (10) past the shape. A label keeps
    // ButtonSkin.TextClearance (6) inside the ring. The audit checks all of it (outline-flush,
    // button-text-clear, label-centred, button-hit).
    public const int ButtonHitMin = (int)Majik.Client.Ui.Paint.ButtonSkin.HitMin;
    /// <summary>Cap height as a fraction of the font size (labels centre on it, not on the line box).</summary>
    public const float CapHeightInter = 0.727f, CapHeightMarcellus = 0.68f;

    public static class Buttons
    {
        private static Majik.Client.Ui.Paint.Rgba R(Color c) => new(c.R, c.G, c.B, c.A);
        private static Majik.Client.Ui.Paint.Rgba H(string hex, float a = 1) => Majik.Client.Ui.Paint.Rgba.Hex(hex, a);
        private const float Pill = Majik.Client.Ui.Paint.ButtonLook.Pill;

        private static Majik.Client.Ui.Paint.ButtonLook Lit(ButtonPaint p) => new(
            Face: new Majik.Client.Ui.Paint.LinearFill(180, [new(0, H(p.Top)), new(0.55f, H(p.Mid)), new(1, H(p.Bottom))]),
            Ring: H(p.Ring, 0.95f), RingWidth: 2, Radius: Pill,
            Lip: H(p.Lip), LipHeight: 4, Highlight: new(1, 1, 1, 0.55f),
            Glow: R(p.Glow), GlowBlur: 22);

        // Glass: the secondary family (mockup .btn-secondary): a dark glass face lit from above,
        // a brass ring, a 2 px dark lip and a faint top highlight.
        private static Majik.Client.Ui.Paint.ButtonLook Glass(float radius, Color ring, float ringWidth = 1) => new(
            Face: new Majik.Client.Ui.Paint.LinearFill(180, [new(0, H("#1b2838", 0.94f)), new(1, H("#0a111b", 0.94f))]),
            Ring: R(ring), RingWidth: ringWidth, Radius: radius,
            Lip: H("#000000", 0.55f), LipHeight: 2, Highlight: new(1, 0.95f, 0.85f, 0.14f))
        {
            HoverRing = R(Brass),
            OnRing = R(Text),
        };

        public static readonly Majik.Client.Ui.Paint.ButtonLook Primary = Lit(PrimaryGold);
        public static readonly Majik.Client.Ui.Paint.ButtonLook Combat = Lit(PrimaryEmber);
        public static readonly Majik.Client.Ui.Paint.ButtonLook Block = Lit(PrimaryGreen);
        public static readonly Majik.Client.Ui.Paint.ButtonLook Secondary = Glass(Pill, BrassLineStrong);
        public static readonly Majik.Client.Ui.Paint.ButtonLook Small = Glass(Pill, BrassLine);
        public static readonly Majik.Client.Ui.Paint.ButtonLook Destructive = Glass(Pill, new Color(1f, 0.6f, 0.42f, 0.42f)) with { HoverRing = R(Ember) };
        public static readonly Majik.Client.Ui.Paint.ButtonLook Off = Glass(Pill, new Color(1f, 0.886f, 0.667f, 0.18f)) with
        {
            Face = new Majik.Client.Ui.Paint.SolidFill(H("#0a111b", 0.3f)), LipHeight = 0, Highlight = default,
        };
        public static readonly Majik.Client.Ui.Paint.ButtonLook Stop = Glass(Pill, BrassLine);
        /// <summary>The current phase: gold on your turn, ember on the bot's.</summary>
        public static readonly Majik.Client.Ui.Paint.ButtonLook StopNowYours = Glass(Pill, Gold, 2) with { Glow = R(GoldGlow with { A = 0.45f }), GlowBlur = 10, HoverRing = R(Gold), OnRing = R(Gold), OnRingWidth = 2 };
        public static readonly Majik.Client.Ui.Paint.ButtonLook StopNowTheirs = Glass(Pill, Ember, 2) with { Glow = R(EmberGlow with { A = 0.45f }), GlowBlur = 10, HoverRing = R(Ember), OnRing = R(Ember), OnRingWidth = 2 };
        public static readonly Majik.Client.Ui.Paint.ButtonLook Chip = Glass(Pill, BrassLine);
        public static readonly Majik.Client.Ui.Paint.ButtonLook ChipSmall = Chip with { VisualHeight = 30 };
        public static readonly Majik.Client.Ui.Paint.ButtonLook Icon = Chip with { VisualHeight = 28 };
        public static readonly Majik.Client.Ui.Paint.ButtonLook Zone = Glass(8, BrassLine);
        /// <summary>A graveyard / exile pile holding cards the priority prompt lets you cast
        /// (flashback, from exile): gold = playable, as on a card.</summary>
        public static readonly Majik.Client.Ui.Paint.ButtonLook ZoneLit = Glass(8, Gold, 2) with
        {
            Glow = R(GoldGlow with { A = 0.55f }), GlowBlur = 14, HoverRing = R(Gold),
        };
        /// <summary>A pile holding legal picks of a target or card-choice prompt (#92): cyan = selectable.</summary>
        public static readonly Majik.Client.Ui.Paint.ButtonLook ZoneTarget = Glass(8, Cyan, 2) with
        {
            Glow = R(CyanGlow with { A = 0.55f }), GlowBlur = 14, HoverRing = R(Cyan),
        };
        public static readonly Majik.Client.Ui.Paint.ButtonLook Row = Glass(14, BrassLine);
        public static readonly Majik.Client.Ui.Paint.ButtonLook Tile = Glass(14, new Color(1f, 0.886f, 0.667f, 0.25f)) with
        {
            OnRing = R(Gold), OnRingWidth = 2, OnGlow = R(GoldGlow with { A = 0.4f }), GlowBlur = 22,
            OnFace = new Majik.Client.Ui.Paint.LinearFill(180, [new(0, H("#2a2414", 0.85f)), new(1, H("#16120a", 0.85f))]),
        };

        /// <summary>The life sphere as a button: radial light, the ring inside its edge, a prompt's glow round it.</summary>
        public static Majik.Client.Ui.Paint.ButtonLook Life(bool you, Color ring, int ringWidth, Color? glow) => new(
            Face: new Majik.Client.Ui.Paint.RadialFill(0.35f, 0.3f, [new(0, H(you ? SphereYouLight : SphereBotLight)), new(1, H(you ? SphereYouDark : SphereBotDark))]),
            Ring: R(ring), RingWidth: ringWidth, Radius: Pill,
            Glow: R(glow ?? SphereOuterRing), GlowBlur: glow != null ? 20 : 8)
        {
            HoverRing = R(ring), OnRing = R(ring),
        };
    }

    // ── Life sphere (mockup: radial highlight at 35% 30%, a 2 px ring, a soft outer ring) ──
    public const string SphereYouLight = "#2b5f73", SphereYouDark = "#0a1a24";
    public const string SphereBotLight = "#5a2a22", SphereBotDark = "#1a0c0c";
    public const string SphereRing = "#b8894a";
    public static readonly Color SphereOuterRing = new(184 / 255f, 137 / 255f, 74 / 255f, 0.25f);

    /// <summary>Brightness of a card that is not actionable right now.</summary>
    public const float DimBrightness = 0.6f;
    public const float TappedBrightness = 0.88f; // a tapped card: rotated, dimmed only slightly
    public const float TappedSaturation = 0.85f;

    /// <summary>Saturation of a card that is not actionable right now.</summary>
    public const float DimSaturation = 0.5f;

    // ── Mana pips (W U B R G C) ──────────────────────────────────────────
    public static Color Pip(char colour) => char.ToUpperInvariant(colour) switch
    {
        'W' => Rgb(0xf5e9c4),
        'U' => Rgb(0x8fc2ff),
        'B' => Rgb(0xb9a7c9),
        'R' => Rgb(0xf39a6b),
        'G' => Rgb(0x8fdba6),
        _ => Rgb(0xcfd8e3),
    };

    // ── Sizes (logical pixels at the 1440x900 base) ──────────────────────
    public static Vector2 CardBattlefield { get; private set; } = new(116, 162);
    public static readonly Vector2 CardLand = new(72, 100);

    // ── Compact tiles (#34): the half row of permanents that are neither creatures nor lands ──
    /// <summary>A compact tile's frame height in canonical pixels (the card is 156 wide): its name
    /// bar and art window only.</summary>
    public const float CompactFrameHeight = 113;
    /// <summary>The part of a card image a compact tile shows (fractions of the image): the top,
    /// name and art of the standard layout (art box about 11-55% of the height), cut to the tile's
    /// 156 x 113 shape (0.724 x 0.724 of the 488 x 680 image's width).</summary>
    public static readonly Rect2 CompactImageCrop = new(0, 0, 1, 0.52f);
    /// <summary>A compact tile on the board: half a battlefield card's height.</summary>
    public static readonly Vector2 CardCompact = new(112, 81);
    // Row heights (Ui.Layout.BoardRows splits the battlefield): each row's least height (its cards
    // stay readable) and the most it can use. Spare height goes to the creature rows, then the half
    // rows, then the land rows.
    /// <summary>A half row while it has tiles (0 when empty); its least height includes
    /// <see cref="CompactTagGap"/> on your side.</summary>
    public const float CompactRowMin = 70;
    public const float CompactRowMax = 95;
    /// <summary>Your half row's top margin: a creature's plaque and tag hang into it.</summary>
    public const float CompactTagGap = 14;
    /// <summary>Your half row's top margin while a creature of yours shows a tag (#41): the whole tag clears the tiles.</summary>
    public const float CompactTagClear = 30;
    /// <summary>A creature planeswalker's loyalty shield (#35), left of its P/T plaque: fill, ring,
    /// shoulder and point radii, and the gap to the plaque (logical px).</summary>
    public static readonly Color LoyaltyFill = new(0.07f, 0.09f, 0.13f, 0.95f);
    public static readonly Color LoyaltyRing = new(0.78f, 0.84f, 0.92f, 0.8f);
    public const int LoyaltyShoulder = 3;
    public const int LoyaltyPoint = 11;
    public const float LoyaltyGap = 4;

    /// <summary>Room above your land row for a pile's count (it hangs over the pile's top edge).</summary>
    public const float PileCountClear = 12;
    /// <summary>More room above a land pile's count while a creature of yours shows a tag (#41).</summary>
    public const float PileTagClear = 8;
    /// <summary>The tap mark on a tapped compact tile (owner decision on #34): a disc this many
    /// screen pixels across, with a light ring and the tap arrow; the tile is also slightly dimmed.</summary>
    public const int TapMarkSize = 24;
    /// <summary>A compact tile's name bar height in canonical pixels (the art window is below it).</summary>
    public const float CompactNameBar = 30;
    public const float TapMarkRing = 1.5f;
    public static readonly Color TapMarkFill = new(0.05f, 0.07f, 0.11f, 0.92f);
    public static readonly Color TapMarkRingColour = new(0.93f, 0.91f, 0.86f, 0.9f);
    public static readonly Color TapMarkInk = new(0.97f, 0.95f, 0.9f);
    /// <summary>A land row's least height: with <see cref="LandRowGap"/> above its cards when no
    /// half row sits between it and the creatures; the readable minimum of a land card (#34) when one does.</summary>
    public const float LandRowMin = 100;
    public const float LandRowMinShared = 90;
    /// <summary>A creature row's least height and the most it uses (a battlefield card and its tag).</summary>
    public const float FrontRowMin = 120;
    public static float FrontRowMax { get; private set; } = 166;
    /// <summary>The combat line's gap between the two creature rows.</summary>
    public const float CombatGap = 40;
    /// <summary>The gap between the planeswalker / battle spot and the creatures in the front rank.</summary>
    public const float AttackableGap = 36;
    // Quiet markers (#34): the planeswalker spot's dashed outline and the half row's rail.
    public const float SpotMarkerPad = 6;
    public static readonly Color SpotMarker = new(1f, 0.886f, 0.667f, 0.22f);
    public const float RailPad = 5;
    public const int RailRadius = 10;
    public static readonly Color RailFill = new(1f, 1f, 1f, 0.05f);
    public static readonly Color RailLine = new(1f, 0.886f, 0.667f, 0.16f);
    /// <summary>The most of the front rank's width the planeswalker spot takes beside creatures.</summary>
    public const float AttackableShare = 0.4f;
    public const float HiddenHandGap = 16;
    public const float ArrowRingGap = 4;     // a player-target arrow stops this far above the life sphere
    public const float LandRowGap = 30;      // between a creature row (with its hanging tag) and the land row   // opponent's land row stops this far before their hidden hand
    public static Vector2 CardHand { get; private set; } = new(156, 218); // mockup: large, rising from the bottom edge
    public static readonly Vector2 CardStack = new(140, 195); // mockup: the stack card is large

    // ── Right side (board E): a narrow log column, the stack beside the combat line ──
    public static int RightColumn { get; private set; } = 416;   // the action cluster's width; stack + gap + log above it
    public const int LogCompact = 122;    // mockup: about 120 px of text
    public const int LogWide = 252;       // widened with the log's button
    public const int ColumnGap = 14;
    public const int LogPip = 12;         // inline log pip: the 13 px text's cap height plus a little, so the line never breaks around it
    public const int LogLineGap = 2;      // between wrapped lines of one entry
    public const int LogEntryGap = 5;     // the blank between entries (a font size)
    public const int LogMargin = 6;       // narrow log: the text gets the width (type stays at the 13 px floor)
    public const int StackInfoGap = 44;
    public const float AttackStep = 14;    // a declared attacker steps this far toward the combat line
    public const int StackCaptionRoom = 34; // kept above the stack for its caption   // the stack's info line sits under the top card's tag pill

    // ── The preview (the enlarged card floating beside the hovered one, #77) ──
    public const int PreviewArtMin = 88;      // canonical px: a tall art window, as in the mockup
    public const int PreviewTextSize = 11;    // canonical px (about 15 px on screen)
    public const int PreviewTextFloor = 8;

    /// <summary>The floating hover preview (#77, owner decision 2026-12-03) is about this many times
    /// the old preview docked in the left column (<see cref="PreviewDocked"/>); it shrinks only to fit.</summary>
    public const float PreviewFloatScale = 1.7f;

    /// <summary>The left column's width (the player plates; the old docked preview filled it).</summary>
    public const float LeftColumn = 200;

    /// <summary>The old docked preview's width: <see cref="CardPreview"/>, as wide as the left column
    /// let it be (200 at every size). The floating preview is <see cref="PreviewFloatScale"/> times this
    /// and never smaller unless nothing else fits.</summary>
    public static float PreviewDocked => Mathf.Min(CardPreview.X, LeftColumn);

    // ── Painted-frame names and the pile count ──
    public const float TypeShrinkFloor = 0.6f;  // a type line shrinks this far before anything is cut
    public const float NameShrinkFloor = 0.8f;   // a name shrinks to 80% before it takes two lines
    public const float NameWrapSlack = 3;        // px kept free when fitting a wrapped name (label wrap vs measure)
    public const int UprightNameSize = 13;       // a tapped card's upright name, before it shrinks to fit
    public const float CountPillMaxScale = 2.2f; // the "×2" pill keeps its readable size (13 px, as in the mockup) on any card

    // ── Keycaps on buttons ("Space", "Esc"): at the LEFT edge, full-strength and filled (#147) ──
    public const int FontKeycap = 16;
    public const int FontKeycapSmall = 14;
    public const int KeycapInset = 34; // from the left edge: clear of the primary button's painted rim
    public const int KeycapInsetSmall = 10;
    public static readonly Vector2 KeycapPad = new(9, 3);
    public const int KeycapGap = 10;        // the least space between a label and its keycap (#23)
    public const int FontPrimaryMin = 20;   // the primary label shrinks to this before the keycap goes
    public static Vector2 CardPreview { get; private set; } = new(220, 307);
    public static Vector2 CardModal { get; private set; } = new(150, 209);
    public static Vector2 CardModalSmall { get; private set; } = new(104, 145);
    /// <summary>The band under your lands for the hand fan: the lifted cards' visible tops
    /// (HandFanLayout.MinRestVisible of CardHand, plus arc, tilt and lift) fit without covering the lands.</summary>
    public static int HandRoom { get; private set; } = 192;
    public static Vector2 CardMulligan { get; private set; } = new(164, 229); // the opening hand, large (sheet)

    /// <summary>The log starts wide (#39: at the 1080p design size).</summary>
    public static bool LogWideByDefault { get; private set; }

    /// <summary>The scale factor in force (#39, <c>Ui.Layout.UiScale</c>).</summary>
    public static float UiFactor { get; private set; } = 1;

    /// <summary>#39: card and column sizes are the sizing rule's output for the logical canvas
    /// (<c>Ui.Layout.BoardSizes</c>: designed at 1920x1080, never below today's). Card heights keep
    /// each card's aspect. Called by SessionHost before a screen is built and on resize.</summary>
    public static void ApplySizes(Majik.Client.Ui.Layout.BoardSizes s, float factor)
    {
        static Vector2 W(Vector2 today, float width) => new(width, Mathf.Round(width * today.Y / today.X));
        CardBattlefield = W(new Vector2(116, 162), s.CardBattlefieldWidth);
        FrontRowMax = s.FrontRowMax;
        CardHand = W(new Vector2(156, 218), s.CardHandWidth);
        HandRoom = (int)s.HandRoom;
        CardPreview = W(new Vector2(220, 307), s.CardPreviewWidth);
        CardModal = W(new Vector2(150, 209), s.CardModalWidth);
        CardModalSmall = W(new Vector2(104, 145), s.CardModalSmallWidth);
        CardMulligan = W(new Vector2(164, 229), s.CardMulliganWidth);
        RightColumn = (int)s.RightColumn;
        LogWideByDefault = s.LogWideByDefault;
        UiFactor = factor;
    }

    /// <summary>Card corner radius as a fraction of the card width (4.75% in the mockups).</summary>
    public const float CardCornerFraction = 0.0475f;

    public const int FontUi = 13;
    public const int FontSmall = 13;

    /// <summary>Smallest body text at the base size. With <see cref="MinUiScale"/> it stays at
    /// least 11.7 physical pixels on a 1280x720 window.</summary>
    public const int FontBodyMin = 13;

    /// <summary>The smallest UI factor (#39, <c>Ui.Layout.UiScale.MinFactor</c>: under 800 px tall
    /// the factor is h/800, never below this).</summary>
    public const float MinUiScale = Majik.Client.Ui.Layout.UiScale.MinFactor;
    public const int FontHeading = 22;
    public const int FontModalTitle = 26;
    public const int FontTitle = 44;
    public const int FontHero = 84;
    public const int FontResult = 92;
    public const int FontPrimary = 26;
    public const int FontLife = 28;

    public const int PillHeight = 44;
    /// <summary>The castable-count disc on a graveyard / exile pile.</summary>
    public const int ZoneBadge = 18;
    /// <summary>A permanent's ability menu (#114): wide enough for a whole ability's text.</summary>
    public const int AbilityMenuWidth = 420;
    /// <summary>The ability menu's cost column (mana, {T}, a loyalty badge, short cost words).</summary>
    public const int AbilityCostColumn = 128;
    /// <summary>The ability menu's number-key column (1-9).</summary>
    public const int AbilityKeyColumn = 18;
    /// <summary>A mana or tap pip in the ability menu's cost column (larger than the log's).</summary>
    public const int AbilityCostPip = 18;
    /// <summary>The "How do you cast it?" sheet (several ways to cast one card).</summary>
    public const int CastChoiceWidth = 560;
    public const int PrimaryHeight = 76;
    public const int GlowSize = 34;

    /// <summary>How far the soft halo spreads past the card before it blurs (mockup 8 px).</summary>
    public const int GlowSpread = 8;
    public const int RingWidth = 3;

    /// <summary>A modal tile's P/T plaque: this far inside the card's bottom-right corner (#26).</summary>
    public const float ModalPlaqueInset = 4;

    /// <summary>Card move between zones (seconds).</summary>
    public const double MoveSeconds = 0.2;

    /// <summary>One gentle glow pulse (seconds, there and back).</summary>
    public const double PulseSeconds = 1.6;

    // ── Transitions (#22): each tween 150-250 ms, never blocking input; reduce motion makes them instant.
    public const double ModalInSeconds = 0.18, ModalOutSeconds = 0.15;
    public const float ModalStartScale = 0.96f, ModalEndScale = 0.97f;
    /// <summary>The damage cue: the flash over the hit card or life sphere fades in this long; the
    /// number rises <see cref="HitRise"/> px, then fades.</summary>
    public const double HitFlashSeconds = 0.22, HitRiseSeconds = 0.25, HitFadeSeconds = 0.2;
    public const float HitRise = 36;
    public static readonly Color HitFlash = new(1f, 0.42f, 0.28f, 0.6f);
    public const int DamageNumberSize = 30, DamageNumberOutline = 6;
    public static readonly Color DamageNumberInk = Rgb(0xffd2b8);
    public static readonly Color DamageNumberOutlineInk = new(0.24f, 0.04f, 0.01f, 0.9f);
    /// <summary>Game over: the board dims, the final blow shows, the result screen follows the hold.</summary>
    public const double EndDimSeconds = 0.25, EndBannerSeconds = 0.2, EndHoldSeconds = 1.6, ResultFadeSeconds = 0.25;
    public static readonly Color EndDim = new(0.01f, 0.02f, 0.04f, 0.6f);

    // ── Deck select (#19, mockup Decks) ──────────────────────────────────
    public const int DeckTileHeight = 168;
    public const int DeckGridGap = 16;
    public const int DeckPanelWidth = 344;     // "Your match" (mockup 360; 344 leaves the tiles room at 1280)
    public const int DeckMarginX = 48, DeckMarginY = 36;
    public const int DeckColumnGap = 32;
    /// <summary>A deck tile's three key cards: their size, the step between them and their tilt.</summary>
    public static readonly Vector2 DeckThumb = new(66, 92);
    public const float DeckThumbStep = 22, DeckThumbTilt = 8;
    public const int DeckFanWidth = 126;        // the fan's column in the tile, text starts after it
    public const int DeckPip = 18;              // mockup .pip 18 px
    public const int DeckNameSize = 20;         // mockup .deck h3 Marcellus 20
    public const int DeckDescriptionLines = 3;
    /// <summary>The mana-curve strip: bar width and gap, and its height on a tile and in the panel.</summary>
    public const float CurveBar = 7, CurveGap = 3, CurveHeightTile = 20, CurveHeightPanel = 34;
    public const float CurveBarPanel = 26, CurveGapPanel = 8;
    public static readonly Color CurveFill = new(1f, 0.886f, 0.667f, 0.72f);
    public static readonly Color CurveEmpty = new(1f, 0.886f, 0.667f, 0.18f);

    // ── Arena (#27; the owner picked b2): two territories lit in each deck's colours ─
    /// <summary>Territory light per colour; black is a violet shadow (it must show on a dark table),
    /// three or more colours are gold, colourless is steel.</summary>
    public static readonly Color ArenaW = Rgb(0xe9dcae);
    public static readonly Color ArenaU = Rgb(0x3f8fd8);
    public static readonly Color ArenaB = Rgb(0x8a5fa6);
    public static readonly Color ArenaR = Rgb(0xe2552c);
    public static readonly Color ArenaG = Rgb(0x3fae6a);
    public static readonly Color ArenaGold = Rgb(0xd9a441);
    public static readonly Color ArenaSteel = Rgb(0x8ea4b8);
    /// <summary>The arena's night (full-bleed behind the whole match screen, owner direction on #27),
    /// from its lit centre on the front line out to the window's edges.</summary>
    public static readonly Color ArenaCentre = Rgb(0x1d4558);
    public static readonly Color ArenaMid = Rgb(0x112a3b);
    public static readonly Color ArenaEdge = Rgb(0x04080e);
    /// <summary>The glass behind each text block over the arena (plates, hint, stack text, log, action
    /// cluster): its colour, and how far it fades out around the block (px), so the text stays
    /// readable and the territory colour still reaches the window's edges between the blocks.</summary>
    public static readonly Color ArenaScrim = Rgb(0x070d15);
    public const float ArenaScrimEdge = 90;
    /// <summary>Empty-rank slots: how many, their alpha, the dash and gap (px).</summary>
    public const int ArenaGhostSlots = 3;
    public const float ArenaGhostAlpha = 0.16f;
    public const float ArenaDash = 6, ArenaDashGap = 5;
    /// <summary>Combat reactions: the front line's flare in and the defending edge's flash (s).</summary>
    public const double ArenaFlareSeconds = 0.35, ArenaHitSeconds = 0.7;

    /// <summary>How strongly the arena reads (shader gains; 0 = off).</summary>
    public sealed record ArenaLook(float Wash, float Pool, float LineCore, float LineGlow, float LineGain, float Band,
        float BandEdge, float Scrim, float Energy, float FlareGain, float HitGain, float Lift, float Ghost, float Saturation);

    /// <summary>The arena (b2, bold, the owner's pick): lit territories pooling toward the plates and the hand, a strong full-width line
    /// with energy where the colours meet, brass-edged ranks, a flare on attack and a flash on damage.</summary>
    public static readonly ArenaLook Arena = new(Wash: 0.20f, Pool: 0.26f, LineCore: 1.8f, LineGlow: 20f, LineGain: 1.0f,
        Band: 0.075f, BandEdge: 0.32f, Scrim: 0.3f, Energy: 0.45f, FlareGain: 1.1f, HitGain: 0.85f, Lift: 0.08f, Ghost: 1f, Saturation: 0.72f);

    public static Color Rgb(int rgb) => new(((rgb >> 16) & 0xff) / 255f, ((rgb >> 8) & 0xff) / 255f, (rgb & 0xff) / 255f);
}
