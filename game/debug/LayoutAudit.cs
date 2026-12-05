using Godot;
using Majik.Client.Game.Table;
using Majik.Client.Game.Theme;
using Majik.Client.Presentation.Prompts;
using Majik.Client.Ui.Audit;
using Majik.Client.Ui.Board;
using Majik.Client.Ui.Layout;
using MatchScreen = Majik.Client.Game.Scenes.Match;

namespace Majik.Client.Game.Debug;

/// <summary>
/// Layer 1 of the visual check (debug only): measures the settled frame (rects, fonts, colours
/// from the theme, card glows) into an <see cref="AuditFrame"/> and lets
/// <see cref="LayoutAuditRules"/> judge it. Nothing here decides a rule.
/// </summary>
public static class LayoutAudit
{
    /// <summary>The colour under text with no panel of its own: the table's brightest (centre)
    /// colour, the worst case for light text.</summary>
    public static readonly Color TableBase = Tokens.TableCentre;

    public static IReadOnlyList<AuditFinding> Run(SceneTree tree, string scene)
    {
        var frame = Collect(tree, scene);
        // #28: how many painted buttons the outline check measured, and the worst ring offset.
        var skins = frame.Nodes.Where(n => n.Area == LayoutAuditRules.ButtonSkinArea).ToList();
        if (skins.Count > 0)
            GD.Print($"[outline] {scene}: {skins.Count} button(s), worst ring offset {skins.Max(n => n.OutlineError):0.00} px");
        return LayoutAuditRules.Check(frame);
    }

    public static AuditFrame Collect(SceneTree tree, string scene)
    {
        var root = tree.Root;
        var visible = root.GetVisibleRect();
        var viewport = new Box(visible.Position.X, visible.Position.Y, visible.Size.X, visible.Size.Y);
        var win = root.Size;
        var cs = root.ContentScaleSize;
        var stretch = (cs.X > 0 ? Mathf.Min(win.X / (float)cs.X, win.Y / (float)cs.Y) : 1f) * root.ContentScaleFactor;
        var match = tree.CurrentScene as MatchScreen;
        var nodes = new List<AuditNode>();
        _table = tree.CurrentScene == null ? null : Descendants(tree.CurrentScene).OfType<TableBackground>().FirstOrDefault();
        // The arena (#27) is a shader, not a gradient: read what is on screen under the text instead.
        var arena = tree.CurrentScene == null ? null : Descendants(tree.CurrentScene).OfType<Majik.Client.Game.Table.ArenaSurface>().FirstOrDefault(a => a.IsVisibleInTree());
        _shot = arena == null ? null : root.GetTexture().GetImage();
        _shotScale = _shot == null ? 1f : _shot.GetWidth() / Mathf.Max(1f, visible.Size.X);
        foreach (var child in root.GetChildren())
            Walk(child, new Ctx(match, stretch, false, false, false), nodes);
        if (match?.Board != null)
        {
            if (match.HiddenHandRect is { } hh)
                nodes.Add(new AuditNode("OppHandRow", AuditRole.Other, new Box(hh.Position.X, hh.Position.Y, hh.Size.X, hh.Size.Y)) { Area = "hidden-hand" });
            // #77: the floating preview, the card it previews and the action cluster (preview-clear).
            static Box B(Rect2 r) => new(r.Position.X, r.Position.Y, r.Size.X, r.Size.Y);
            nodes.Add(new AuditNode("ActionCluster", AuditRole.Other, B(match.ClusterRect)) { Area = LayoutAuditRules.ActionClusterArea });
            if (match.PreviewShown is { } shown)
            {
                nodes.Add(new AuditNode(PathOf(match.PreviewLayer), AuditRole.Other, B(shown.Overlay)) { Area = LayoutAuditRules.PreviewOverlayArea });
                if (shown.Anchor is { } anchor)
                    nodes.Add(new AuditNode("Preview#anchor", AuditRole.Other, B(anchor)) { Area = LayoutAuditRules.PreviewAnchorArea });
            }
            var i = 0;
            foreach (var (from, to) in match.Arrows.GlobalSegments())
                nodes.Add(new AuditNode($"Arrow{i++}", AuditRole.Other, new Box(0, 0, 0, 0)) { Segment = (from.X, from.Y, to.X, to.Y) });
        }

        AuditPrompt? prompt = null;
        IReadOnlyDictionary<Guid, IReadOnlySet<CardGlow>>? allowed = null;
        if (match?.Vm is { } vm && match.Board != null)
        {
            var p = vm.Ended == null && !vm.IsSubmitting ? vm.CurrentPrompt : null;
            var modal = match.ModalLayer.GetChildren().OfType<Control>().Any(c => c.Visible);
            var focus = root.GuiGetFocusOwner();
            var primary = match.Cluster.Primary;
            var answers = (primary.IsVisibleInTree() && !primary.Disabled ? 1 : 0)
                + Descendants(match.ModalLayer).OfType<BaseButton>().Count(b => b.IsVisibleInTree() && !b.Disabled && b.FocusMode != Control.FocusModeEnum.None)
                + Descendants(match.ModalLayer).OfType<CardNode>().Count(c => c.IsVisibleInTree() && c.FocusMode == Control.FocusModeEnum.All)
                + match.Board.LiveNodes.Count(n => n.IsVisibleInTree() && IsActionable(n.GlowKind) && !n.IsDim)
                + (match.YourPlate.IsSelectable ? 1 : 0) + (match.OppPlate.IsSelectable ? 1 : 0)
                // A lit graveyard / exile pile: its viewer answers (a cast, or a target in it, #92).
                + match.YourPlate.LitZones.Count() + match.OppPlate.LitZones.Count()
                // A secondary action that answers the prompt (Cancel the cast, Pay with N chosen).
                + match.Cluster.Secondary.Count(b => b.IsVisibleInTree() && !b.Disabled && b.Text != "Concede");
            if (p != null)
                prompt = new AuditPrompt(true, p.GetType().Name.Replace("Prompt", ""), primary.IsVisibleInTree(), primary.Text, answers,
                    modal, focus != null && match.ModalLayer.IsAncestorOf(focus));
            allowed = LayoutAuditRules.AllowedGlows(vm.View, p);
        }
        return new AuditFrame(scene, viewport, nodes, prompt, allowed);
    }

