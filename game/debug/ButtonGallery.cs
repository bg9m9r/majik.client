using Godot;
using Majik.Client.Game.Autoload;
using Majik.Client.Game.Theme;
using static Majik.Client.Game.Theme.UiKit;
using V = Majik.Client.Game.Theme.NightglassTheme.V;

namespace Majik.Client.Game.Debug;

/// <summary>
/// Debug (gallery scene "buttons", #28): every button variant in every state, side by side, drawn
/// by the real theme. A state is forced by giving the button that state's own style box as its
/// "normal" one (and its font colour); focus adds the focus box over it, as Godot draws it. With
/// <c>--button-sheets=dir</c> it also writes 400% crops of each swatch's two ends.
/// </summary>
public partial class ButtonGallery : Control
{
    public static readonly string[] States = ["rest", "hover", "pressed", "focus", "disabled", "on"];

    /// <summary>A variant: its name, theme variation, size, label, keycap, and whether it toggles.</summary>
    public sealed record Variant(string Name, string? Type, Vector2 Size, string Label, string? Key = null, bool Toggles = false, int Part = 0);

    public static readonly Variant[] Variants =
    [
        new("primary", V.Primary, new(300, Tokens.PrimaryHeight), "Pass", "Space"),
        new("primary 64", V.Primary, new(260, 64), "Play again"),
        new("modal primary", V.Primary, new(200, 56), "Confirm"),
        new("combat", V.Attack, new(300, Tokens.PrimaryHeight), "Attack", "Space"),
        new("block", V.Block, new(300, Tokens.PrimaryHeight), "Block", "Space"),
        new("secondary", V.Secondary, new(200, 52), "Change decks"),
        new("secondary + key", V.Secondary, new(200, 52), "Cancel", "Esc"),
        new("destructive", V.Destructive, new(130, Tokens.PillHeight), "Concede"),
        new("small (default)", null, new(130, Tokens.PillHeight), "Cancel"),
        new("small + key", null, new(130, Tokens.PillHeight), "Cancel", "Esc"),
        new("off", V.Off, new(240, 52), "Deck builder · later"),
        new("tile", V.Tile, new(280, 72), "Burn", Toggles: true),
        new("toggle", V.Chip, new(160, Tokens.PillHeight), "Full control", Toggles: true, Part: 1),
        new("phase stop", V.Stop, new(84, Tokens.PillHeight), "Combat", Toggles: true, Part: 1),
        new("stop now (you)", V.StopNowYours, new(84, Tokens.PillHeight), "Main 1", Toggles: true, Part: 1),
        new("stop now (bot)", V.StopNowTheirs, new(84, Tokens.PillHeight), "Main 1", Toggles: true, Part: 1),
        new("chip", V.Chip, new(110, 44), "Aggro", Toggles: true, Part: 1),
        new("small chip", V.ChipSmall, new(96, 44), "Earlier", Part: 1),
        new("icon", V.Icon, new(44, 44), "‹›", Part: 1),
        new("zone", V.Zone, new(70, 48), "Grave", Part: 1),
        new("zone lit", V.ZoneLit, new(70, 48), "Grave", Part: 1),
        new("row", V.Row, new(280, 48), "Choose this mode", Part: 1),
        new("life", V.LifeRing, new(64, 64), "17", Part: 1),
    ];

    /// <summary>Which half of the variants this scene shows (they do not all fit 1280x720).</summary>
    public int Part { get; init; }
    private readonly List<(Variant Variant, string State, Button Button)> _swatches = new();
    private double _clock;
    private bool _written;

    public override void _Ready()
    {
        this.Full();
        MouseFilter = MouseFilterEnum.Stop;
        // The gallery is drawn over a screen; hide the screen so only the swatches are audited.
        if (GetParent() is { } host)
            foreach (var sibling in host.GetChildren().OfType<CanvasItem>().Where(c => c != this)) sibling.Visible = false;
        AddChild(new ColorRect { Color = Tokens.TableMid, MouseFilter = MouseFilterEnum.Ignore }.Full());
        var grid = new GridContainer { Columns = States.Length + 1 };
        grid.AddThemeConstantOverride("h_separation", 18);
        grid.AddThemeConstantOverride("v_separation", 8);
        grid.AddChild(Label("", V.Muted));
        foreach (var s in States) grid.AddChild(Label(s, V.Eyebrow, HorizontalAlignment.Center));
        foreach (var v in Variants.Where(v => v.Part == Part))
        {
            grid.AddChild(Label(v.Name, V.Muted).MinSize(96, 0));
            foreach (var s in States)
            {
                var b = new Button { Text = v.Label, FocusMode = FocusModeEnum.None, MouseFilter = MouseFilterEnum.Ignore };
                if (v.Type != null) b.ThemeTypeVariation = v.Type;
                b.CustomMinimumSize = v.Size * SwatchScale(v);
                b.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
                b.SizeFlagsVertical = SizeFlags.ShrinkCenter;
                if (v.Key != null) b.AddChild(new Table.Keycap { Key = v.Key, Small = v.Size.Y <= 52 });
                grid.AddChild(b);
                _swatches.Add((v, s, b));
            }
        }
        var scroll = new MarginContainer { MouseFilter = MouseFilterEnum.Ignore };
        scroll.AddThemeConstantOverride("margin_left", 16);
        scroll.AddThemeConstantOverride("margin_top", 12);
        scroll.AddChild(grid);
        AddChild(scroll.Full());
        Callable.From(Force).CallDeferred();
    }

