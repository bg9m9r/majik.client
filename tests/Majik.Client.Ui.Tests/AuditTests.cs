using Majik.Client.Presentation.Prompts;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Client.Presentation.Match;
using Majik.Client.Ui.Audit;
using Majik.Client.Ui.Board;
using Majik.Client.Ui.Layout;

namespace Majik.Client.Ui.Tests;

public class ContrastTests
{
    [Fact]
    public void BlackOnWhite_Is21To1() =>
        Contrast.Ratio(new Rgba(0, 0, 0), new Rgba(1, 1, 1)).Should().BeApproximately(21, 0.01);

    [Fact]
    public void SameColour_Is1To1() =>
        Contrast.Ratio(Rgba.FromHex(0x336699), Rgba.FromHex(0x336699)).Should().BeApproximately(1, 0.001);

    [Fact]
    public void KnownPair_MatchesWcag() =>
        // #777777 on white is the textbook 4.48:1.
        Contrast.Ratio(Rgba.FromHex(0x777777), new Rgba(1, 1, 1)).Should().BeApproximately(4.48, 0.01);

    [Fact]
    public void TranslucentText_IsCompositedFirst() =>
        Contrast.Ratio(new Rgba(1, 1, 1, 0.5f), new Rgba(0, 0, 0)).Should().BeLessThan(Contrast.Ratio(new Rgba(1, 1, 1), new Rgba(0, 0, 0)));

    [Fact]
    public void Composite_LayersBottomFirst()
    {
        var c = Contrast.Composite(new Rgba(1, 1, 1), [new Rgba(0, 0, 0, 0.5f)]);
        c.R.Should().BeApproximately(0.5f, 0.001f);
        c.A.Should().Be(1);
    }

    [Fact]
    public void LargeText_Needs3To1() => Contrast.Required(26).Should().Be(Contrast.Large);
}

public class LayoutAuditRulesTests
{
    private static readonly Box Screen = new(0, 0, 1440, 900);

    private static IReadOnlyList<AuditFinding> Check(params AuditNode[] nodes) =>
        LayoutAuditRules.Check(new AuditFrame("t", Screen, nodes, null));

    private static AuditNode Button(string path, Box r) => new(path, AuditRole.Button, r) { Interactive = true, Text = path };

    private static AuditNode Card(string path, Box r, BoardZone zone = BoardZone.Battlefield, Guid? key = null) =>
        new(path, AuditRole.Card, r) { Interactive = true, Zone = zone, Key = key ?? Guid.NewGuid() };

    private static AuditNode Text(string text, float px = 14, Rgba? fg = null, Rgba? bg = null) =>
        new("label", AuditRole.Text, new Box(10, 10, 100, 20))
        {
            Text = text, FontPx = px, FontLogicalPx = px, Foreground = fg ?? new Rgba(1, 1, 1), Background = bg ?? new Rgba(0, 0, 0),
        };

    private static AuditNode Column(string name, Box r) => new($"col-{name}", AuditRole.Other, r) { Column = name };

    [Fact]
    public void DefectText_InTheLogOrHeadline_IsAHardFinding()
    {
        Check(Text("Engine prompt defect (no prompt model for [X])")).Should().ContainSingle(f => f.Rule == LayoutAuditRules.NoDefectText);
        Check(Text("UnknownPrompt")).Should().ContainSingle(f => f.Rule == LayoutAuditRules.NoDefectText);
        Check(Text("Bot casts Lightning Bolt")).Should().BeEmpty();
    }

    [Fact]
    public void DefectText_IsExpected_OnlyInTheUnknownPromptScene() =>
        LayoutAuditRules.Check(new AuditFrame("60-unknown-prompt", Screen, [Text("Engine prompt defect")], null))
            .Should().NotContain(f => f.Rule == LayoutAuditRules.NoDefectText);