    private static bool IsActionable(CardGlow g) => g is CardGlow.Playable or CardGlow.Selectable or CardGlow.Chosen;

    private static IEnumerable<Node> Descendants(Node n)
    {
        foreach (var c in n.GetChildren())
        {
            yield return c;
            foreach (var d in Descendants(c)) yield return d;
        }
    }

    private readonly record struct Ctx(MatchScreen? Match, float Stretch, bool InModal, bool OnCard, bool InScroll, bool Disabled = false, Box? Clip = null, string? Area = null);

    /// <summary>The table drawn under the current screen (its gradient is the base under text).</summary>
    [ThreadStatic] private static TableBackground? _table;

    /// <summary>The frame as shown, while the arena is the background (null otherwise), and device px per logical px.</summary>
    [ThreadStatic] private static Image? _shot;
    [ThreadStatic] private static float _shotScale;

    private static void Walk(Node node, Ctx ctx, List<AuditNode> o)
    {
        if (node is CanvasItem { Visible: false }) return;
        if (node is Control angled && Alpha(angled) >= 0.05f && Tilted(angled) is { } tilted) o.Add(tilted);
        if (node is Window { Visible: false }) return;
        if (node is CanvasLayer { Visible: false }) return;
        if (ctx.Match != null && node == ctx.Match.ModalLayer) ctx = ctx with { InModal = true };
        if (node is Popup or Majik.Client.Game.Ui.ModalShell) ctx = ctx with { InModal = true };
        if (node is Control c && Alpha(c) >= 0.05f)
        {
            if (ctx.Clip is { } clip && Intersect(clip, BoxOf(c)) is not { Width: > 0, Height: > 0 }) return;
            if (ctx.Match?.AreaName(c) is { } area && !(c is CardNode { Visible: false }))
            {
                ctx = ctx with { Area = area };
                // #77: the preview floats over the board (and its arrows), under modals.
                if (area == "preview") o.Add(new AuditNode(PathOf(c), AuditRole.Other, BoxOf(c)) { Area = area, Overlay = true });
            }
            // A hand card's name tab is printed on the card but is the client's own label: audit it.
            if (ctx.OnCard && c is Label tabLabel && c.HasMeta("audit_area") && tabLabel.Text.Length > 0
                && Shown(c))
            {
                // A name bar is printed text: only the cut-name rule judges it (OnCard).
                var areaName = c.GetMeta("audit_area").AsString();
                o.Add(Displayed(TextOf(c, ctx) with { Area = areaName, OnCard = areaName == "name-bar" }, tabLabel));
            }
            // #23 / #26: keycaps beside their labels; P/T plaques against rules text and modal rows.
            if (node is Table.Keycap keycap && keycap.CapRect is { } cap && keycap.GetParent() is Button capped)
            {
                var kb = BoxOf(keycap);
                o.Add(new AuditNode(PathOf(keycap), AuditRole.Other, new Box(kb.X + cap.Position.X, kb.Y + cap.Position.Y, cap.Size.X, cap.Size.Y))
                    { Area = LayoutAuditRules.KeycapArea, Text = keycap.Key, InModal = ctx.InModal });
                var font = capped.GetThemeFont("font");
                var text = font.GetStringSize(capped.Text, HorizontalAlignment.Left, -1, capped.GetThemeFontSize("font_size"));
                var bb = BoxOf(capped);
                o.Add(new AuditNode(PathOf(capped) + "#label", AuditRole.Other,
                    new Box(bb.X + (bb.Width - text.X) / 2 + keycap.LabelShift, bb.Y + (bb.Height - text.Y) / 2, text.X, text.Y))
                    { Area = LayoutAuditRules.ButtonLabelArea, Text = capped.Text, InModal = ctx.InModal });
            }
            // #38: a board card's badges and (upright) name bar, for the badge-apart rule.
            if (node is CardNode boardCard && boardCard.Zone == BoardZone.Battlefield && !boardCard.Leaving && !boardCard.IsMoving && boardCard.Key != Guid.Empty)
            {
                foreach (var badge in boardCard.ShownBadges)
                    o.Add(new AuditNode(PathOf(badge), AuditRole.Other, BoxOf(badge))
                        { Area = LayoutAuditRules.BoardBadgeArea, Key = boardCard.Key, Group = boardCard.Pile });
                if (boardCard.NameBarBox is { } bar && Mathf.Abs(Mathf.Wrap(boardCard.RotationDegrees, -180, 180)) < 0.5f)
                {
                    var t = boardCard.GetGlobalTransformWithCanvas();
                    var a = t * bar.Position;
                    var b = t * bar.End;
                    o.Add(new AuditNode(PathOf(boardCard) + "#name", AuditRole.Other, new Box(Mathf.Min(a.X, b.X), Mathf.Min(a.Y, b.Y), Mathf.Abs(b.X - a.X), Mathf.Abs(b.Y - a.Y)))
                        { Area = LayoutAuditRules.NameBarBoxArea, Key = boardCard.Key, Group = boardCard.Pile });
                }
            }
            if (node is CardNode plaqued && !plaqued.Leaving && !plaqued.IsMoving)
            {
                // A modal tile or preview has no board key: its node id pairs its plaque and rules text.
                var key = plaqued.Key != Guid.Empty ? plaqued.Key : new Guid((int)(plaqued.GetInstanceId() & 0x7fffffff), 0, 0, new byte[8]);
                foreach (var plaque in new[] { plaqued.PlaqueBadge, plaqued.LoyaltyBadge })
                    if (plaque != null && plaque.IsVisibleInTree())
                        o.Add(new AuditNode(PathOf(plaque), AuditRole.Other, BoxOf(plaque))
                            { Area = LayoutAuditRules.PlaqueArea, Key = key, InModal = ctx.InModal });
                if (plaqued.RulesTextBox is { } rules)
                {
                    var t = plaqued.GetGlobalTransformWithCanvas();
                    Vector2[] p = [t * rules.Position, t * new Vector2(rules.End.X, rules.Position.Y), t * new Vector2(rules.Position.X, rules.End.Y), t * rules.End];
                    var x = p.Min(v => v.X);
                    var y = p.Min(v => v.Y);
                    o.Add(new AuditNode(PathOf(plaqued) + "#rules", AuditRole.Other, new Box(x, y, p.Max(v => v.X) - x, p.Max(v => v.Y) - y))
                        { Area = LayoutAuditRules.RulesArea, Key = key, InModal = ctx.InModal });
                }
            }
            if (node is CardNode card)
            {
                if (!card.Leaving && !ctx.OnCard) o.Add(Clipped(CardOf(card, ctx), ctx));
                ctx = ctx with { OnCard = true };
            }
            else if (!ctx.OnCard)
            {
                if (node is BaseButton b) o.Add(Clipped(ButtonOf(b, ctx), ctx));
            if (node is Button skinned && SkinOf(skinned, ctx) is { } skin) o.Add(skin);
                else if (node is Label or RichTextLabel)
                    o.Add(Clipped(TextOf(c, ctx), ctx) with { BannerIn = BannerOf(c), Area = ctx.Area });
            }
            if (ctx.Match?.ColumnName(c) is { } column)
                o.Add(new AuditNode(PathOf(c), AuditRole.Other, BoxOf(c)) { Column = column });
        }
        // Inside a scroll container only the part in its viewport is on screen: measure that part
        // (a node scrolled fully out of view is not drawn, so it is not measured).
        if (node is ScrollContainer sc) ctx = ctx with { InScroll = true, Clip = Intersect(ctx.Clip, BoxOf(sc)) };
        if (node is BaseButton { Disabled: true }) ctx = ctx with { Disabled = true };
        foreach (var child in node.GetChildren()) Walk(child, ctx, o);
    }

