using Majik.Client.Presentation.Cards;
using Godot;
using Majik.Client.Ui.Layout;
using Majik.Client.Game.Autoload;
using Majik.Client.Game.Debug;
using Majik.Client.Game.Table;
using Majik.Client.Game.Table.Prompts;
using Majik.Client.Game.Theme;
using Majik.Client.Game.Ui;
using Majik.Client.Presentation.Match;
using Majik.Client.Presentation.Prompts;
using Majik.Client.Ui.Board;
using Majik.Client.Ui.Interaction;
using static Majik.Client.Game.Theme.UiKit;
using V = Majik.Client.Game.Theme.NightglassTheme.V;

namespace Majik.Client.Game.Scenes;

/// <summary>
/// The match screen ("Open Table", RealCards.dc.html). Binds to the <see cref="MatchViewModel"/>
/// owned by <see cref="SessionHost"/>: re-renders on <c>Changed</c>, routes clicks to the
/// controller of the current prompt, and never decides what is legal.
/// </summary>
public partial class Match : Control
{
    private PromptController _controller = null!;
    private PromptModel? _shownPrompt;
    private bool _hasShownPrompt;
    private Label _stackCaption = null!;
    private Label _stackInfo = null!;
    private LogPanel _log = null!;
    private PreviewPanel _preview = null!;
    private Label _previewHint = null!;
    private ArenaSurface _arena = null!;
    private Control _shownLands = null!, _yourLands = null!;
    private Control _shownFront = null!;
    private Control _yourFront = null!;
    private Control _shownOthers = null!, _yourOthers = null!;

    // The battlefield's rows (#34, round 8): Ui.Layout.BoardRows splits the height between both
    // sides; a half row has height only while it holds tiles, and lands never shrink below readable.
    private void UpdateOthersRows()
    {
        // From the screen's height, never the column's own (the rows' minimums set that: a loop).
        var height = Size.Y - MarginTop - MarginBottom - Tokens.CombatGap - Tokens.HandRoom;
        SideNeeds Needs(bool has) => new(new RowNeed(Tokens.FrontRowMin, Tokens.FrontRowMax),
            has ? new RowNeed(Tokens.CompactRowMin, Tokens.CompactRowMax) : RowNeed.None,
            new RowNeed(has ? Tokens.LandRowMinShared : Tokens.LandRowMin, float.MaxValue));
        var (shown, you) = BoardRows.Split(Mathf.Max(0, height), Needs(Shown.Others.Count > 0), Needs(Vm.View.You.Others.Count > 0));
        foreach (var (others, lands, front, rows) in new[] { (_shownOthers, _shownLands, _shownFront, shown), (_yourOthers, _yourLands, _yourFront, you) })
        {
            front.CustomMinimumSize = new Vector2(0, Mathf.Floor(rows.Front));
            others.CustomMinimumSize = new Vector2(0, Mathf.Floor(rows.Others));
            lands.CustomMinimumSize = new Vector2(0, Mathf.Floor(rows.Lands));
        }
    }
    private Control _centre = null!;
    private const int MarginTop = 16, MarginBottom = 14;

    public MatchViewModel Vm { get; private set; } = null!;
    public BoardView Board { get; private set; } = null!;
    public ActionCluster Cluster { get; private set; } = null!;
    public PlayerPlate YourPlate { get; private set; } = null!;

    // ── The table's players (#190) ───────────────────────────────────────
    // The view is a list of players. Yours is the plate at the foot of the left column; every
    // other player has a plate above it, in turn order; one of them is shown: their battlefield and
    // hand are drawn across from yours, and their plate is the full one.
    private readonly List<PlayerPlate> _otherPlates = new();
    private VBoxContainer _otherColumn = null!, _leftColumn = null!;
    private Control _leftFoot = null!;
    private Guid? _pinned;
    private bool _platesChanged;

    /// <summary>The other player whose side of the table is drawn across from yours
    /// (<see cref="TableFocus"/>): the one picked with <see cref="ShowPlayer"/>, else the first in turn order.</summary>
    public PlayerView Shown => TableFocus.Shown(Vm.View, _pinned);

    /// <summary>The shown player's plate.</summary>
    public PlayerPlate ShownPlate => PlateOf(Shown.Id) ?? _otherPlates[0];

    /// <summary>Every player with their plate: you, then the other players in turn order.</summary>
    public IEnumerable<(PlayerView Player, PlayerPlate Plate)> Seats(MatchView view)
    {
        yield return (view.You, YourPlate);
        var others = view.Others;
        for (var i = 0; i < others.Count && i < _otherPlates.Count; i++) yield return (others[i], _otherPlates[i]);
    }

    /// <summary>The plates of the other players, in turn order.</summary>
    public IReadOnlyList<PlayerPlate> OtherPlates => _otherPlates;

    /// <summary>The plate of the player with this id, or null (no such player at the table).</summary>
    public PlayerPlate? PlateOf(Guid playerId)
    {
        foreach (var (player, plate) in Seats(Vm.View))
            if (player.Id == playerId) return plate;
        return null;
    }

    /// <summary>Draw this other player's side of the table across from yours.</summary>
    public void ShowPlayer(Guid playerId)
    {
        if (Shown.Id == playerId || Vm.View.Others.All(p => p.Id != playerId)) return;
        _cardOverlays.Clear();
        _pinned = playerId;
        _preview.Show(null);
        Redraw();
    }

    // One plate per other player (never fewer than one: the screen is built before the first snapshot).
    private void SyncPlates(MatchView view)
    {
        var want = Math.Max(1, view.Others.Count);
        while (_otherPlates.Count < want)
        {
            var plate = new PlayerPlate(false);
            plate.LifeClicked += id => { if (!Vm.IsSubmitting) _controller.PlayerClicked(id); };
            plate.ZoneClicked += OpenPile;
            plate.ShowClicked += ShowPlayer;
            plate.CommandRoom.ItemRectChanged += Board.Relayout;
            plate.CommandRoom.VisibilityChanged += Board.Relayout;
            _otherPlates.Add(plate);
            _otherColumn.AddChild(plate);
            _platesChanged = true;
        }
        while (_otherPlates.Count > want)
        {
            var gone = _otherPlates[^1];
            _otherPlates.RemoveAt(_otherPlates.Count - 1);
            _otherColumn.RemoveChild(gone);
            gone.QueueFree();
            _platesChanged = true;
        }
    }
    public ArrowLayer Arrows { get; private set; } = null!;

    /// <summary>The band your hand fans across.</summary>
    public Control HandBand { get; private set; } = null!;

    /// <summary>Where prompt modals go (above the cards).</summary>
    public Control ModalLayer { get; private set; } = null!;

    public ClientSettings Settings => SessionHost.Instance.Settings;

    public override void _Ready()
    {
        if (SessionHost.Instance.ViewModel is not { } vm)
        {
            SessionHost.Instance.GoTo(Screens.MainMenu);
            return;
        }
        Vm = vm;
        SessionHost.Instance.CueAudio.Prepare();
        Build();
        _controller = new WaitingController(this);
        Reveal = new RevealNoticeLayer(this);
        Vm.Changed += OnChanged;
        var window = GetTree().Root;
        _drawCues = DisplayServer.GetName() != "headless";
        var args = SessionHost.Instance.Args;
        _cueFocus = window.HasFocus() || args.Has("gallery") || args.Has("autoplay")
            || args.Has("scenario-host") || args.Has("cue-benchmark");
        window.FocusEntered += CueFocusEntered;
        window.FocusExited += CueFocusExited;
        window.SizeChanged += _cardOverlays.Clear;
        Settings.ReduceMotionChanged += _cardOverlays.Clear;
        GetViewport().GuiFocusChanged += KeepFocusInModal;
        OnChanged();
    }

    public override void _ExitTree()
    {
        if (Vm != null)
        {
            Vm.Changed -= OnChanged;
            var window = GetTree().Root;
            window.FocusEntered -= CueFocusEntered;
            window.FocusExited -= CueFocusExited;
            window.SizeChanged -= _cardOverlays.Clear;
            window.SizeChanged -= UpdateLogWidth;
            Settings.ReduceMotionChanged -= _cardOverlays.Clear;
            _cardOverlays.Clear();
            Vm.TakeCardCues();
            SessionHost.Instance.CueAudio.Stop();
        }
        GetViewport().GuiFocusChanged -= KeepFocusInModal;
    }

    private readonly List<Control> _tabRing = new();

    private FanView? _fan;
    private PileRef? _browsing;

    /// <summary>The zone fan on screen (#166), taking input or held for a next pick; null when none.</summary>
    public FanView? Fan => _fan != null && IsInstanceValid(_fan) && !_fan.HasMeta(ModalShell.ClosingMeta) && !_fan.IsQueuedForDeletion() ? _fan : null;

    /// <summary>The fan for <paramref name="prompt"/>: the one held from the pick before when this
    /// one continues it (<see cref="FanContinuity"/>), else a new one.</summary>
    public FanView OpenFan(PromptModel prompt)
    {
        if (Fan is { } open && (ReferenceEquals(open.Prompt, prompt) || FanContinuity.Continues(open.Prompt, prompt))) return open;
        CloseFan();
        return NewFan();
    }