    [Fact]
    public void StackAndLogColumns_MustNotIntersect()
    {
        Check(Column("stack", new Box(1000, 40, 200, 500)), Column("log", new Box(1190, 40, 120, 500)))
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.ColumnsApart);
        Check(Column("stack", new Box(1000, 40, 180, 500)), Column("log", new Box(1190, 40, 120, 500))).Should().BeEmpty();
    }

    [Fact]
    public void StackCard_OverTheLogColumn_IsAFinding() =>
        Check(Column("log", new Box(1190, 40, 120, 500)), Card("s", new Box(1100, 200, 140, 195), BoardZone.Stack))
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.ColumnsApart);

    [Fact]
    public void Banner_StaysInsideItsColumn()
    {
        var banner = new AuditNode("fizzled", AuditRole.Text, new Box(1150, 60, 120, 24)) { Text = "Fizzled", FontPx = 14, FontLogicalPx = 14,
            Foreground = new Rgba(1, 1, 1), Background = new Rgba(0, 0, 0), BannerIn = "stack" };
        Check(Column("stack", new Box(1000, 40, 180, 500)), banner).Should().ContainSingle(f => f.Rule == LayoutAuditRules.ColumnsApart);
        Check(Column("stack", new Box(1000, 40, 280, 500)), banner).Should().BeEmpty();
    }

    private static AuditNode Area(string name, Box r) => new($"area-{name}", AuditRole.Other, r) { Area = name };

    [Fact]
    public void Arrow_CrossingThePreview_IsAFinding()
    {
        var preview = Area("preview", new Box(10, 250, 200, 280));
        var across = new AuditNode("arrow", AuditRole.Other, new Box(0, 0, 0, 0)) { Segment = (600, 200, 20, 500) };
        Check(preview, across).Should().ContainSingle(f => f.Rule == LayoutAuditRules.ArrowsClear);
        var clear = across with { Segment = (600, 200, 600, 700) };
        Check(preview, clear).Should().BeEmpty();
    }

    [Fact]
    public void Arrow_UnderTheFloatingPreview_IsNotAFinding()
    {
        // #77: the preview is drawn over the board and its arrows.
        var preview = Area("preview", new Box(10, 250, 200, 280)) with { Overlay = true };
        var across = new AuditNode("arrow", AuditRole.Other, new Box(0, 0, 0, 0)) { Segment = (600, 200, 20, 500) };
        Check(preview, across).Should().NotContain(f => f.Rule == LayoutAuditRules.ArrowsClear);
    }

    [Fact]
    public void FloatingPreview_OverTheClusterTheLogOrItsCard_IsAFinding()
    {
        var overlay = Area(LayoutAuditRules.PreviewOverlayArea, new Box(600, 200, 380, 560));
        Check(overlay, Area(LayoutAuditRules.ActionClusterArea, new Box(900, 700, 500, 190)))
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.PreviewClear && f.Detail.Contains("action cluster"));
        Check(overlay, Column("log", new Box(950, 20, 200, 600)))
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.PreviewClear && f.Detail.Contains("log"));
        Check(overlay, Area(LayoutAuditRules.PreviewAnchorArea, new Box(500, 300, 140, 196)))
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.PreviewClear && f.Detail.Contains("card it previews"));
    }

    [Fact]
    public void TextUnderTheFloatingPreview_IsNotJudgedForContrast_ItsOwnTextIs()
    {
        // #77: a board label hidden under the preview reads the preview's frame as its background.
        var overlay = new AuditNode("Match/Preview", AuditRole.Other, new Box(600, 0, 380, 560)) { Area = LayoutAuditRules.PreviewOverlayArea };
        var dark = new Rgba(0.8f, 0.85f, 0.9f);
        var red = Rgba.FromHex(0xbd4a2b);
        var covered = Text("4 cards", 13, dark, red) with { Path = "Match/OppHand/count", Rect = new Box(700, 20, 60, 18) };
        var outside = covered with { Path = "Match/elsewhere", Rect = new Box(1100, 20, 60, 18) };
        var own = covered with { Path = "Match/Preview/note/label", Rect = new Box(620, 500, 300, 20) };
        Check(overlay, covered).Should().NotContain(f => f.Rule == LayoutAuditRules.TextContrast);
        Check(overlay, outside).Should().ContainSingle(f => f.Rule == LayoutAuditRules.TextContrast);
        Check(overlay, own).Should().ContainSingle(f => f.Rule == LayoutAuditRules.TextContrast);
        // A modal sits over the preview layer: its text is always judged.
        var modalText = covered with { Path = "Match/Modal/label", InModal = true };
        Check(overlay, modalText).Should().ContainSingle(f => f.Rule == LayoutAuditRules.TextContrast);
    }

    [Fact]
    public void FloatingPreview_OverBoardCards_IsAllowed()
    {
        // #77: the preview floats over the board by design; it covers cards, never the cluster.
        var overlay = Area(LayoutAuditRules.PreviewOverlayArea, new Box(600, 200, 380, 560));
        var preview = new AuditNode("preview", AuditRole.Card, new Box(600, 200, 380, 520)) { Area = "preview", Overlay = true };
        Check(overlay, preview, Card("bear", new Box(700, 300, 140, 196)), Area(LayoutAuditRules.ActionClusterArea, new Box(1000, 700, 400, 190)),
                Area(LayoutAuditRules.PreviewAnchorArea, new Box(440, 300, 140, 196)))
            .Should().BeEmpty();
    }

    [Fact]
    public void BattlefieldCard_UnderTheHiddenHand_IsAFinding()
    {
        var backs = Area("hidden-hand", new Box(700, 0, 300, 58));
        Check(backs, Card("land", new Box(900, 20, 72, 98))).Should().ContainSingle(f => f.Rule == LayoutAuditRules.HiddenHandClear);
        Check(backs, Card("land", new Box(900, 70, 72, 98))).Should().BeEmpty();
    }

    [Fact]
    public void HandTab_EndingInAnEllipsis_IsAHardFinding()
    {
        var tab = Text("Monast…") with { Area = "hand-tab" };
        Check(tab).Should().Contain(f => f.Rule == LayoutAuditRules.NoTruncatedTab && f.Severity == Severity.Hard);
        Check(Text("Monastery") with { Area = "hand-tab" }).Should().BeEmpty();
    }

    [Fact]
    public void TextOrAHairline_DrawnAtAnAngle_IsAHardFinding()
    {
        // A rotated Control rasterises its text and 1 px lines at an angle (wobbling glyphs,
        // stair-stepped lines): card faces are baked upright instead.
        var tilted = Text("Lightning Bolt") with { Angle = 4.5f };
        Check(tilted).Should().ContainSingle(f => f.Rule == LayoutAuditRules.NoRotatedText && f.Severity == Severity.Hard);
        Check(Text("Lightning Bolt") with { Angle = 90f }).Should().NotContain(f => f.Rule == LayoutAuditRules.NoRotatedText);
        Check(Text("Lightning Bolt") with { Angle = 0.2f }).Should().NotContain(f => f.Rule == LayoutAuditRules.NoRotatedText);
        var line = new AuditNode("Hairline", AuditRole.Other, new Box(0, 0, 100, 100)) { Angle = 3f, ThinLine = true };
        Check(line).Should().ContainSingle(f => f.Rule == LayoutAuditRules.NoRotatedText);
    }

    [Fact]
    public void CardNameBar_CutWithAnEllipsis_IsAHardFinding()
    {
        var name = Text("Eidolon of the…") with { Area = "name-bar" };
        Check(name).Should().Contain(f => f.Rule == LayoutAuditRules.NoCutCardName && f.Severity == Severity.Hard);
        Check(Text("Eidolon of the Great Revel") with { Area = "name-bar" }).Should().BeEmpty();
    }

    [Fact]
    public void Ellipsis_OutsideTheLog_IsASoftFinding()
    {
        Check(Text("Choose a targ…")).Should().ContainSingle(f => f.Rule == LayoutAuditRules.Ellipsis && f.Severity == Severity.Warning);
        Check(Text("Arid Mesa is put…") with { Area = "log" }).Should().BeEmpty();
        Check(Text("Bot is deciding...")).Should().BeEmpty(); // three dots in copy are words, not a cut
        Check(Text("Bot is deciding…")).Should().BeEmpty();   // waiting copy (LayoutAuditRules.EllipsisCopy)
        Check(Text("Casting…")).Should().BeEmpty();
    }

    [Fact]
    public void TwoTexts_RunningIntoEachOther_IsAFinding()
    {
        var info = new AuditNode("info", AuditRole.Text, new Box(880, 600, 240, 20)) { Text = "You are casting Lightning Bolt", FontPx = 13, FontLogicalPx = 13,
            Foreground = new Rgba(1, 1, 1), Background = new Rgba(0, 0, 0) };
        var heading = info with { Path = "heading", Rect = new Box(1000, 610, 280, 26), Text = "Choose targets: any target" };
        Check(info, heading).Should().ContainSingle(f => f.Rule == LayoutAuditRules.TextApart);
        Check(info, heading with { Rect = new Box(1000, 640, 280, 26) }).Should().BeEmpty();
    }

    // #28: a painted button's ring is flush with its edge, its label clears the ring and sits on
    // the face's optical centre, and its hit area is at least 44 px tall and not much bigger.
    private static AuditNode Skin(Box hit, Box shape, Box? caps = null, float error = 0, bool interactive = true) =>
        new("menu/Play", AuditRole.Other, hit)
        {
            Area = LayoutAuditRules.ButtonSkinArea, ButtonShape = shape, RingWidth = 2,
            ButtonFace = shape with { Height = shape.Height - 4 },
            OutlineError = error, LabelCaps = caps, Clickable = interactive, Text = "Play",
        };

    [Fact]
    public void ButtonSkin_AGoodButton_HasNoFindings()
    {
        // Face 600..654 (lip 4): centre 627; caps 618..636.
        Check(Skin(new Box(100, 600, 260, 58), new Box(100, 600, 260, 58), new Box(200, 618, 60, 18))).Should().BeEmpty();
    }

    [Fact]
    public void ButtonSkin_ARingNotFlush_IsAHardFinding()
    {
        Check(Skin(new Box(100, 600, 260, 58), new Box(100, 600, 260, 58), error: 0.9f))
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.OutlineFlush && f.Severity == Severity.Hard);
    }

    [Fact]
    public void ButtonSkin_LabelTooCloseToTheRing_IsAHardFinding()
    {
        // 2 px ring + 6 px clearance: the label may start at 108.
        Check(Skin(new Box(100, 600, 260, 58), new Box(100, 600, 260, 58), new Box(105, 618, 60, 18)))
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.ButtonTextClear);
    }

    [Fact]
    public void ButtonSkin_LabelOffTheOpticalCentre_IsAHardFinding()
    {
        Check(Skin(new Box(100, 600, 260, 58), new Box(100, 600, 260, 58), new Box(200, 622, 60, 18)))
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.LabelCentred);
    }

    [Fact]
    public void ButtonSkin_HitArea_AtLeast44_AndNotMuchBiggerThanTheShape()
    {
        Check(Skin(new Box(100, 600, 60, 40), new Box(100, 600, 60, 40)))
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.ButtonHit);
        Check(Skin(new Box(100, 600, 60, 70), new Box(100, 620, 60, 30)))
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.ButtonHit);
        Check(Skin(new Box(100, 600, 60, 44), new Box(100, 608, 60, 28))).Should().BeEmpty();
        // A swatch that cannot be clicked (the gallery) is not held to the hit rule.
        Check(Skin(new Box(100, 600, 60, 30), new Box(100, 600, 60, 30), interactive: false)).Should().BeEmpty();
    }

    // #23: a button's label never runs into its keycap.
    [Fact]
    public void ButtonLabel_IntoItsKeycap_IsAHardFinding()
    {
        var cap = new AuditNode("cluster/Primary/Keycap", AuditRole.Other, new Box(1340, 780, 54, 24)) { Area = LayoutAuditRules.KeycapArea, Text = "Space" };
        var label = new AuditNode("cluster/Primary#label", AuditRole.Other, new Box(1100, 776, 250, 32)) { Area = LayoutAuditRules.ButtonLabelArea, Text = "Pay automatically" };

        Check(cap, label).Should().ContainSingle(f => f.Rule == LayoutAuditRules.KeycapClear);
        Check(cap, label with { Rect = new Box(1100, 776, 220, 32) }).Should().BeEmpty();
    }

    // #147: the keycap is at the button's left edge; the label runs into it from the right.
    [Fact]
    public void ButtonLabel_IntoALeftKeycap_IsAHardFinding()
    {
        var cap = new AuditNode("cluster/Primary/Keycap", AuditRole.Other, new Box(1034, 780, 64, 26)) { Area = LayoutAuditRules.KeycapArea, Text = "Space" };
        var label = new AuditNode("cluster/Primary#label", AuditRole.Other, new Box(1080, 776, 220, 32)) { Area = LayoutAuditRules.ButtonLabelArea, Text = "Pay automatically" };

        Check(cap, label).Should().ContainSingle(f => f.Rule == LayoutAuditRules.KeycapClear);
        Check(cap, label with { Rect = new Box(1108, 776, 220, 32) }).Should().BeEmpty();
    }

    // #38: on the board a card's badge (plaque, count, counters, tag, tap mark) never covers another
    // card's badge or name bar, unless both are in one pile or one overlapping row.
    [Fact]
    public void ABoardBadge_OverAnotherCardsBadgeOrNameBar_IsAHardFinding()
    {
        Guid clue = Guid.NewGuid(), drc = Guid.NewGuid();
        var count = new AuditNode("board/clue/count", AuditRole.Other, new Box(480, 400, 30, 18)) { Area = LayoutAuditRules.BoardBadgeArea, Key = clue };
        var plaque = new AuditNode("board/drc/pt", AuditRole.Other, new Box(476, 392, 38, 22)) { Area = LayoutAuditRules.BoardBadgeArea, Key = drc };
        Check(count, plaque).Should().ContainSingle(f => f.Rule == LayoutAuditRules.BadgeApart);

        var nameBar = new AuditNode("board/drc#name", AuditRole.Other, new Box(440, 396, 80, 20)) { Area = LayoutAuditRules.NameBarBoxArea, Key = drc };
        Check(count, nameBar).Should().ContainSingle(f => f.Rule == LayoutAuditRules.BadgeApart);

        Check(count, plaque with { Rect = new Box(476, 360, 38, 22) }).Should().BeEmpty("apart");
        Check(count, plaque with { Key = clue }).Should().BeEmpty("one card's own badges");
        Check(count with { Group = "pile:1" }, plaque with { Group = "pile:1" }).Should().BeEmpty("one pile");
    }

    // #26: a P/T plaque is never covered by another card in a modal row, nor over its own rules text.
    [Fact]
    public void ModalPlaque_UnderTheNextTile_IsAHardFinding()
    {
        var frog = Guid.NewGuid();
        var plaque = new AuditNode("modal/frog/pt", AuditRole.Other, new Box(780, 520, 34, 24)) { Area = LayoutAuditRules.PlaqueArea, Key = frog, InModal = true };
        var next = Card("modal/drum", new Box(806, 326, 150, 210), BoardZone.Modal) with { InModal = true };

        Check(plaque, next).Should().ContainSingle(f => f.Rule == LayoutAuditRules.BadgeClear);
        Check(plaque with { Rect = new Box(760, 510, 34, 24) }, next).Should().BeEmpty();
    }

    [Fact]
    public void Plaque_OverItsOwnRulesText_IsAHardFinding()
    {
        var bear = Guid.NewGuid();
        var plaque = new AuditNode("preview/bear/pt", AuditRole.Other, new Box(180, 540, 40, 26)) { Area = LayoutAuditRules.PlaqueArea, Key = bear };
        var rules = new AuditNode("preview/bear/rules", AuditRole.Other, new Box(30, 420, 180, 130)) { Area = LayoutAuditRules.RulesArea, Key = bear };

        Check(plaque, rules).Should().ContainSingle(f => f.Rule == LayoutAuditRules.BadgeClear);
        Check(plaque, rules with { Key = Guid.NewGuid() }).Should().BeEmpty("another card's text is the overlap rule's business");
    }

    [Fact]
    public void ControlInside_IsClean() => Check(Button("a", new Box(10, 10, 100, 40))).Should().BeEmpty();

    [Fact]
    public void ControlPastTheEdge_IsOffScreen() =>
        Check(Button("a", new Box(1400, 10, 100, 40))).Should().ContainSingle(f => f.Rule == LayoutAuditRules.OnScreen);

    [Fact]
    public void ControlInAScrollContainer_IsReachedByScrolling() =>
        Check(Button("a", new Box(10, 1000, 100, 40)) with { InScroll = true }).Should().BeEmpty();

    [Fact]
    public void HandCard_MayHangBelowTheEdge_ButKeepsItsMinimumVisible()
    {
        Check(Card("h", new Box(500, 900 - 195 * 0.7f, 140, 195), BoardZone.Hand)).Should().BeEmpty();
        Check(Card("h", new Box(500, 900 - 195 * 0.5f, 140, 195), BoardZone.Hand))
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.OnScreen);
    }

    [Fact]
    public void RevealedOpponentHandCard_PeeksOverTheTopEdge_ButShowsItsBottom()
    {
        // #33: a revealed card sits among the backs, only its bottom 58 px below the top edge.
        Check(Card("r", new Box(800, -42, 72, 100), BoardZone.OppHand)).Should().BeEmpty();
        Check(Card("r", new Box(800, -80, 72, 100), BoardZone.OppHand))
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.OnScreen);
        Check(Card("a", new Box(800, -42, 72, 100), BoardZone.OppHand), Card("b", new Box(845, -42, 72, 100), BoardZone.OppHand))
            .Should().NotContain(f => f.Rule == LayoutAuditRules.NoOverlap, "they overlap like the backs");
    }

    [Fact]
    public void VisibleFraction_IsTheShareOfHeightInView() =>
        LayoutAuditRules.VisibleFraction(new Box(0, 850, 10, 100), Screen).Should().BeApproximately(0.5f, 0.001f);

    [Fact]
    public void OverflowingText_IsClipped_UnlessOnACardOrScrolling()
    {
        Check(Text("Long words") with { Overflows = true }).Should().ContainSingle(f => f.Rule == LayoutAuditRules.NotClipped);
        Check(Text("Long words") with { Overflows = true, OnCard = true }).Should().BeEmpty();
        Check(Text("Long words") with { Overflows = true, InScroll = true }).Should().BeEmpty();
    }

    [Fact]
    public void OverlappingButtons_AreAFinding() =>
        Check(Button("a", new Box(0, 0, 100, 40)), Button("b", new Box(50, 10, 100, 40)))
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.NoOverlap);

    [Fact]
    public void TouchingEdges_AreNotAnOverlap() =>
        Check(Button("a", new Box(0, 0, 100, 40)), Button("b", new Box(100, 0, 100, 40))).Should().BeEmpty();

    [Fact]
    public void RaisedHandCard_MayCoverTheBoard_OtherHandCardsMayNot()
    {
        var land = Card("land", new Box(300, 600, 100, 140));
        Check(land, Card("hand", new Box(320, 650, 140, 195), BoardZone.Hand) with { Raised = true }).Should().BeEmpty();
        Check(land, Card("hand", new Box(320, 650, 140, 195), BoardZone.Hand))
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.NoOverlap);
    }

    [Fact]
    public void AllowedOverlaps_HandNeighboursStackModalAndPiles()
    {
        Check(Card("a", new Box(400, 700, 140, 195), BoardZone.Hand), Card("b", new Box(450, 700, 140, 195), BoardZone.Hand)).Should().BeEmpty();
        Check(Card("a", new Box(1000, 50, 120, 167), BoardZone.Stack), Card("b", new Box(1000, 90, 120, 167), BoardZone.Stack)).Should().BeEmpty();
        Check(Button("a", new Box(0, 0, 100, 40)) with { InModal = true }, Button("b", new Box(50, 10, 100, 40))).Should().BeEmpty();
        Check(Card("a", new Box(5, 5, 72, 100)) with { Group = "g" }, Card("b", new Box(15, 5, 72, 100)) with { Group = "g" }).Should().BeEmpty();
    }

    [Fact]
    public void ADescendant_DoesNotOverlapItsAncestor() =>
        Check(Button("a", new Box(0, 0, 100, 40)), Button("a/b", new Box(10, 10, 20, 20))).Should().BeEmpty();

    [Fact]
    public void SmallText_IsBelowTheFloor() =>
        Check(Text("tiny", px: 10)).Should().ContainSingle(f => f.Rule == LayoutAuditRules.FontFloor);

    [Fact]
    public void LowContrast_IsAFinding_ButNotWhenDisabledOrBehindAModal()
    {
        var grey = Rgba.FromHex(0x555555);
        var dark = Rgba.FromHex(0x333333);
        Check(Text("faint", fg: grey, bg: dark)).Should().ContainSingle(f => f.Rule == LayoutAuditRules.TextContrast);
        Check(Text("faint", fg: grey, bg: dark) with { Disabled = true }).Should().BeEmpty();
        Check(Text("faint", fg: grey, bg: dark), Button("m", new Box(500, 500, 50, 20)) with { InModal = true }).Should().BeEmpty();
    }

    [Fact]
    public void PendingPrompt_NeedsAnAnswerControlAndALabelledPrimary()
    {
        LayoutAuditRules.Check(new AuditFrame("t", Screen, [], new AuditPrompt(true, "Targets", true, "Pass", 1, false, false)))
            .Should().BeEmpty();
        LayoutAuditRules.Check(new AuditFrame("t", Screen, [], new AuditPrompt(true, "Targets", false, "", 0, true, false)))
            .Where(f => f.Rule == LayoutAuditRules.Answerable).Should().HaveCount(3);
    }

    [Fact]
    public void GlowColour_MustFollowTheFixedMeaning()
    {
        Check(Card("c", new Box(10, 10, 116, 162)) with { Glow = CardGlow.Playable, GlowColour = "gold" }).Should().BeEmpty();
        Check(Card("c", new Box(10, 10, 116, 162)) with { Glow = CardGlow.Blocking, GlowColour = "cyan" })
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.GlowColour);
    }

    [Fact]
    public void DimmedClickableCard_IsAFinding() =>
        Check(Card("c", new Box(10, 10, 116, 162)) with { Dim = true, Clickable = true })
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.DimClickable);

    [Fact]
    public void Highlights_MustMatchThePromptsIds()
    {
        var offered = Make.Card("Goblin Guide", land: false, highlight: CardHighlight.Playable);
        var other = Make.Card("Mountain");
        var view = Make.View() with { You = Make.View().You with { Hand = [offered, other] } };
        var allowed = LayoutAuditRules.AllowedGlows(view, Make.Priority(casts: [offered.InstanceId]));
        AuditNode Node(CardView c, CardGlow g) => Card(c.Name, new Box(10, 600, 140, 195), BoardZone.Hand, c.InstanceId)
            with { Glow = g, GlowColour = LayoutAuditRules.ColourOf(g) };

        LayoutAuditRules.Check(new AuditFrame("t", Screen, [Node(offered, CardGlow.Playable), Node(other, CardGlow.None)], null, allowed))
            .Should().BeEmpty();
        LayoutAuditRules.Check(new AuditFrame("t", Screen, [Node(offered, CardGlow.None), Node(other, CardGlow.Playable)], null, allowed))
            .Where(f => f.Rule == LayoutAuditRules.Highlights).Should().HaveCount(2);
    }

    [Fact]
    public void APlaneswalkerAnAttackerMayAttack_MayGlowAsATarget()
    {
        // Engine #3702: DefenderIds names the planeswalker; it is cyan while an attacker waits for its defender.
        var walker = Make.Card("Chandra, Torch of Defiance", land: false) with { Types = ["Planeswalker"] };
        var view = Make.View() with { Opponent = Make.View().Opponent with { NonLands = [walker] } };
        var attacker = Guid.NewGuid();
        var prompt = PromptClassifier.Classify(Make.Dto(nameof(DeclareAttackersCommand)) with
        {
            EligibleAttackerIds = [attacker],
            AttackOptions = [new AttackOptionDto(attacker, [Make.Bot, walker.InstanceId], false, false)],
        });
        LayoutAuditRules.AllowedGlows(view, prompt)[walker.InstanceId].Should().BeEquivalentTo([CardGlow.None, CardGlow.Selectable]);
        LayoutAuditRules.AllowedGlows(view, null)[walker.InstanceId].Should().BeEquivalentTo([CardGlow.None]);
    }

    [Fact]
    public void ManaOnlyLand_MayNotGlow()
    {
        var land = Make.Card("Mountain", highlight: CardHighlight.Playable, activatable: [Make.Ability("Mana")]);
        var view = Make.View() with { You = Make.View().You with { Lands = [land] } };
        LayoutAuditRules.AllowedGlows(view, null)[land.InstanceId].Should().BeEquivalentTo([CardGlow.None]);
    }

    [Fact]
    public void Orphans_AtOrigin_Moving_OutsideRegion_Duplicated()
    {
        var id = Guid.NewGuid();
        Check(Card("c", new Box(0, 0, 120, 167), BoardZone.Stack)).Should().ContainSingle(f => f.Rule == LayoutAuditRules.Orphaned);
        Check(Card("c", new Box(10, 10, 120, 167)) with { Moving = true }).Should().ContainSingle(f => f.Rule == LayoutAuditRules.Orphaned);
        Check(Card("c", new Box(10, 10, 120, 167)) with { Region = new Box(900, 40, 180, 500) })
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.Orphaned);
        Check(Card("a", new Box(10, 10, 120, 167), BoardZone.Stack, id), Card("b", new Box(10, 60, 120, 167), BoardZone.Stack, id))
            .Should().ContainSingle(f => f.Rule == LayoutAuditRules.Orphaned);
    }
}