    // Text or a 1 px line drawn by a Control under a non-axis-aligned transform (no-rotated-text).
    // A card face is baked upright inside a SubViewport, so its nodes report an upright transform;
    // a card mid-move (a tween) is exempt.
    private static AuditNode? Tilted(Control c)
    {
        var text = c switch { Label l => l.Text, RichTextLabel r => r.GetParsedText(), _ => null };
        var thin = c is Panel or PanelContainer && c.GetThemeStylebox("panel") is StyleBoxFlat f
            && Math.Max(Math.Max(f.BorderWidthLeft, f.BorderWidthRight), Math.Max(f.BorderWidthTop, f.BorderWidthBottom)) == 1;
        if (string.IsNullOrWhiteSpace(text) && !thin) return null;
        var degrees = Mathf.RadToDeg(c.GetGlobalTransformWithCanvas().Rotation);
        var m = Math.Abs(degrees % 90f);
        if (Math.Min(m, 90f - m) <= LayoutAuditRules.AxisToleranceDegrees) return null;
        for (Node? p = c; p != null; p = p.GetParent())
            if (p is CardNode { IsMoving: true }) return null;
        return new AuditNode(PathOf(c), AuditRole.Other, BoxOf(c))
        {
            Text = string.IsNullOrWhiteSpace(text) ? null : text, ThinLine = string.IsNullOrWhiteSpace(text) && thin, Angle = degrees,
        };
    }