    private FanView NewFan()
    {
        var fan = new FanView
        {
            Origin = _ => YourPlate.LibraryButton.GetGlobalRect(),
            Destination = WhereIs,
            ProjectFace = id => Vm.View.FindCard(id) is { } card ? CardFace.From(card, Vm.Cards) : CardFace.Hidden,
            Covered = () => Reveal.Open != null || ModalShells().Any(),
        };
        // A closing fan remains visible during its flight, including across a second snapshot.
        fan.TreeEntered += () => Vm.Changed += fan.RefreshDepartures;
        fan.TreeExiting += () => Vm.Changed -= fan.RefreshDepartures;
        _fan = fan;
        ModalLayer.AddChild(fan);
        // Under any modal already up (a reveal waiting for OK).
        ModalLayer.MoveChild(fan, 0);
        return fan;
    }

    public void CloseFan()
    {
        _browsing = null;
        Fan?.Close();
        _fan = null;
    }

    // ── Graveyard and exile piles (#153) ─────────────────────────────────

    /// <summary>A pile is open to look at.</summary>
    public bool IsBrowsing => _browsing != null && Fan != null;

    /// <summary>The pile's button on its owner's plate.</summary>
    public ZonePile PileControl(PileRef pile)
    {
        var plate = PlateOf(pile.OwnerId) ?? ShownPlate;
        return pile.Zone == PickHomes.Graveyard ? plate.GraveButton : plate.ExileButton;
    }

    /// <summary>Where each card of a pile fan flies from and back to.</summary>
    public Func<Guid, Rect2> PileOrigin(ZoneFanModel model)
    {
        var piles = model.Groups.SelectMany(g => g.Cards.Select(c => (c.Key, g.Pile))).ToDictionary(x => x.Key, x => x.Pile);
        var first = model.Groups[0].Pile;
        return id => PileControl(piles.GetValueOrDefault(id, first)).GetGlobalRect();
    }

    /// <summary>Where a fan beside the live board stands (the modal layer's coordinates): along the
    /// foot of the centre column, over your hand, or above it when the pick offers a card there.</summary>
    public Majik.Client.Ui.Layout.Box BesideArea(PromptModel prompt)
    {
        var band = HandBand.GetGlobalRect();
        var origin = ModalLayer.GetGlobalRect().Position;
        var hand = Vm.View.You.Hand.Select(c => c.InstanceId).ToHashSet();
        var bottom = PickHomes.Candidates(prompt).Any(hand.Contains) ? band.Position.Y - origin.Y : ModalLayer.Size.Y;
        return new Majik.Client.Ui.Layout.Box(band.Position.X - origin.X, 0, band.Size.X, bottom);
    }

    /// <summary>A click on a pile: the prompt's own fan is put away or brought back, else the pile
    /// opens to browse.</summary>
    private void OpenPile(PlayerView player, string zone)
    {
        var pile = new PileRef(player.Id, zone);
        if (!Vm.IsSubmitting && _controller.TogglePile(pile))
        {
            Restyle();
            return;
        }
        Browse(pile);
    }

    private void Browse(PileRef pile)
    {
        if (ZoneFan.Browse(Vm.View, pile, Vm.CurrentPrompt) == null) return;
        CloseFan();
        _browsing = pile;
        var fan = NewFan();
        fan.ClickedAway += () => CloseBrowse();
        fan.Picked += PickBrowsed;
        ShowBrowse(fan);
        fan.SetButtons(BrowseClose());
        fan.FocusFan();
        _controller.Refresh();
    }

    // Glass, not gold: looking answers nothing, and the cluster's button stays the big one.
    private Button BrowseClose()
    {
        var close = Button("Close", V.Secondary, () => CloseBrowse());
        close.AddChild(new Keycap { Key = "Esc" });
        return close;
    }

    // The browsed pile as it is now; at priority its castable cards are lit.
    private void ShowBrowse(FanView fan)
    {
        if (_browsing is not { } pile) return;
        if (ZoneFan.Browse(Vm.View, pile, Vm.CurrentPrompt) is not { } model)
        {
            CloseBrowse();
            return;
        }
        var lit = model.ChoosableCount > 0;
        var cards = model.Cards.Select(card => new FanCard(card.Key, card.Face(Vm.Cards))).ToList();
        fan.Origin = PileOrigin(model);
        fan.Show(null, new FanData(model.Eyebrow, "", FanCopy.BrowseSub(cards.Count), null, false, cards, model.Choosable)
        {
            Mode = FanMode.Browse,
            Hint = FanCopy.BrowseHint(lit ? _controller.PileVerb(pile.OwnerId, pile.Zone) : null),
            Offer = CardGlow.Playable,
            Deck = false,
        });
    }

    // A lit card of a browsed pile: the browse closes and the prompt acts on it, as for a click on
    // the board (cast it, or ask which way).
    private void PickBrowsed(Guid id)
    {
        if (Vm.IsSubmitting) return;
        var controller = _controller;
        CloseBrowse();
        if (_controller == controller) controller.PilePicked(id);
    }

    /// <summary>Close a browsed pile (nothing happens when none is open).</summary>
    public void CloseBrowse(bool refresh = true)
    {
        if (_browsing == null) return;
        CloseFan();
        if (!refresh) return;
        _controller.Refresh();
        Restyle();
    }

    // Where a card that left the library is now (global): the hand, the battlefield, the stack, a pile.
    // Where a card that left the fan went, or null (still in the library). The board renders after
    // the prompt's controller, so a card that just arrived may have no node yet: its row then.
    private Rect2? WhereIs(Guid id)
    {
        var view = Vm.View;
        if (TargetRect(id, view) is { } found) return new Rect2(found.Rect.Position + Board.GetGlobalRect().Position, found.Rect.Size);
        var row = view.You.Hand.Any(c => c.InstanceId == id) ? Board.HandBand
            : view.You.Lands.Any(c => c.InstanceId == id) ? Board.YourLands
            : view.You.NonLands.Any(c => c.InstanceId == id) ? Board.YourFront
            : null;
        if (row == null) return null;
        var size = Tokens.CardBattlefield;
        return new Rect2(row.GetGlobalRect().GetCenter() - size / 2, size);
    }

    /// <summary>#164: the reveal or look notice, kept on screen until acknowledged.</summary>
    public RevealNoticeLayer Reveal { get; private set; } = null!;

    /// <summary>
    /// One explicit Tab ring over what a player acts on: the cards (layout order), a player plate
    /// that is a choice, your graveyard / exile pile when you can cast from it, the big button, the
    /// secondary buttons, the phase stops; Shift+Tab walks it backwards. Godot's default (tree
    /// order) would follow draw order, which a focused card changes. Relinked whenever the ring changes (checked every frame; it is short).
    /// </summary>
    private void LinkTabRing()
    {
        var ring = Board.TabOrder.Cast<Control>()
            .Concat(_otherPlates.Append(YourPlate).Where(p => p.IsSelectable).Select(p => (Control)p.LifeRing))
            .Concat(_otherPlates.SelectMany(p => p.LitZones))
            .Concat(YourPlate.LitZones)
            // A fan beside the live board takes its turn in the ring.
            .Concat(Fan is { Held: false, Mode: FanMode.Beside } beside ? [beside] : Array.Empty<Control>())
            .Concat(Cluster.TabOrder)
            .ToList();
        // #29: focus can rest on a control outside the ring (a button turned disabled under it, a
        // card that stopped glowing). Its links would be stale (a node since freed is a dead end
        // for Tab), so from it Tab enters the ring at its start (Shift+Tab at its end). Checked
        // every frame: the ring's ends change.
        if (GetViewport().GuiGetFocusOwner() is { } focus && ring.Count > 0 && !ring.Contains(focus) && !ModalLayer.IsAncestorOf(focus))
        {
            var next = focus.GetPathTo(ring[0]);
            var previous = focus.GetPathTo(ring[^1]);
            if (focus.FocusNext.ToString() != next.ToString()) focus.FocusNext = next;
            if (focus.FocusPrevious.ToString() != previous.ToString()) focus.FocusPrevious = previous;
        }
        if (ring.SequenceEqual(_tabRing)) return;
        // A control that leaves the ring keeps no links (they would go stale).
        foreach (var gone in _tabRing.Where(c => IsInstanceValid(c) && !ring.Contains(c)))
        {
            gone.FocusNext = new NodePath();
            gone.FocusPrevious = new NodePath();
        }
        _tabRing.Clear();
        _tabRing.AddRange(ring);
        for (var i = 0; i < ring.Count; i++)
        {
            ring[i].FocusNext = ring[i].GetPathTo(ring[(i + 1) % ring.Count]);
            ring[i].FocusPrevious = ring[i].GetPathTo(ring[(i - 1 + ring.Count) % ring.Count]);
        }
    }