    // The grid fits 1280x720 when the big variants are drawn a little smaller.
    private static float SwatchScale(Variant v) => v.Key != null ? 1f : v.Type is V.Primary or V.Attack or V.Block || v.Size.X >= 240 ? 0.6f : 1f;

    private void Force()
    {
        foreach (var (v, state, b) in _swatches)
        {
            switch (state)
            {
                case "hover":
                    Use(b, "hover", "font_hover_color");
                    break;
                case "pressed":
                    Use(b, "pressed", "font_pressed_color");
                    break;
                case "focus":
                    var focus = new Panel { MouseFilter = MouseFilterEnum.Ignore };
                    focus.AddThemeStyleboxOverride("panel", b.GetThemeStylebox("focus"));
                    b.AddChild(focus.Full());
                    b.AddThemeColorOverride("font_color", b.GetThemeColor("font_focus_color"));
                    break;
                case "disabled":
                    b.Disabled = true;
                    break;
                case "on":
                    if (v.Toggles) { b.ToggleMode = true; b.SetPressedNoSignal(true); }
                    else b.Modulate = new Color(1, 1, 1, 0); // not a toggle: an empty cell
                    break;
            }
        }
    }

    private static void Use(Button b, string box, string font)
    {
        b.AddThemeStyleboxOverride("normal", b.GetThemeStylebox(box));
        b.AddThemeColorOverride("font_color", b.GetThemeColor(font));
    }

    /// <summary>Each swatch's on-screen rect, for the outline check and the sheets.</summary>
    public IEnumerable<(string Variant, string State, Rect2 Rect)> Swatches() =>
        _swatches.Where(s => s.Button.IsVisibleInTree() && s.Button.Modulate.A > 0).Select(s => (s.Variant.Name, s.State, s.Button.GetGlobalRect()));

    public override void _Process(double delta)
    {
        _clock += delta;
        if (_written || _clock < 1.0 || SessionHost.Instance.Args.Get("button-sheets") is not { } dir) return;
        _written = true;
        WriteSheets(dir);
    }

    // 400% crops of each swatch's left and right ends (where a ring meets the edge), one sheet per
    // variant: the states across, left ends above, right ends below.
    private void WriteSheets(string dir)
    {
        System.IO.Directory.CreateDirectory(dir);
        var frame = GetViewport().GetTexture().GetImage();
        frame.Convert(Image.Format.Rgba8);
        var k = GetViewport().GetFinalTransform().Scale.X;
        const int zoom = 4, pad = 10;
        foreach (var group in _swatches.Where(s => s.Button.IsVisibleInTree() && s.Button.Modulate.A > 0).GroupBy(s => s.Variant.Name))
        {
            var crops = new List<(Image Left, Image Right)>();
            foreach (var (_, _, b) in group)
            {
                var r = b.GetGlobalRect();
                var (x, y, w, h) = ((int)(r.Position.X * k) - pad, (int)(r.Position.Y * k) - pad, (int)(r.Size.X * k) + pad * 2, (int)(r.Size.Y * k) + pad * 2);
                var cap = Math.Min(w, (int)(r.Size.Y * k * 0.75f) + pad * 2);
                Image Crop(int cx)
                {
                    var c = frame.GetRegion(new Rect2I(Math.Max(0, cx), Math.Max(0, y), cap, h));
                    c.Resize(c.GetWidth() * zoom, c.GetHeight() * zoom, Image.Interpolation.Nearest);
                    return c;
                }
                crops.Add((Crop(x), Crop(x + w - cap)));
            }
            var cw = crops.Max(c => c.Left.GetWidth());
            var ch = crops.Max(c => c.Left.GetHeight());
            var sheet = Image.CreateEmpty((cw + 8) * crops.Count, ch * 2 + 8, false, Image.Format.Rgba8);
            sheet.Fill(new Color(1, 0, 1));
            for (var i = 0; i < crops.Count; i++)
            {
                sheet.BlitRect(crops[i].Left, new Rect2I(0, 0, crops[i].Left.GetWidth(), crops[i].Left.GetHeight()), new Vector2I(i * (cw + 8), 0));
                sheet.BlitRect(crops[i].Right, new Rect2I(0, 0, crops[i].Right.GetWidth(), crops[i].Right.GetHeight()), new Vector2I(i * (cw + 8), ch + 8));
            }
            sheet.SavePng(System.IO.Path.Combine(dir, $"{group.Key.Replace(' ', '-')}.png"));
        }
        GD.Print($"[buttons] 400% sheets -> {dir} (states across: {string.Join(", ", States)}; left ends above, right ends below)");
    }
}