    // A banner names its column in the "banner_in" meta (on it or its panel).
    private static string? BannerOf(Control c) =>
        c.HasMeta("banner_in") ? c.GetMeta("banner_in").AsString()
        : c.GetParent() is Control p && p.HasMeta("banner_in") ? p.GetMeta("banner_in").AsString() : null;

    private static AuditNode Clipped(AuditNode n, Ctx ctx) =>
        ctx.Clip is { } clip && Intersect(clip, n.Rect) is { } r ? n with { Rect = r } : n;

    private static Box? Intersect(Box? a, Box b)
    {
        if (a is not { } x) return b;
        var left = Math.Max(x.X, b.X);
        var top = Math.Max(x.Y, b.Y);
        var w = Math.Min(x.Right, b.Right) - left;
        var h = Math.Min(x.Bottom, b.Bottom) - top;
        return new Box(left, top, Math.Max(0, w), Math.Max(0, h));
    }

    private static AuditNode CardOf(CardNode n, Ctx ctx)
    {
        var region = ctx.Match?.Board.RegionOf(n.Key) is { } r ? Offset(r, ctx.Match.Board) : (Box?)null;
        return new AuditNode(PathOf(n), AuditRole.Card, BoxOf(n))
        {
            Interactive = n.MouseFilter != Control.MouseFilterEnum.Ignore,
            InModal = ctx.InModal,
            Zone = n.Zone,
            Key = n.Key == Guid.Empty ? null : n.Key,
            Glow = n.GlowKind,
            GlowColour = n.GlowColourName,
            Dim = n.IsDim,
            Clickable = IsActionable(n.GlowKind),
            Moving = n.IsMoving,
            OffTarget = !ctx.InModal && n.OffTarget,
            Region = ctx.InModal ? null : region,
            Group = n.Pile,
            Raised = n.Zone == BoardZone.Hand && (n.HasFocus() || ctx.Match?.Board.HoverKey == n.Key),
        };
    }