    /// <summary>An open modal keeps keyboard focus: Tab past its last control wraps to its first
    /// (Shift+Tab to its last) instead of leaving for the board behind the scrim.</summary>
    private void KeepFocusInModal(Control focused)
    {
        if (Result is { } result)
        {
            // The log opens over the result and holds the keyboard like any modal.
            if (result.GetChildren().OfType<ModalShell>().LastOrDefault(m => !m.IsQueuedForDeletion()) is { } log)
            {
                if (!log.IsAncestorOf(focused)) log.FocusWrap(forward: !Godot.Input.IsKeyPressed(Key.Shift));
            }
            else if (!result.IsAncestorOf(focused)) result.FocusPrimary();
            return;
        }
        if (ModalLayer.GetChildren().OfType<ModalShell>().LastOrDefault(m => m.Visible && !m.IsQueuedForDeletion()) is not { } modal)
        {
            // A zone fan with the screen keeps focus the same way: itself and its buttons.
            if (Fan is { TakesScreen: true } fan && focused != fan && !fan.IsAncestorOf(focused)) fan.GrabFocus();
            return;
        }
        if (modal.IsAncestorOf(focused)) return;
        modal.FocusWrap(forward: !Godot.Input.IsKeyPressed(Key.Shift));
    }

    private void Build()
    {
        // The arena (#27, the owner picked b2): the whole background of the match screen.
        _arena = new ArenaSurface { Still = Settings.ReduceMotion }.Full();
        AddChild(_arena);
        _shownHand = new HiddenHandRow();
        AddChild(_shownHand);

        // ── Left: the other players' plates, the hover hint, your plate ──
        // (#77: the enlarged card floats beside the hovered card, over the board.)
        _otherColumn = VBox(Tokens.LeftGap);
        YourPlate = new PlayerPlate(true);
        _previewHint = Label("Hover any card to enlarge it", V.Muted, HorizontalAlignment.Center, wrap: true);
        _previewHint.CustomMinimumSize = new Vector2(180, 0);
        var hintRoom = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore }.Expand(true, true);
        hintRoom.AddChild(_previewHint);
        _leftFoot = new Control().MinSize(0, Tokens.LeftFoot);
        var left = _leftColumn = VBox(Tokens.LeftGap, _otherColumn, hintRoom, YourPlate, _leftFoot);
        left.MinSize(Tokens.LeftColumn, 0);
        // A plate added or removed for another seat (#190) moves the blocks of the left column: once
        // the column has sorted with the new set of plates, the glass moves behind them.
        left.SortChildren += () =>
        {
            if (!_platesChanged) return;
            _platesChanged = false;
            Callable.From(() => { if (IsInsideTree()) UpdateGlass(); }).CallDeferred();
        };

        // ── Centre: the battlefield rows and the hand band ──────────────
        Control Region(float h) => new Control { MouseFilter = MouseFilterEnum.Ignore, CustomMinimumSize = new Vector2(0, h) };
        var shownLands = _shownLands = Region(Tokens.LandRowMin);
        _shownFront = Region(Tokens.FrontRowMin);
        _yourFront = Region(Tokens.FrontRowMin);
        var yourLands = _yourLands = Region(Tokens.LandRowMin);
        // The half rows (#34): their height only while they hold tiles (UpdateOthersRows).
        _shownOthers = Region(0);
        _yourOthers = Region(0);
        // The band starts LiftPlayable below the room's top, so a raised (playable) card reaches
        // the room's top and no higher: it never covers your lands (layout audit, no-overlap).
        var handRoom = Region(Tokens.HandRoom);
        var handBand = HandBand = new Control { MouseFilter = MouseFilterEnum.Ignore };
        handRoom.AddChild(handBand);
        handBand.SetAnchorsPreset(LayoutPreset.FullRect);
        handBand.OffsetTop = Majik.Client.Ui.Layout.HandFanLayout.LiftPlayable;
        handBand.OffsetLeft = 40;
        handBand.OffsetRight = -40;
        // Row heights come from Ui.Layout.BoardRows (UpdateOthersRows); the land rows also expand to
        // take any rounding left over, so the creature rows stay next to the combat line (mockup).
        shownLands.SizeFlagsVertical = SizeFlags.ExpandFill;
        yourLands.SizeFlagsVertical = SizeFlags.ExpandFill;
        _centre = VBox(0, shownLands, _shownOthers, _shownFront, Region(Tokens.CombatGap), _yourFront, _yourOthers, yourLands, handRoom).Expand(true, true);
        Resized += () =>
        {
            CentrePlayArea();
            if (Vm?.View != null) UpdateOthersRows();
        };

        // ── Right: stack and log above the action cluster ───────────────
        var stackRegion = new Control { MouseFilter = MouseFilterEnum.Ignore }.Expand(true, true);
        _stackCaption = Label("On the stack", V.Eyebrow);
        _stackInfo = Label("", V.Small, wrap: true);
        // The caption sits over the top stack card and the info line under it (placed after layout).
        _stackCaption.MouseFilter = _stackInfo.MouseFilter = MouseFilterEnum.Ignore;
        var stackCol = _stackCol = VBox(0, stackRegion).MinSize(214, 0);
        _log = new LogPanel().Expand(true, true);
        _log.WidthToggled += () =>
        {
            _logWide = !_logWide;
            UpdateLogWidth();
        };
        // Hovering a trigger's log line shows its stack entry (by AbilityId) like hovering it.
        _log.LinkHovered += ability =>
        {
            var entry = ability is Guid a ? Vm.View.Stack.FirstOrDefault(s => s.AbilityId == a) : null;
            OnBoardHover(entry != null ? Board.NodeOf(entry.Id) : null);
        };
        var upper = HBox(14, stackCol, _log).Expand(true, true);
        Cluster = new ActionCluster();
        var right = _right = VBox(14, upper, Cluster).MinSize(Tokens.RightColumn, 0);
        GetViewport().SizeChanged += UpdateLogWidth;
        CallDeferred(MethodName.UpdateLogWidth);
        right.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;

        _outer = Margin(HBox(18, left, _centre, right), 14, MarginTop, 14, MarginBottom).Full();
        AddChild(_outer);

        Board = new BoardView
        {
            Cards = Vm.Cards,
            ShownLands = shownLands,
            ShownFront = _shownFront,
            YourFront = _yourFront,
            YourLands = yourLands,
            HandBand = handBand,
            StackColumn = stackRegion,
            ShownHand = _shownHand,
            ShownOthers = _shownOthers,
            YourOthers = _yourOthers,
            CommandRegion = id => PlateOf(id)?.CommandArea,
            // The hidden hand spans the centre column from its left edge (UpdateInlay).
            ShownLandsLimit = () => _shownHand.LeftEdge(Shown.HandRevealed, _centre.Size.X) is float x ? _centre.GetGlobalRect().Position.X + x : null,
        }.Full();
        Board.Destination = Destination;
        Board.DrawOrigin = () => Centre(YourPlate.LibraryButton);
        Board.CardClicked += (node, button) =>
        {
            if (button == MouseButton.Right) { _preview.Show(node.Face, node); return; }
            if (!Vm.IsSubmitting) _controller.CardClicked(node);
        };
        Board.HoverChanged += OnBoardHover;
        Board.LaidOut += UpdateArrows;
        Board.LaidOut += PlaceStackLabels;
        Board.LaidOut += () => _preview.RefreshBoardCard(Board);
        AddChild(Board);
        AddChild(_stackCaption);
        AddChild(_stackInfo);

        Arrows = new ArrowLayer().Full();
        AddChild(Arrows);
        // Damage numbers and card cues sit over the board, under modals (#22).
        _cueLayer = new Control { MouseFilter = MouseFilterEnum.Ignore }.Full();
        AddChild(_cueLayer);
        _cardOverlays = new CardCueLayer().Full();
        _cueLayer.AddChild(_cardOverlays);
        // The floating preview (#77): over the board, its arrows and cues, under modals.
        _preview = new PreviewPanel { KeepClear = PreviewKeepClear, AnchorRect = PreviewAnchor }.Full();
        AddChild(_preview);
        ModalLayer = new Control { MouseFilter = MouseFilterEnum.Ignore }.Full();
        AddChild(new ConnectionBanner());
        AddChild(ModalLayer);
        // A modal covers the board: a preview left from the hover under it goes (Godot re-checks
        // hover only on the next mouse move).
        ModalLayer.ChildEnteredTree += child => { if (child is not FanView { Mode: FanMode.Beside }) _preview.Show(null); };