    private static Box Offset(Box r, Control board)
    {
        var o = board.GetGlobalRect().Position;
        return new Box(r.X + o.X, r.Y + o.Y, r.Width, r.Height);
    }

    // #28: a painted button as drawn: its shape inside the hit area, the ring's distance from the
    // shape's edge (OutlineCheck at this size, device scale and sub-pixel position) and where its
    // label's capitals are (Godot centres the line box in the content rect).
    private static AuditNode? SkinOf(Button b, Ctx ctx)
    {
        if (!b.IsVisibleInTree() || b.Modulate.A <= 0) return null;
        var mode = b.GetDrawMode();
        var name = b.Disabled ? "disabled" : mode switch
        {
            BaseButton.DrawMode.Pressed or BaseButton.DrawMode.HoverPressed => "pressed",
            BaseButton.DrawMode.Hover => "hover",
            _ => "normal",
        };
        if (b.GetThemeStylebox(name) is not ButtonBox box) return null;
        var k = Scale(b);
        var r = BoxOf(b);
        var device = k * ctx.Stretch;
        var shape = box.ShapeRect(new Rect2(0, 0, b.Size.X, b.Size.Y));
        var g = Majik.Client.Ui.Paint.ButtonSkin.Geometry(box.Look, box.State, b.Size.X, b.Size.Y, 1);
        var origin = b.GetGlobalTransformWithCanvas().Origin * ctx.Stretch;
        var error = Majik.Client.Ui.Paint.OutlineCheck.Measure(box.Look, box.State, b.Size.X, b.Size.Y, device,
            origin.X - Mathf.Floor(origin.X), origin.Y - Mathf.Floor(origin.Y)).MaxError;
        Box? caps = null;
        if (b.Text.Length > 0)
        {
            var font = b.GetThemeFont("font");
            var size = b.GetThemeFontSize("font_size");
            var w = font.GetStringSize(b.Text, HorizontalAlignment.Left, -1, size).X;
            var left = box.ContentMarginLeft;
            var top = box.ContentMarginTop;
            var cw = b.Size.X - left - box.ContentMarginRight;
            var ch = b.Size.Y - top - box.ContentMarginBottom;
            var line = font.GetAscent(size) + font.GetDescent(size);
            var baseline = top + (ch - line) / 2 + font.GetAscent(size);
            var cap = size * (font.ResourcePath.Contains("Marcellus") || (font is FontVariation fv && fv.BaseFont?.ResourcePath.Contains("Marcellus") == true)
                ? Tokens.CapHeightMarcellus : Tokens.CapHeightInter);
            var x = b.Alignment == HorizontalAlignment.Left ? left : left + (cw - w) / 2;
            caps = new Box(r.X + x * k, r.Y + (baseline - cap) * k, w * k, cap * k);
        }
        return new AuditNode(PathOf(b) + "/#skin", AuditRole.Other, r)
        {
            Area = LayoutAuditRules.ButtonSkinArea, Text = b.Text, InModal = ctx.InModal, InScroll = ctx.InScroll,
            // Clickable, not Interactive: the button's own node is the one the overlap rules judge.
            Clickable = b.MouseFilter != Control.MouseFilterEnum.Ignore || b.FocusMode != Control.FocusModeEnum.None,
            ButtonShape = new Box(r.X + shape.Position.X * k, r.Y + shape.Position.Y * k, shape.Size.X * k, shape.Size.Y * k),
            ButtonFace = new Box(r.X + g.Face.X * k, r.Y + g.Face.Y * k, g.Face.W * k, (g.Outer.Y + g.Outer.H - g.LipHeight - g.Face.Y) * k),
            RingWidth = box.Look.RingWidth * k, OutlineError = error, LabelCaps = caps,
        };
    }