        SyncPlates(Vm.View);
        YourPlate.LifeClicked += id => { if (!Vm.IsSubmitting) _controller.PlayerClicked(id); };
        YourPlate.ZoneClicked += OpenPile;
        YourPlate.CommandRoom.ItemRectChanged += Board.Relayout;
        YourPlate.CommandRoom.VisibilityChanged += Board.Relayout;
        Cluster.Concede += () => _ = Vm.Concede();
        Cluster.TabOrderChanged += LinkTabRing;
    }

    /// <summary>Layout audit: the screen columns that must never intersect ("stack", "log").</summary>
    public string? ColumnName(Control c) => c == _stackCol ? "stack" : c == _log ? "log" : null;

    /// <summary>Scenario host: a new scripted board starts clean (no viewer or preview left from the board before).</summary>
    public void DebugReset()
    {
        foreach (var m in ModalLayer.GetChildren().OfType<ModalShell>().Where(m => !m.HasMeta(ModalShell.ClosingMeta)).ToList()) m.Close();
        CloseFan();
        _preview.Show(null);
    }

    /// <summary>Gallery: act as if the pointer were over the card or stack object <paramref name="key"/>.</summary>
    public void DebugHover(Guid key) => OnBoardHover(Board.NodeOf(key));

    // Something over the board takes the pointer: a modal, a menu, or a fan with the screen.
    private bool Covered => ModalLayer.GetChildren().Any(c => c is not FanView fan || fan.TakesScreen);

    private void OnBoardHover(CardNode? node)
    {
        // The preview floats beside the hovered card and goes when the pointer leaves it; never
        // under an open modal.
        _preview.Show(Covered ? null : node?.Face, node);
        var stackHover = node is { Zone: BoardZone.Stack } ? node.Key : (Guid?)null;
        if (stackHover != _hoverStack)
        {
            if (_sourceMarked is Guid was) Board.NodeOf(was)?.SetSourceMark(false);
            _sourceMarked = node is { Zone: BoardZone.Stack, SourceCardId: Guid source } && Board.NodeOf(source) is { } src
                && src.Zone != BoardZone.Stack ? source : null;
            if (_sourceMarked is Guid now) Board.NodeOf(now)?.SetSourceMark(true);
            _hoverStack = stackHover;
            UpdateArrows();
        }
        _controller.Hover(node);
    }

    /// <summary>Centre of a control in board coordinates.</summary>
    public Vector2 Centre(Control c)
    {
        var r = c.GetGlobalRect();
        return r.Position + r.Size / 2 - Board.GetGlobalRect().Position;
    }

    private Vector2? Destination(Guid id, MatchView view)
    {
        foreach (var (player, plate) in Seats(view))
        {
            if (player.Graveyard.Any(c => c.InstanceId == id)) return Centre(plate.GraveButton);
            if (player.Exile.Any(c => c.InstanceId == id)) return Centre(plate.ExileButton);
            // A commander going back (CR 903.9), or one cast from here.
            if (player.Command.Any(c => c.InstanceId == id)) return Centre(plate.CommandRoom);
        }
        return null;
    }

    private void OnChanged()
    {
        if (_cueBaseline != Vm.CueBaseline)
        {
            _cueBaseline = Vm.CueBaseline;
            _cardOverlays.Clear();
            SessionHost.Instance.CueAudio.Stop();
        }

        var prompt = Vm.CurrentPrompt;
        if (!_hasShownPrompt || !ReferenceEquals(prompt, _shownPrompt))
        {
            _hasShownPrompt = true;
            _shownPrompt = prompt;
            _controller.Exit();
            // An accent still running belongs to the prompt that has gone.
            _cardOverlays.Interrupt((key, _, _, _) => key.Property == OverlayProperty.Attention);
            _controller = PromptController.For(this, prompt);
            // A browsed pile stays through your priority and while waiting; a pick closes it.
            if (prompt != null && prompt is not PriorityPrompt) CloseBrowse(refresh: false);
            _controller.Enter();
            // Any other prompt closes the fan at once; while waiting it is held (see _Process).
            if (prompt != null && !_controller.OwnsFan && !IsBrowsing) CloseFan();
        }
        else
        {
            _controller.Refresh();
        }
        if (IsBrowsing) ShowBrowse(Fan!);
        IReadOnlyList<DamageCue> damage = [];
        if (!ReferenceEquals(Vm.LastEvents, _shownEvents))
        {
            _shownEvents = Vm.LastEvents;
            Cue(_shownEvents);
            damage = DamageCues.From(_shownEvents);
        }
        // The result is up before its cue is presented: the accent is the board dimming behind it.
        if (Vm.Ended is { } ended && Result == null)
        {
            var options = SessionHost.Instance.Options!;
            OpenResult(new MatchResult(ended, Vm.View, Vm.Log.ToList(), options, Vm.SafetyNetMessage,
                Vm.Recap(ended, Vm.View, options.MaxTurns)));
        }
        RedrawWithCardCues(Vm.TakeCardCues(), damage);
        if (Result == null) Reveal.Sync();
    }

    /// <summary>The result panel, once the match has ended.</summary>
    public GameOver? Result { get; private set; }

    /// <summary>The game has ended: the result opens over the final board, its controls live at once.
    /// The board stays as it is behind it (the last blow's cues finish there) and takes no more input.</summary>
    public void OpenResult(MatchResult result)
    {
        DebugReset();
        SessionHost.Instance.FinishMatch(result);
        Result = new GameOver();
        ModalLayer.AddChild(Result); // a modal: the board behind it is covered
    }

    /// <summary>Brief, non-blocking feedback from event payloads (each under 250 ms, never
    /// queued, skipped under reduce motion): a countered spell flashes and fades from the stack;
    /// a triggered ability's source pulses once. Taps already tween with the board.</summary>
    private void Cue(IReadOnlyList<Majik.Core.Api.Dtos.EventDto> events)
    {
        foreach (var e in events)
        {
            // Debug motion trace: damage has no cue of its own (life and the P/T plaque change).
            // The arena: combat damage to a player flashes their half's edge.
            if (e.Type.EndsWith("DamageDealtEvent", StringComparison.Ordinal)
                && e.Payload.TryGetProperty("targetIsPlayer", out var toPlayer) && toPlayer.GetBoolean()
                && e.Payload.TryGetProperty("damageType", out var kind) && kind.GetString() is { } k && k.Contains("Combat", StringComparison.OrdinalIgnoreCase)
                && IdOf(e, "targetInstanceId") is Guid player)
            {
                // Only the two sides drawn have an edge to flash.
                if (player == Vm.View.You.Id) _arena.Hit(you: true);
                else if (player == Shown.Id) _arena.Hit(you: false);
            }
            switch (e.Type)
            {
                case "SpellCounteredEvent" when IdOf(e, "stackId") is Guid stack:
                    Board.MarkCountered(stack);
                    // CR 608.2b: every target illegal; the spell does nothing ("fizzles").
                    if (e.Payload.TryGetProperty("reason", out var why) && why.GetString() == "AllTargetsIllegal")
                        FlashStackCaption("Fizzled: its targets are gone");
                    break;
                // The trigger's source pulses, and its stack entry when it is already there
                // (linked by AbilityId; the event comes before the push).
                case "TriggeredAbilityTriggeredEvent":
                    if (IdOf(e, "sourceId") is Guid source) Board.Pulse(source);
                    if (IdOf(e, "abilityId") is Guid ability && Vm.View.Stack.FirstOrDefault(s => s.AbilityId == ability) is { } entry)
                        Board.Pulse(entry.Id);
                    break;
            }
        }
    }

    private Control? _flash;
    private Control _cueLayer = null!;
    private IReadOnlyList<Majik.Core.Api.Dtos.EventDto>? _shownEvents;

    internal Action<double, bool>? CueMeasurement { get; set; }
    internal int ActiveCueSlots => _cardOverlays.ActiveSlots;
    internal int PaintedCueSlots => _cardOverlays.PaintedSlots;
    internal bool PromptAccentShown => _cardOverlays.Attending;

    private CardCueLayer _cardOverlays = null!;
    private long _cueBaseline;
    private bool _drawCues, _cueFocus;
    private bool ShowCardCues => _drawCues && _cueFocus && !Settings.ReduceMotion;

    private void CueFocusEntered() => _cueFocus = true;

    private void CueFocusExited()
    {
        _cueFocus = false;
        _cardOverlays.Clear();
    }

    private void RedrawWithCardCues(IReadOnlyList<CardMotionCue> cues, IReadOnlyList<DamageCue> damage)
    {
        var measure = CueMeasurement;
        var start = measure != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        var draw = ShowCardCues;
        HashSet<Guid>? battlefield = null;
        HashSet<Guid> CurrentBattlefield() => battlefield ??= Vm.View.Players.SelectMany(p => p.Battlefield)
            .Select(c => c.InstanceId).ToHashSet();

        // Retire old poses before the authoritative redraw. An attack from a prior
        // pump can lose its card even when the new destination has no mapped cue.
        var departures = cues.Where(c => c.Kind is CardMotionKind.Exile or CardMotionKind.ToGraveyard)
            .SelectMany(c => c.Members).ToArray();
        if (_cardOverlays.ActiveSlots != 0)
        {
            var departingCards = departures.Select(m => m.Card).OfType<Guid>().ToHashSet();
            _cardOverlays.Interrupt((key, kind, face, attackers) => key.Property switch
            {
                OverlayProperty.AttackSeat => attackers != null && attackers.Any(id => !CurrentBattlefield().Contains(id)),
                OverlayProperty.Motion => departingCards.Contains(key.Id) || kind == CardMotionKind.Attack &&
                    (!CurrentBattlefield().Contains(key.Id) || face != null && PublicFace(Vm.View.FindCard(key.Id)) != face),
                _ => false,
            });
        }
        if (cues.Count == 0 && damage.Count == 0)
        {
            measure?.Invoke(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds, false);
            Redraw();
            return;
        }

        var poses = new Dictionary<(CardMotionKind, Guid), (CardCueLayer.Pose Pose, CardNode Source, string? Face)>();
        if (draw)
        {
            foreach (var cue in cues.Where(c => c.Members.Count <= CardOverlayBudget.BoardSlots))
            {
                foreach (var member in cue.Members)
                {
                    if (member.Card is not Guid id || Board.NodeOf(id) is not CardNode source
                        || !source.IsVisibleInTree() || !MatchesZone(source.Zone, member.From)) continue;
                    var face = cue.Kind == CardMotionKind.Attack ? PublicFace(source.Card) : null;
                    poses.TryAdd((cue.Kind, id), (_cardOverlays.Capture(source), source, face));
                }
            }
        }

        var beforeRedraw = measure != null ? System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds : 0;
        Redraw(snapBoard: departures.Length > CardOverlayBudget.BoardSlots,
            cueDepartures: departures.Select(member => member.Card).OfType<Guid>());
        start = measure != null ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
        CardCuePlayback.Present(cues.OrderByDescending(c => CardCueLayer.GestureFor(c.Kind)?.Rank ?? OverlayRank.Texture).ThenBy(c => c.Kind).ToArray(), !draw, StartMotion,
            SessionHost.Instance.CueAudio.Playback);

        DrawDamage();

        measure?.Invoke(beforeRedraw + System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds, true);

        void DrawDamage()
        {
            if (damage.Count == 0) return;
            var keys = damage.Select(hit => new OverlayTarget(hit.Target, OverlayProperty.Damage));
            if (draw && damage.Count > _cardOverlays.Capacity(keys, OverlayRank.Action))
            {
                var targets = damage.Select(hit => hit.Target).ToHashSet();
                foreach (var player in Vm.View.Players)
                {
                    if (PlateOf(player.Id)?.LifeRing is not { } plate || !plate.IsVisibleInTree()
                        || !targets.Contains(player.Id) && !player.Battlefield.Any(card => targets.Contains(card.InstanceId))) continue;
                    var hit = damage.FirstOrDefault(h => h.IsPlayer && h.Target == player.Id);
                    var subject = _cardOverlays.Damage(new(player.Id, OverlayProperty.Damage),
                        _cardOverlays.Capture(plate), hit?.Text, true);
                    Debug.MotionTrace.Mark("damage", subject, hit?.Text ?? "Grouped hits");
                }
                return;
            }

            foreach (var hit in damage)
            {
                Control? target = hit.IsPlayer ? PlateOf(hit.Target)?.LifeRing : Board.NodeOf(hit.Target);
                var label = draw && target is { } && target.IsVisibleInTree()
                    ? _cardOverlays.Damage(new(hit.Target, OverlayProperty.Damage), _cardOverlays.Capture(target), hit.Text, hit.IsPlayer)
                    : null;
                Debug.MotionTrace.Mark("damage", label, $"{hit.Amount} damage");
            }
        }

        bool StartMotion(CardMotionCue cue)
        {
            switch (cue.Kind)
            {
                case CardMotionKind.Turn:
                    // Its own property: the next prompt retires the prompt's ring, not this one.
                    return Accent(cue, "turn", OverlayProperty.Turn, OverlayRank.Combat, YourPlate.TurnAnchor,
                        Tokens.Gold, Tokens.TurnAccentSeconds);
                case CardMotionKind.Attention:
                    // The prompt is its modal when it has one, else the action cluster.
                    return Accent(cue, "attention", OverlayProperty.Attention, OverlayRank.Attention,
                        ModalShells().LastOrDefault()?.Frame ?? Cluster, Tokens.Cyan, Tokens.PromptAccentSeconds);
                case CardMotionKind.Result:
                    return Result?.Accent() == true;
            }
            if (CardCueLayer.GestureFor(cue.Kind) is not { } gesture) return false;
            var affected = cue.Members
                .Where(m => m.Card == null || cue.Kind != CardMotionKind.Attack || CurrentBattlefield().Contains(m.Card.Value));
            var keys = affected.Select(m => OverlayKey(gesture, m, m.Card is Guid id && poses.ContainsKey((cue.Kind, id))))
                .OfType<OverlayTarget>().Distinct().ToArray();
            var collapse = cue.Members.Count > CardOverlayBudget.BoardSlots || keys.Length > _cardOverlays.Capacity(keys, gesture.Rank);
            var members = collapse
                ? affected.Where(m => m.Player != null).DistinctBy(m => m.Player)
                    .OrderBy(m => SeatIndex(m.Player!.Value))
                : affected;
            Control? subject = null;
            var seen = new HashSet<OverlayTarget>();
            foreach (var member in members)
            {
                var old = default((CardCueLayer.Pose Pose, CardNode Source, string? Face));
                var cardAnchor = !collapse && member.Card is Guid id && poses.TryGetValue((cue.Kind, id), out old);
                if (OverlayKey(gesture, member, cardAnchor) is not { } key || !seen.Add(key)) continue;
                var anchor = cardAnchor ? null : PlateAnchor(gesture, member);
                if (!cardAnchor && (anchor == null || !anchor.IsVisibleInTree())) continue;
                var pose = cardAnchor ? old.Pose : _cardOverlays.Capture(anchor!);
                var face = cardAnchor && old.Face != null && PublicFace(Vm.View.FindCard(key.Id)) == old.Face
                    && IsInstanceValid(old.Source) && old.Source.IsVisibleInTree() ? old.Face : null;
                var overlay = _cardOverlays.Start(cue.Kind, gesture, key, pose, member.Player == Vm.View.ViewerId,
                    face != null ? old.Source : null, face,
                    key.Property == OverlayProperty.AttackSeat
                        ? affected.Where(m => m.Player == key.Id).Select(m => m.Card).OfType<Guid>().ToArray() : null);
                subject ??= overlay;
            }
            if (subject == null) return false;
            Debug.MotionTrace.Mark(gesture.Mark, subject, $"{cue.Onset} · {cue.Identity.Origin} {cue.Identity.Number} · {cue.Members.Count} member(s)");
            return true;
        }
    }

    private bool Accent(CardMotionCue cue, string mark, OverlayProperty property, OverlayRank rank, Control target,
        Color ink, double seconds)
    {
        if (!target.IsVisibleInTree()
            || _cardOverlays.Accent(new(Vm.View.ViewerId, property), rank, target, ink, seconds) is not { } subject)
            return false;
        Debug.MotionTrace.Mark(mark, subject, $"{cue.Onset} · {cue.Identity.Origin} {cue.Identity.Number}");
        return true;
    }

    private static string? PublicFace(CardView? card) => card is { IsFaceDown: false, IsHidden: false } ? card.Name : null;

    private int SeatIndex(Guid player)
    {
        for (var i = 0; i < Vm.View.Players.Count; i++)
            if (Vm.View.Players[i].Id == player) return i;
        return int.MaxValue;
    }

    private static OverlayTarget? OverlayKey(CardCueLayer.Gesture gesture, CardMotionMember member, bool cardAnchor)
    {
        if (cardAnchor && member.Card is Guid card) return new(card, OverlayProperty.Motion);
        return member.Player is Guid seat ? new(seat, gesture.SeatProperty) : null;
    }

    private Control? PlateAnchor(CardCueLayer.Gesture gesture, CardMotionMember member)
    {
        if (member.Player is not Guid player || PlateOf(player) is not { } plate) return null;
        var target = gesture.Anchor(plate);
        return target.IsVisibleInTree() ? target : plate.LifeRing;
    }

    private static bool MatchesZone(BoardZone zone, string from) => zone switch
    {
        BoardZone.Battlefield => from == "Battlefield",
        BoardZone.Hand => from == "Hand",
        BoardZone.Command => from == "Command",
        _ => false,
    };

    /// <summary>A short caption over the stack column that fades out (instant under reduce motion).</summary>
    private void FlashStackCaption(string text)
    {
        _flash?.QueueFree();
        var label = _flash = Panel(V.Pill, Label(text, V.Tag));
        label.SetMeta("banner_in", "stack");
        label.MouseFilter = MouseFilterEnum.Ignore;
        label.ZIndex = 50; // over the cards
        label.SelfModulate = Tokens.Ember;
        AddChild(label);
        // Over the caption, inside the stack column (never over the log).
        var r = _stackCaption.GetGlobalRect();
        var col = _stackCol.GetGlobalRect();
        var size = label.GetCombinedMinimumSize();
        var x = Mathf.Clamp(r.Position.X, col.Position.X, Mathf.Max(col.Position.X, col.End.X - size.X));
        label.Position = new Vector2(x, r.Position.Y) - GetGlobalRect().Position;
        var hold = CardNode.FreezeCues ? 30.0 : 1.4;
        var t = CreateTween();
        t.TweenInterval(hold);
        t.TweenProperty(label, "modulate:a", 0f, Settings.ReduceMotion ? 0.0 : 0.25);
        t.TweenCallback(Callable.From(label.QueueFree));
    }

    private static Guid? IdOf(Majik.Core.Api.Dtos.EventDto e, string name) =>
        e.Payload.ValueKind == System.Text.Json.JsonValueKind.Object
        && e.Payload.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String
        && v.TryGetGuid(out var id) && id != Guid.Empty ? id : null;

    /// <summary>Re-render everything from the current view and controller.</summary>
    public void Redraw(bool snapBoard = false, IEnumerable<Guid>? cueDepartures = null)
    {
        var v = Vm.View;
        UpdateOthersRows();
        Board.Render(v, Shown, Vm.CurrentPrompt, _controller, snapBoard, cueDepartures);
        RenderPlates(v);
        // Hidden by transparency, not Visible, so the column does not shift when a stack appears.
        _stackCaption.Modulate = v.Stack.Count > 0 ? Colors.White : Colors.Transparent;
        _stackInfo.Text = v.Stack.Count == 0 ? ""
            : (v.Stack[0].IsBeingCast
                ? $"{(v.Stack[0].ControllerId == v.ViewerId ? "You are" : $"{v.OtherName(v.Stack[0].ControllerId) ?? "Another player"} is")} casting {v.Stack[0].Description}"
                : $"{(v.Stack[0].ControllerId == v.ViewerId ? "Yours" : $"{v.OtherName(v.Stack[0].ControllerId) ?? "Another player"}'s")}: {v.Stack[0].Description}")
              + (v.Stack.Count > 1 ? $"\n{v.Stack.Count - 1} more behind it" : "");
        _log.Render(Vm.Log, v.You.Name, v.Others.Select(p => p.ShortName).ToList());
        Cluster.SetPhase(v.Phase, v.IsYourTurn);
        Cluster.SetRejection(Rejection);
        CallDeferred(MethodName.UpdateInlay);
    }

    /// <summary>The engine's refusal or reversal notice, with ids replaced by names.
    /// A declaration under review keeps its original notice alongside any edit error.</summary>
    public string? Rejection
    {
        get
        {
            var error = RejectionText.For(Vm.LastRejection, NameOf);
            var notice = RejectionText.Notice(Vm.CurrentPrompt?.Notice, NameOf);
            var reviewing = Vm.CurrentPrompt is AttackersPrompt { Proposal: not null } or BlockersPrompt { Proposal: not null };
            return reviewing && error != null && notice != null ? $"{error}\n{notice}" : error ?? notice;
        }
    }

    private string? NameOf(Guid id)
    {
        if (Board.NodeOf(id) is { Face.IsHidden: false } n && n.Face.Name.Length > 0) return n.Face.Name;
        var v = Vm.View;
        // On the first render a card's node may not have its face yet: the view knows its name.
        if (v.FindCard(id) is { Name.Length: > 0 } card) return card.Name;
        return id == v.You.Id ? "you" : v.OtherName(id);
    }

    private void RenderPlates(MatchView v)
    {
        SyncPlates(v);
        var shown = Shown.Id;
        // Four or five Commander plates fill the column (#187): the hint gives up its line and the
        // blocks sit closer.
        var crowded = v.Others.Count >= 3 && v.Others.Any(CommanderReadout.Applies);
        if (_previewHint.Visible == crowded)
        {
            _previewHint.Visible = !crowded;
            var gap = crowded ? Tokens.LeftGapCrowded : Tokens.LeftGap;
            _leftColumn.AddThemeConstantOverride("separation", gap);
            _otherColumn.AddThemeConstantOverride("separation", gap);
            _leftFoot.CustomMinimumSize = new Vector2(0, crowded ? Tokens.LeftGapCrowded : Tokens.LeftFoot);
            _platesChanged = true;
        }
        // #92: a pile holding cards the prompt lets you act on is lit with their count (gold to
        // cast, cyan to choose), for every player.
        foreach (var (player, plate) in Seats(v))
        {
            var you = player.Id == v.ViewerId;
            var (grave, choose) = _controller.Pile(player.Id, PickHomes.Graveyard);
            var (exile, _) = _controller.Pile(player.Id, PickHomes.Exile);
            plate.Cards = Vm.Cards;
            // A player whose side is not the one drawn has a short plate with a way to show it.
            plate.Compact = !you && player.Id != shown;
            plate.Render(player, _controller.PlayerSelectable(player.Id), _controller.PlayerChosen(player.Id),
                _controller.PlateStatus(player.Id) ?? (you && v.IsYourTurn ? $"Your turn {v.TurnNumber}" : null),
                hasPriority: v.PriorityPlayerId == player.Id,
                castableFromGrave: grave.Count, castableFromExile: exile.Count, choose: choose,
                commandCost: CommanderReadout.OfferedCost(player, Vm.CurrentPrompt), lethalDamage: v.LethalCommanderDamage);
        }
    }

    /// <summary>The controller's look changed (selection, hover) without a new view.</summary>
    public void Restyle()
    {
        var v = Vm.View;
        Board.Restyle(_controller);
        RenderPlates(v);
        UpdateArrows();
    }

    private void UpdateInlay()
    {
        var a = _shownFront.GetGlobalRect();
        var b = _yourFront.GetGlobalRect();
        var c = _centre.GetGlobalRect();
        var o = _arena.GetGlobalRect().Position;
        UpdateArena(a, b, c, (a.End.Y + b.Position.Y) / 2);
        UpdateGlass();
        // The shown player's hand over the top edge, across the battlefield column.
        _shownHand.Position = new Vector2(c.Position.X - o.X, 0);
        _shownHand.Size = new Vector2(c.Size.X, HiddenHandRow.Peek + 4);
        _shownHand.SetHand(Shown.HandRevealed);
    }

    private HiddenHandRow _shownHand = null!;
    private FrameTint? _youDeck;
    private readonly Dictionary<Guid, FrameTint?> _otherDecks = new();

    // Another player's deck colours: the deck their plate names ("Bot — Burn"), else the deck the
    // game's options hold for their seat (a bot's at a table, a friend's online). The options list
    // the other decks in turn order from yours, as the view lists the other players.
    private FrameTint? DeckOfOther(PlayerView player, MatchView v)
    {
        if (_otherDecks.TryGetValue(player.Id, out var known)) return known;
        var deck = DeckOf(DeckNamed(player.Name));
        if (deck == null && !SessionHost.Instance.Args.Has("gallery")
            && SessionHost.Instance.Options is { } options && options.OtherDecks.Count == v.Others.Count)
        {
            var seat = v.Others.TakeWhile(p => p.Id != player.Id).Count();
            if (seat < options.OtherDecks.Count) deck = DeckOf(options.OtherDecks[seat]);
        }
        if (player.Id != Guid.Empty) _otherDecks[player.Id] = deck;
        return deck;
    }

    // The arena (#27): the battlefield column as the floor, the four ranks, the plates the light
    // pools toward, whose turn it is and whether attackers are declared.
    private void UpdateArena(Rect2 shownFront, Rect2 yourFront, Rect2 centre, float lineY)
    {
        var v = Vm.View;
        var o = _arena.GetGlobalRect().Position;
        Rect2 Local(Rect2 r) => new(r.Position - o, r.Size);
        var bottom = _yourLands.GetGlobalRect().End.Y;
        var field = new Rect2(centre.Position.X - o.X, centre.Position.Y - o.Y, centre.Size.X, bottom - centre.Position.Y);
        _youDeck ??= SessionHost.Instance.Args.Has("gallery") || SessionHost.Instance.Options is not { } options
            ? null : IdentityOf(options.PlayerCardNames);
        var shown = Shown;
        _arena.SetIdentities(_youDeck ?? VisibleDeck(v.You), DeckOfOther(shown, v) ?? VisibleDeck(shown));
        var attacking = v.You.NonLands.Concat(shown.NonLands)
            .Any(card => Majik.Client.Ui.Interaction.CombatCopy.MarksAttacker(_controller.Tag(card, BoardZone.Battlefield).Text));
        _arena.Layout(field, lineY - o.Y, Local(_shownLands.GetGlobalRect()), Local(shownFront), Local(yourFront), Local(_yourLands.GetGlobalRect()),
            Centre(YourPlate.LifeRing) - o, Centre(ShownPlate.LifeRing) - o,
            new Vector2(centre.Position.X + centre.Size.X / 2 - o.X, _arena.Size.Y),
            v.You.IsActive, shown.IsActive, attacking,
            (shown.Lands.Count == 0, shown.NonLands.Count == 0), (v.You.Lands.Count == 0, v.You.NonLands.Count == 0));
    }

    // The text blocks over the arena get glass behind them (at layout, when the set of plates changes, and when the preview changes).
    private void UpdateGlass()
    {
        var o = _arena.GetGlobalRect().Position;
        _arena.SetGlass(GlassBlocks().Select(r => new Rect2(r.Position - o, r.Size)).ToList());
    }

    private IEnumerable<Rect2> GlassBlocks()
    {
        foreach (var plate in _otherPlates) yield return plate.GetGlobalRect();
        yield return YourPlate.GetGlobalRect();
        if (_previewHint.Visible) yield return _previewHint.GetGlobalRect();
        if (_stackCaption.Visible) yield return _stackCaption.GetGlobalRect().Merge(_stackInfo.GetGlobalRect());
        yield return _log.GetGlobalRect();
        yield return Cluster.GetGlobalRect();
    }

    // The bot's plate names its deck ("Bot — Burn"): a scripted board's other player has a list too.
    private static string? DeckNamed(string plate)
    {
        var cut = plate.IndexOf(" — ", StringComparison.Ordinal);
        var deck = cut < 0 ? null : plate[(cut + 3)..];
        return deck != null && Majik.Client.Session.BuiltInDecks.AllNames.Contains(deck) ? deck : null;
    }

    // A deck's colours from its list (a real game), else null (a scripted board: its visible cards).
    private FrameTint? DeckOf(string? deck) =>
        deck == null ? null : IdentityOf(Majik.Client.Session.BuiltInDecks.GetCardNames(deck));

    private FrameTint VisibleDeck(PlayerView p) =>
        IdentityOf(p.Hand.Concat(p.Lands).Concat(p.NonLands).Concat(p.Graveyard).Where(c => !c.IsHidden).Select(c => c.Name));

    private FrameTint IdentityOf(IEnumerable<string> names) =>
        DeckIdentity.Of(names.Select(n => Vm.Cards.Printed(n) is { } info
            ? (info.ColorIdentity, info.TypeLine.Contains("Land", StringComparison.Ordinal))
            : ((string?)null, false)));

    /// <summary>The shown player's card backs and count, global (layout audit).</summary>
    public Rect2? HiddenHandRect => _shownHand.OccupiedGlobal;

    /// <summary>The name the preview shows, or null (scenario state).</summary>
    public string? PreviewName => Fan is { } fan ? fan.PreviewName : _preview.ShownName;

    /// <summary>The floating preview's layer (layout audit, #77: its own text is under it).</summary>
    public Control PreviewLayer => _preview;

    /// <summary>Layout audit (#77): the floating preview as drawn and the card it previews (global), or null.</summary>
    public (Rect2 Overlay, Rect2? Anchor)? PreviewShown => _preview.Shown;

    // What the floating preview never covers (#77): the action cluster (the prompt's words, the
    // phase stops, the buttons), the log column and the stack's caption and info line.
    private IEnumerable<Rect2> PreviewKeepClear()
    {
        yield return Cluster.GetGlobalRect();
        if (_log.Visible) yield return _log.GetGlobalRect();
        if (Vm?.View is { Stack.Count: > 0 } && _stackInfo.Visible)
            yield return _stackCaption.GetGlobalRect().Merge(_stackInfo.GetGlobalRect());
    }

    // The hovered card where it settles (a hand card rises and grows on hover), as drawn: its
    // layout target turned by its rotation, in global coordinates, with its glow ring.
    // A card in a command zone is on a plate (#187): the preview goes clear of the whole left
    // column, so it never lies across that column's piles.
    private Rect2 PreviewAnchor(Control c)
    {
        var rect = AnchorRect(c);
        if (c is CardNode { Zone: BoardZone.Command })
            rect.Size = new Vector2(Math.Max(rect.Size.X, YourPlate.GetGlobalRect().End.X - rect.Position.X), rect.Size.Y);
        return rect;
    }

    public static Rect2 AnchorRect(Control c)
    {
        if (c is not CardNode { Target: { } target } card || card.GetParent() is not CanvasItem parent) return Drawn(c);
        var r = target.Rect;
        var centre = new Vector2(r.CentreX, r.CentreY);
        var turn = Mathf.DegToRad(target.RotationDegrees);
        var xf = parent.GetGlobalTransformWithCanvas();
        var corners = new[] { new Vector2(r.X, r.Y), new Vector2(r.Right, r.Y), new Vector2(r.X, r.Bottom), new Vector2(r.Right, r.Bottom) }
            .Select(p => xf * (centre + (p - centre).Rotated(turn))).ToList();
        var min = new Vector2(corners.Min(p => p.X), corners.Min(p => p.Y));
        var max = new Vector2(corners.Max(p => p.X), corners.Max(p => p.Y));
        return new Rect2(min, max - min).Grow(Tokens.RingWidth + 1);
    }

    private static Rect2 Drawn(Control c)
    {
        var t = c.GetGlobalTransformWithCanvas();
        var s = c.Size;
        var corners = new[] { t * Vector2.Zero, t * new Vector2(s.X, 0), t * new Vector2(0, s.Y), t * s };
        var min = new Vector2(corners.Min(p => p.X), corners.Min(p => p.Y));
        var max = new Vector2(corners.Max(p => p.X), corners.Max(p => p.Y));
        return new Rect2(min, max - min);
    }

    /// <summary>The action cluster, global (layout audit, #77).</summary>
    public Rect2 ClusterRect => Cluster.GetGlobalRect();

    public string? AreaName(Control c) => c == _preview.Card || c == Fan?.PreviewCard || ModalShells().Any(m => m.Preview.Card == c) ? "preview" : c == _log ? "log" : null;

    /// <summary>The open modals (not those fading out).</summary>
    public IEnumerable<ModalShell> ModalShells() => ModalLayer.GetChildren().OfType<ModalShell>().Where(m => !m.HasMeta(ModalShell.ClosingMeta));

    // A rebuilt modal frees its old tiles at the end of the frame: they are still in the tree until then.
    private static bool Freed(Node n)
    {
        for (var x = n; x != null; x = x.GetParent())
            if (x.IsQueuedForDeletion()) return true;
        return false;
    }

    /// <summary>Gallery (#149): hover the <paramref name="index"/>th card of the open modal.</summary>
    public void DebugModalHover(int index)
    {
        if (Fan is { } fan)
        {
            fan.DebugFocus(index);
            return;
        }
        var tiles = ModalShells().SelectMany(m => m.FindChildren("*", "", true, false).OfType<Majik.Client.Game.Table.Prompts.CardTile>()).Where(t => !Freed(t)).ToList();
        if (tiles.Count > 0) tiles[Math.Clamp(index, 0, tiles.Count - 1)].DebugHover();
    }

    // "On the stack" just above the top card, the info line just under it (inside the column).
    private void PlaceStackLabels()
    {
        if (Board.StackTop is not { } top)
        {
            _stackInfo.Visible = false;
            return;
        }
        var origin = Board.GetGlobalRect().Position - GetGlobalRect().Position;
        var col = _stackCol.GetGlobalRect();
        var left = col.Position.X - GetGlobalRect().Position.X;
        var x = Mathf.Max(left, origin.X + top.X);
        var width = left + col.Size.X - x;
        _stackCaption.Size = new Vector2(width, 0);
        _stackInfo.Visible = true;
        _stackInfo.Size = new Vector2(width, 0);
        var captionH = _stackCaption.GetCombinedMinimumSize().Y;
        var infoH = _stackInfo.GetCombinedMinimumSize().Y;
        // The top card stays centred on the combat line; its info line goes under the card and its
        // tag pill ("Casting") when that is clear of the column's bottom (the action cluster),
        // else under the caption, above the stack.
        var below = origin.Y + top.Bottom + Tokens.StackInfoGap;
        var colBottom = col.End.Y - GetGlobalRect().Position.Y;
        var captionY = origin.Y + Board.StackHighest - captionH - 12;
        if (below + infoH <= colBottom)
            _stackInfo.Position = new Vector2(x, below);
        else
        {
            captionY -= infoH + 4;
            _stackInfo.Position = new Vector2(x, captionY + captionH + 4);
        }
        _stackCaption.Position = new Vector2(x, captionY);
    }

    private Guid? _hoverStack;
    private Guid? _sourceMarked;

    private void UpdateArrows() => Arrows.SetArrows(_controller.Arrows().Concat(StackArrows()).ToList());

    /// <summary>Arrows from stack objects to their chosen targets (CR 601.2c): always for the top
    /// object, for the others only while hovered, so a deep stack does not become a web. Hidden
    /// targets (the viewer may not identify them) get no arrow.</summary>
    private IEnumerable<Arrow> StackArrows()
    {
        var v = Vm.View;
        for (var i = 0; i < v.Stack.Count; i++)
        {
            var item = v.Stack[i];
            if (i != 0 && item.Id != _hoverStack) continue;
            if (Board.RectOf(item.Id) is not Rect2 from) continue;
            foreach (var t in item.Targets)
            {
                if (t.IsHidden) continue;
                // A player: the head stops on the life sphere's edge, clear of the name beside it
                // (the plate never moves for an arrow). Everything else: inside the target.
                if (TargetRect(t.Id, v) is var (rect, depth, aim)) yield return Arrow.Between(from, rect, Tokens.Cyan, depth, aim);
            }
        }
    }

    /// <summary>What an arrow to <paramref name="id"/> ends on, in board coordinates, and how far in its tip lies:
    /// a player's life sphere, a card or stack entry on the board, or the pile (graveyard / exile) holding the card (#148).</summary>
    public (Rect2 Rect, float Depth, Vector2? Aim)? TargetRect(Guid id, MatchView v)
    {
        if (PlateOf(id) is { } target) return PlayerRect(target);
        if (Board.RectOf(id) is Rect2 card) return (card, Majik.Client.Ui.Layout.ArrowRoute.TipDepth, null);
        foreach (var (player, plate) in Seats(v))
        {
            if (player.Graveyard.Any(c => c.InstanceId == id)) return (BoardRect(plate.GraveButton), 0.5f, null);
            if (player.Exile.Any(c => c.InstanceId == id)) return (BoardRect(plate.ExileButton), 0.5f, null);
        }
        return null;
    }

    // A player: the head lands on the top of the life sphere, clear of the name beside it.
    private (Rect2, float, Vector2?) PlayerRect(PlayerPlate plate)
    {
        var ring = BoardRect(plate.LifeRing);
        return (ring, 0, new Vector2(ring.GetCenter().X, ring.Position.Y));
    }

    /// <summary>A control's rect in board coordinates.</summary>
    public Rect2 BoardRect(Control c) => new(c.GetGlobalRect().Position - Board.GetGlobalRect().Position, c.GetGlobalRect().Size);

    /// <summary>The centre of the pile (graveyard / exile button) holding <paramref name="cardInstanceId"/>,
    /// in board coordinates, or null when no pile holds it: an arrow to a target in a pile ends there.</summary>
    public Vector2? PileCentre(Guid cardInstanceId)
    {
        var v = Vm.View;
        foreach (var (player, plate) in Seats(v))
        {
            if (player.Graveyard.Any(c => c.InstanceId == cardInstanceId)) return Centre(plate.GraveButton);
            if (player.Exile.Any(c => c.InstanceId == cardInstanceId)) return Centre(plate.ExileButton);
        }
        return null;
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true } key) return;
        if (Result is { } result)
        {
            // The board takes no more keys. Closing the log leaves nothing focused: back to the result.
            if (key.Keycode is Key.Tab or Key.Left or Key.Right or Key.Up or Key.Down && GetViewport().GuiGetFocusOwner() == null)
            {
                result.FocusPrimary();
                GetViewport().SetInputAsHandled();
            }
            return;
        }
        // Keyboard focus: with nothing focused, Tab or an arrow key lands on the first card you
        // can act on (else the first card in hand); from there Godot's focus moves (Tab in
        // order, arrows to the nearest card in that direction) and Enter acts on the card.
        if (key.Keycode is Key.Tab or Key.Left or Key.Right or Key.Up or Key.Down && GetViewport().GuiGetFocusOwner() == null)
        {
            if (FirstFocusable() is { } first)
            {
                first.GrabFocus();
                GetViewport().SetInputAsHandled();
            }
            return;
        }
        if (key.Echo) return;
        // #164: a reveal or look waits for OK, Enter, Space or Esc, whatever else is open.
        if (key.Keycode is Key.Space or Key.Enter or Key.KpEnter or Key.Escape && Reveal.Acknowledge())
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (key.Keycode == Key.Space)
        {
            // Over a browsed pile Space closes it, never passes.
            if (IsBrowsing) CloseBrowse();
            else _controller.Primary();
            GetViewport().SetInputAsHandled();
        }
        else if (key.Keycode == Key.F6 && !key.CtrlPressed && !key.AltPressed && !key.ShiftPressed)
        {
            ToggleYield();
            GetViewport().SetInputAsHandled();
        }
        else if (key.Keycode == Key.L && !key.CtrlPressed && !key.AltPressed)
        {
            _logCollapsed = !_logCollapsed;
            UpdateLogWidth();
            GetViewport().SetInputAsHandled();
        }
        else if (key.Keycode == Key.Escape)
        {
            if (IsBrowsing && !ModalShells().Any()) CloseBrowse();
            else _controller.Cancel();
            GetViewport().SetInputAsHandled();
        }
    }

    /// <summary>F6 (#150): yield until my next turn; per match, never saved.</summary>
    public TurnYield Yield { get; } = new();

    /// <summary>Turn the yield on or off (F6 or its button) and show it; turning it on passes a priority window shown now.</summary>
    public void ToggleYield()
    {
        Yield.Toggle(Vm.View);
        if (_controller is PriorityController priority && Yield.On) priority.YieldNow();
        else _controller.Refresh();
    }

    /// <summary>Gallery (#150): the yield is on.</summary>
    public void DebugYield()
    {
        if (!Yield.On) Yield.Toggle(Vm.View);
        _controller.Refresh();
    }

    private VBoxContainer _stackCol = null!;
    private VBoxContainer _right = null!;
    private bool _logCollapsed;
    private bool _logWide = Tokens.LogWideByDefault;
    private MarginContainer? _outer;

    /// <summary>#39: on an ultrawide the play area (plates, board, right column) is at most 16:9,
    /// centred; the table surface behind it runs on to the edges.</summary>
    private void CentrePlayArea()
    {
        if (_outer == null) return;
        var (left, _) = Majik.Client.Ui.Layout.UiScale.PlayArea(Size.X, Size.Y);
        var side = 14 + Mathf.Floor(left);
        _outer.AddThemeConstantOverride("margin_left", (int)side);
        _outer.AddThemeConstantOverride("margin_right", (int)side);
    }

    /// <summary>The right side (board E): the action cluster's width, split into the stack column
    /// and a narrow log column above it. The log's widen button gives it the stack column's spare
    /// room; L hides it (the stack column takes the room).</summary>
    private void UpdateLogWidth()
    {
        _log.Visible = !_logCollapsed;
        var log = _logCollapsed ? 0 : _logWide ? Tokens.LogWide : Tokens.LogCompact;
        var stack = _logCollapsed ? Tokens.RightColumn : Mathf.Max(Tokens.RightColumn - Tokens.ColumnGap - log, 150);
        _stackCol.CustomMinimumSize = new Vector2(stack, 0);
        _log.CustomMinimumSize = new Vector2(log, 0);
        _log.Wide = _logWide;
        _right.CustomMinimumSize = new Vector2(_logCollapsed ? Tokens.RightColumn : stack + Tokens.ColumnGap + log, 0);
    }

    private Control? FirstFocusable()
    {
        if (Fan is { TakesScreen: true } fan && !ModalShells().Any()) return fan;
        var modal = Covered;
        var cards = (modal ? ModalLayer : (Node)Board).FindChildren("*", nameof(CardNode), true, false).OfType<CardNode>()
            .Where(c => c.FocusMode == FocusModeEnum.All && c.IsVisibleInTree())
            .OrderBy(c => c.Zone == BoardZone.Hand ? 1 : 0).ThenBy(c => c.GlobalPosition.Y).ThenBy(c => c.GlobalPosition.X)
            .ToList();
        return cards.FirstOrDefault(c => c.Zone != BoardZone.Hand) ?? cards.FirstOrDefault();
    }

    public override void _Process(double delta)
    {
        if (Result != null) return;
        LinkTabRing();
        Reveal.Sync();
        if (Fan is { Held: true } held && held.HeldFor > Tokens.FanHoldSeconds) CloseFan();
    }

    /// <summary>Autoplay hook: the first time a prompt kind shows, stage a representative
    /// mid-interaction state and capture it. True while the capture is in progress.</summary>
    public bool TryDebugShot(PromptModel prompt, Screenshots? shots, ISet<string> seen)
    {
        if (shots == null || !ReferenceEquals(prompt, _shownPrompt)) return false;
        if (shots.Busy) return true;
        var name = ShotName(prompt);
        if (name == null || shots.Has(name)) return false;
        _controller.DebugStage();
        return shots.Take(name);
    }

    /// <summary>Debug gallery: stage the current prompt mid-choice.</summary>
    public void DebugStage() => _controller.DebugStage();

    /// <summary>Gallery: click a card as the player would (opens a "How do you cast it?" sheet).</summary>
    public void DebugClick(Guid key)
    {
        if (Board.NodeOf(key) is { } node)
        {
            _controller.CardClicked(node);
            return;
        }
        // A card already in the fan: click it. Else open its pile, as a click on the pile does.
        if (Fan?.Has(key) == true)
        {
            Fan.DebugSelect(key);
            return;
        }
        var v = Vm.View;
        foreach (var player in v.Players)
        {
            if (player.Graveyard.Any(c => c.InstanceId == key)) OpenPile(player, PickHomes.Graveyard);
            else if (player.Exile.Any(c => c.InstanceId == key)) OpenPile(player, PickHomes.Exile);
            else continue;
            return;
        }
    }

    private string? ShotName(PromptModel prompt)
    {
        var res = GetViewport().GetVisibleRect().Size;
        var suffix = SessionHost.Instance.Args.Get("resolution") is { } r ? $"-{r}" : "";
        return prompt switch
        {
            PriorityPrompt p when p.CastableCardIds.Count + p.PlayableLandIds.Count > 0 => "03-priority-playable" + suffix,
            AttackersPrompt a when a.EligibleAttackerIds.Count > 0 && suffix == "" => "04-declare-attackers",
            BlockersPrompt b when b.EligibleBlockerIds.Count > 0 && suffix == "" => "05-declare-blockers",
            TargetsPrompt when suffix == "" => "06-choose-target",
            MulliganPrompt when suffix == "" => "07-modal-row-mulligan",
            _ when suffix == "" => "20-" + prompt.GetType().Name.Replace("Prompt", "").ToLowerInvariant(),
            _ => null,
        };
    }
}