    private static AuditNode ButtonOf(BaseButton b, Ctx ctx)
    {
        var text = b is Button btn ? btn.Text : "";
        var size = b.GetThemeFontSize("font_size");
        var colour = b.Disabled ? b.GetThemeColor("font_disabled_color") : b.GetThemeColor("font_color");
        var overflows = false;
        if (b is Button bt && text.Length > 0 && (bt.ClipText || bt.TextOverrunBehavior != TextServer.OverrunBehavior.NoTrimming))
        {
            var font = bt.GetThemeFont("font");
            var style = bt.GetThemeStylebox("normal");
            var width = font.GetMultilineStringSize(text, HorizontalAlignment.Left, -1, size).X;
            overflows = width > bt.Size.X - (style?.GetMinimumSize().X ?? 0) + 1;
        }
        return new AuditNode(PathOf(b), AuditRole.Button, BoxOf(b))
        {
            Interactive = b.MouseFilter != Control.MouseFilterEnum.Ignore || b.FocusMode != Control.FocusModeEnum.None,
            Disabled = b.Disabled,
            InModal = ctx.InModal,
            InScroll = ctx.InScroll,
            Text = text,
            FontLogicalPx = size * Scale(b),
            FontPx = text.Length > 0 ? size * Scale(b) * ctx.Stretch : 0,
            Foreground = Tint(colour, b),
            Background = Background(b, includeSelf: true),
            Overflows = overflows,
        };
    }

    // Visible and not faded out (a tapped card's sideways name bar is transparent: its upright name shows).
    private static bool Shown(CanvasItem c)
    {
        for (Node? n = c; n is CanvasItem item; n = n.GetParent())
            if (!item.Visible || item.Modulate.A < 0.05f || item.SelfModulate.A < 0.05f && n == c) return false;
        return true;
    }

    // The text as the player sees it: a label Godot trims (more lines than it shows, or a word wider
    // than the label) is reported with the ellipsis it displays.
    private static AuditNode Displayed(AuditNode n, Label l)
    {
        if (l.TextOverrunBehavior == TextServer.OverrunBehavior.NoTrimming || n.Text is not { } text) return n;
        var font = l.LabelSettings?.Font ?? l.GetThemeFont("font");
        var size = l.LabelSettings?.FontSize ?? l.GetThemeFontSize("font_size");
        var inner = l.Size.X - (l.GetThemeStylebox("normal")?.GetMinimumSize().X ?? 0);
        var wide = text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Any(w => font.GetStringSize(w, HorizontalAlignment.Left, -1, size).X > inner + 1);
        var cut = wide || l.MaxLinesVisible >= 0 && l.GetLineCount() > l.MaxLinesVisible
            || l.AutowrapMode == TextServer.AutowrapMode.Off && font.GetStringSize(text, HorizontalAlignment.Left, -1, size).X > inner + 1;
        return cut && !text.EndsWith('…') ? n with { Text = text + "…" } : n;
    }

    private static AuditNode TextOf(Control c, Ctx ctx)
    {
        string text;
        int size;
        Color colour;
        bool overflows;
        if (c is Label l)
        {
            text = l.Text;
            size = l.LabelSettings?.FontSize ?? l.GetThemeFontSize("font_size");
            colour = l.LabelSettings?.FontColor ?? l.GetThemeColor("font_color");
            if (l.AutowrapMode != TextServer.AutowrapMode.Off || l.MaxLinesVisible >= 0)
                overflows = l.GetVisibleLineCount() < l.GetLineCount();
            else
            {
                var font = l.LabelSettings?.Font ?? l.GetThemeFont("font");
                var w = font.GetMultilineStringSize(text, HorizontalAlignment.Left, -1, size).X;
                overflows = w > l.Size.X + 1;
            }
        }
        else
        {
            var r = (RichTextLabel)c;
            text = r.GetParsedText();
            size = r.GetThemeFontSize("normal_font_size");
            colour = r.GetThemeColor("default_color");
            overflows = !r.ScrollActive && r.GetContentHeight() > r.Size.Y + 1;
        }
        return new AuditNode(PathOf(c), AuditRole.Text, BoxOf(c))
        {
            Disabled = ctx.Disabled,
            InModal = ctx.InModal,
            InScroll = ctx.InScroll,
            Text = text,
            FontLogicalPx = size * Scale(c),
            FontPx = size * Scale(c) * ctx.Stretch,
            Foreground = Tint(colour, c),
            Background = Background(c, includeSelf: c is Label),
            Overflows = overflows && text.Trim().Length > 0,
        };
    }

    // ── Measuring helpers ──
    private static float Scale(CanvasItem c) => c.GetGlobalTransformWithCanvas().Scale.Y;

    /// <summary>The axis-aligned bounds of the control as drawn (rotation and scale included).</summary>
    private static Box BoxOf(Control c)
    {
        var t = c.GetGlobalTransformWithCanvas();
        var s = c.Size;
        Vector2[] corners = [t * Vector2.Zero, t * new Vector2(s.X, 0), t * new Vector2(0, s.Y), t * s];
        var minX = corners.Min(p => p.X);
        var minY = corners.Min(p => p.Y);
        return new Box(minX, minY, corners.Max(p => p.X) - minX, corners.Max(p => p.Y) - minY);
    }

    private static float Alpha(CanvasItem c)
    {
        var a = c.SelfModulate.A;
        for (Node? n = c; n is CanvasItem ci; n = n.GetParent()) a *= ci.Modulate.A;
        return a;
    }

    /// <summary>The theme colour as drawn: tinted by every modulate above it.</summary>
    private static Rgba Tint(Color colour, CanvasItem c)
    {
        var m = c.SelfModulate;
        for (Node? n = c; n is CanvasItem ci; n = n.GetParent()) m *= ci.Modulate;
        var t = colour * m;
        return new Rgba(t.R, t.G, t.B, Mathf.Clamp(t.A, 0, 1));
    }

    private static Color Rgb(Majik.Client.Ui.Paint.Rgba c) => new(c.R, c.G, c.B, c.A);

    /// <summary>The panels under the node (theme style boxes, colour rects), composited over the table.</summary>
    private static Rgba Background(Control c, bool includeSelf)
    {
        var layers = new List<Rgba>();
        for (Node? n = includeSelf ? c : c.GetParent(); n != null; n = n.GetParent())
        {
            if (n is not Control p || !p.Visible) continue;
            Color? fill = p switch
            {
                BaseButton b when b.GetThemeStylebox(b.Disabled ? "disabled" : b.ButtonPressed ? "pressed" : "normal") is ButtonBox bb
                    => Rgb(Majik.Client.Ui.Paint.ButtonSkin.FaceColour(bb.Look, bb.State)),
                BaseButton b => (b.GetThemeStylebox(b.Disabled ? "disabled" : "normal") as StyleBoxFlat) is { DrawCenter: true } f ? f.BgColor : null,
                PanelContainer or Panel => (p.GetThemeStylebox("panel") as StyleBoxFlat) is { DrawCenter: true } f ? f.BgColor : null,
                Label => (p.GetThemeStylebox("normal") as StyleBoxFlat) is { DrawCenter: true } f ? f.BgColor : null,
                ColorRect r => r.Color,
                _ => null,
            };
            if (fill is { } colour)
            {
                var t = Tint(colour, p);
                layers.Add(t);
            }
        }
        layers.Reverse();
        // Over the arena, unless an opaque fill covers it: the colour on screen just outside the
        // rect (the frame already holds the translucent panels, so they are not composited again).
        if (_shot != null && !layers.Any(l => l.A >= 0.95f) && ShotUnder(BoxOf(c)) is { } shown) return shown;
        var table = TableUnder(BoxOf(c));
        return Contrast.Composite(new Rgba(table.R, table.G, table.B), layers);
    }

    /// <summary>The brightest table colour under the rect (its radial gradient sampled at the
    /// centre and corners), or <see cref="TableBase"/> on a screen without a table.</summary>
    private static Rgba? ShotUnder(Box r)
    {
        if (_shot == null) return null;
        // A ring just outside the rect, so the text's own glyphs are never read as its background;
        // the median of the ring, so a neighbouring badge or card edge does not decide it.
        const float m = 3f;
        float x0 = r.X - m, y0 = r.Y - m, x1 = r.Right + m, y1 = r.Bottom + m;
        var ring = new List<Color>();
        foreach (var (x, y) in new[] { (x0, y0), (x1, y0), (x0, y1), (x1, y1), (r.CentreX, y0), (r.CentreX, y1), (x0, r.CentreY), (x1, r.CentreY) })
        {
            var px = Mathf.Clamp((int)(x * _shotScale), 0, _shot.GetWidth() - 1);
            var py = Mathf.Clamp((int)(y * _shotScale), 0, _shot.GetHeight() - 1);
            ring.Add(_shot.GetPixel(px, py));
        }
        var c = ring.OrderBy(k => k.Luminance).ElementAt(ring.Count / 2);
        return new Rgba(c.R, c.G, c.B);
    }

    private static Color TableUnder(Box r)
    {
        if (_table is not { Texture: GradientTexture2D tex } t || !GodotObject.IsInstanceValid(t)) return TableBase;
        var rect = t.GetGlobalRect();
        if (rect.Size.X <= 0 || rect.Size.Y <= 0) return TableBase;
        var best = TableBase;
        var bestLum = -1f;
        foreach (var p in new[] { new Vector2(r.CentreX, r.CentreY), new Vector2(r.X, r.Y), new Vector2(r.Right, r.Y), new Vector2(r.X, r.Bottom), new Vector2(r.Right, r.Bottom) })
        {
            var uv = (p - rect.Position) / rect.Size;
            var d = uv.DistanceTo(tex.FillFrom) / tex.FillTo.DistanceTo(tex.FillFrom);
            var c = tex.Gradient.Sample(Mathf.Clamp(d, 0, 1));
            var lum = c.Luminance;
            if (lum > bestLum) { bestLum = lum; best = c; }
        }
        return best;
    }

    private static string PathOf(Node n)
    {
        var parts = new List<string>();
        for (Node? x = n; x != null && x.GetParent() != null; x = x.GetParent())
            parts.Add(x is CardNode cn && cn.Key != Guid.Empty ? $"{x.Name}[{cn.Face.Name}]" : x.Name.ToString());
        parts.Reverse();
        return string.Join("/", parts);
    }
}
