#if DEBUG
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using Majik.Client.Game.Autoload;
using Majik.Client.Game.Table;
using Majik.Client.Game.Table.Prompts;
using Majik.Client.Presentation.Match;
using Majik.Client.Presentation.Prompts;
using Majik.Client.Session;
using Majik.Client.Session.Scripting;
using Majik.Client.Ui.Board;
using Majik.Client.Ui.Layout;
using Majik.Client.Ui.Scenario;
using Majik.Core.Api.Commands;
using MatchScreen = Majik.Client.Game.Scenes.Match;

namespace Majik.Client.Game.Debug;

/// <summary>
/// Layer 5 of the visual check, debug builds only (compiled out of release exports, and refused
/// when <c>OS.IsDebugBuild()</c> is false): <c>-- --scenario-host</c> lets an xUnit test drive the
/// client the way a player does. It listens on 127.0.0.1 at a random port (printed as
/// <c>[scenario-host] port N</c>), takes one connection, and answers one JSON request per line.
/// <para>Reads may use the view model; every action is a real input event (mouse or key) through
/// <see cref="UiInput"/>. Nothing here calls <c>Intents</c> or the session to change the game.
/// The only set-up requests are <c>start</c> (a seeded local game, like Deck select's Start),
/// <c>decks</c> (a fresh deck select) and <c>board</c> / <c>refuse-next</c> (a scripted gallery
/// board and its scripted engine).</para>
/// </summary>
public partial class ScenarioHost : Node
{
    private TcpListener? _listener;
    private StreamWriter? _out;
    private readonly ConcurrentQueue<string> _in = new();
    private volatile bool _closed;
    private Op? _op;
    private readonly DemoSession _demo = new();
    private bool _demoAttached;

    // What happened, for assertions and failure reports.
    private readonly List<string> _commands = new();
    private readonly List<string> _actions = new();
    private MatchViewModel? _watched;
    private PromptModel? _lastPrompt;
    private int _promptSeq;
    private double _promptAge;
    private double _clock;

    public override void _Ready()
    {
        // Compiled out of release exports (#if DEBUG); refused in any export (the "template"
        // feature), so only a run from the project folder can serve scenario tests.
        if (!OS.IsDebugBuild() || OS.HasFeature("template"))
        {
            GD.PrintErr("[scenario-host] refused: only from the project in a debug build, never in an export");
            SessionHost.Instance.Quit(2);
            return;
        }
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start(1);
        var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        GD.Print($"[scenario-host] port {port}");
        var thread = new System.Threading.Thread(Listen) { IsBackground = true, Name = "scenario-host" };
        thread.Start();
    }

    private void Listen()
    {
        try
        {
            using var client = _listener!.AcceptTcpClient();
            _listener.Stop();
            var stream = client.GetStream();
            _out = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (reader.ReadLine() is { } line) _in.Enqueue(line);
        }
        catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
        {
            // The test went away.
        }
        _closed = true;
    }

    public override void _ExitTree() => _listener?.Stop();

    // ── The frame loop ────────────────────────────────────────────────────
    public override void _Process(double delta)
    {
        _clock += delta;
        Track(delta);
        if (_closed && _op == null && _in.IsEmpty)
        {
            SessionHost.Instance.Quit(0);
            _closed = false;
            return;
        }
        if (_op == null && _in.TryDequeue(out var line))
        {
            JsonObject req;
            try { req = JsonNode.Parse(line)!.AsObject(); }
            catch (JsonException e) { Reply(Fail($"bad request: {e.Message}")); return; }
            _op = new Op(req, (string?)req["op"] ?? "", _clock);
        }
        if (_op == null) return;
        _op.Frames++;
        JsonObject? reply;
        try { reply = Step(_op); }
        catch (SelectorException e) { reply = Fail(e.Message); }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or KeyNotFoundException or FormatException)
        {
            reply = Fail($"{_op.Name}: {e.Message}");
        }
        if (reply == null) return;
        _op = null;
        Reply(reply);
    }

    private void Track(double delta)
    {
        var vm = SessionHost.Instance.ViewModel;
        if (vm != _watched)
        {
            if (_watched != null) _watched.Submitted -= OnSubmitted;
            _watched = vm;
            if (vm != null) vm.Submitted += OnSubmitted;
        }
        _promptAge += delta;
        if (vm != null && !ReferenceEquals(vm.CurrentPrompt, _lastPrompt))
        {
            _lastPrompt = vm.CurrentPrompt;
            if (_lastPrompt != null) _promptSeq++;
            _promptAge = 0;
        }
    }

    private void OnSubmitted(GameCommand c) => Remember(_commands, $"{c.GetType().Name.Replace("Command", "")} {UiDriver.Summary(c)}");

    private static void Remember(List<string> list, string line)
    {
        list.Add(line);
        if (list.Count > 40) list.RemoveAt(0);
    }

    private void Reply(JsonObject o)
    {
        try { _out?.WriteLine(o.ToJsonString()); }
        catch (IOException) { _closed = true; }
    }

    private static JsonObject Ok(JsonObject? o = null)
    {
        o ??= new JsonObject();
        o["ok"] = true;
        return o;
    }

    private static JsonObject Fail(string message) => new() { ["ok"] = false, ["error"] = message };

    private sealed class Op(JsonObject req, string name, double started)
    {
        public JsonObject Req { get; } = req;
        public string Name { get; } = name;
        public double Started { get; } = started;
        public int Frames { get; set; }
        public int Stage { get; set; }
        public int Point { get; set; }
        public int Tabs { get; set; }
        public int Waited { get; set; }
        public Control? Target { get; set; }
        public ScreenNode? Node { get; set; }
        public Vector2 At { get; set; }
        public UiDriver? Driver { get; set; }
    }

    private MatchScreen? Match => GetTree().CurrentScene is MatchScreen { Result: null } match ? match : null;

    private JsonObject SearchAgain()
    {
        _demo.SearchAgain = true;
        return Ok();
    }

    /// <summary>The zone fan on screen: which one (its node id), how many cards it holds, how it
    /// stands, its group labels and its chosen cards.</summary>
    private JsonObject Fan() => Match?.Fan is { } fan
        ? Ok(new JsonObject
        {
            ["node"] = fan.GetInstanceId().ToString(), ["cards"] = fan.CardCount, ["mode"] = fan.Mode.ToString(),
            ["labels"] = new JsonArray(fan.Labels.Select(l => (JsonNode)l!).ToArray()),
            ["chosen"] = new JsonArray(fan.State().Where(c => c.Chosen).Select(c => (JsonNode)c.Name!).ToArray()),
        })
        : Ok(new JsonObject { ["node"] = null, ["cards"] = 0 });

    private double Elapsed(Op op) => _clock - op.Started;

    // ── Requests ──────────────────────────────────────────────────────────
    private JsonObject? Step(Op op) => op.Name switch
    {
        "hello" => Ok(new JsonObject { ["screen"] = ScreenName() }),
        "start" => Start(op),
        "board" => Board(op),
        "decks" => Decks(op),
        "type" => Type(op),
        "drive-damage-division" => DriveDamageDivision(op),
        "drive-declaration-review" => DriveDeclarationReview(op),
        "texts" => Ok(Texts()),
        "refuse-next" => RefuseNext(op),
        "search-again" => SearchAgain(),
        "fan" => Fan(),
        "setting" => Setting(op),
        "state" => Ok(State()),
        "nodes" => Ok(new JsonObject { ["nodes"] = JsonSerializer.SerializeToNode(Collect().Nodes) }),
        "find" => Find(op),
        "click" => Click(op),
        "click-away" => ClickAway(op),
        "hover" => Hover(op),
        "key" => KeyPress(op),
        "focus" => Focus(op),
        "wait" => Wait(op),
        "capture" => Capture(op),
        "audit" => Audit(op),
        "quit" => Quit(),
        _ => Fail($"unknown op '{op.Name}'"),
    };

    /// <summary>A fresh deck select against the bot, as the main menu opens it: nothing imported,
    /// Modern, two players, the engine's own decks and checks. <c>seed</c> fills the seed box, so a
    /// game started from it replays.</summary>
    private JsonObject? Decks(Op op)
    {
        if (op.Stage == 0)
        {
            var host = SessionHost.Instance;
            host.EndMatch();
            _commands.Clear();
            _actions.Clear();
            host.TableSize = 2;
            host.FirstSeat = null;
            host.ImportedDeck = null;
            host.ImportedCommander = null;
            host.UseImported = false;
            host.ImportText = "";
            host.Format = MatchFormat.Modern;
            host.DeckMode = DeckSelectMode.Bot;
            host.GoTo(Screens.DeckSelect);
            Remember(_actions, "deck select");
            op.Stage = 1;
            op.Frames = 0;
            return null;
        }
        if (Elapsed(op) > 60) return Fail("deck select did not come up within 60 s");
        // A couple of frames, so the scene that was there is gone and the new one is laid out.
        if (op.Frames < 3 || GetTree().CurrentScene is not Scenes.DeckSelect { Settled: true } screen) return null;
        screen.SeedBox.Text = ((int?)op.Req["seed"] ?? 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Ok();
    }

    /// <summary>Key events into the focused text box, as a player types or pastes; <c>replace</c>
    /// selects what is there first.</summary>
    private JsonObject? Type(Op op)
    {
        var text = (string?)op.Req["text"] ?? throw new ArgumentException("text is required");
        if (op.Stage == 0)
        {
            var box = GetViewport().GuiGetFocusOwner();
            if (box is not TextEdit and not LineEdit) return Fail("no text box has the focus");
            if ((bool?)op.Req["replace"] ?? false)
            {
                if (box is TextEdit multiLine) multiLine.SelectAll();
                else UiInput.Key(Key.A, ctrl: true);
            }
            UiInput.Type(text);
            Remember(_actions, $"type {text.Length} characters");
            op.Target = box;
            op.Stage = 1;
            op.Frames = 0;
            return null;
        }
        if (op.Frames < 3) return null;
        var typed = op.Target is LineEdit line ? line.Text : ((TextEdit)op.Target!).Text;
        return typed == text ? Ok() : Fail($"the box holds \"{typed}\", not the typed text");
    }

    /// <summary>Every line of words on screen, in tree order.</summary>
    private JsonObject Texts()
    {
        var texts = All(GetTree().Root)
            .Select(n => n switch { Label l when l.IsVisibleInTree() => l.Text, RichTextLabel r when r.IsVisibleInTree() => r.Text, _ => "" })
            .Where(t => t.Length > 0);
        return new JsonObject { ["texts"] = new JsonArray(texts.Select(t => (JsonNode)t!).ToArray()) };
    }

    private JsonObject Quit()
    {
        SessionHost.Instance.Quit(0);
        return Ok();
    }

    // The result opens over the match screen and counts as its own screen.
    private string ScreenName() => GetTree().CurrentScene is MatchScreen { Result: not null }
        ? nameof(Scenes.GameOver) : GetTree().CurrentScene?.GetType().Name ?? "";

    /// <summary>A seeded local game, started as Deck select's Start button does. A seed replays the
    /// same game (the bot's search is bounded by work, not time, engine #3906); the request's
    /// <c>deterministic</c> flag is no longer needed and is ignored.</summary>
    private JsonObject Start(Op op)
    {
        var deck = (string?)op.Req["deck"] ?? "Prowess";
        var bot = (string?)op.Req["bot"] ?? "Burn";
        var seed = (int?)op.Req["seed"] ?? 1;
        var position = (string?)op.Req["position"];
        _commands.Clear();
        _actions.Clear();
        if (position == "commander")
        {
            // A real game from a set starting position (#187).
            var (session, options) = Majik.Client.Session.Scripting.CommanderPosition.Start(seed);
            SessionHost.Instance.Attach(session, options);
            _demoAttached = false;
            Remember(_actions, $"start the Commander position, seed {seed}");
            return Ok();
        }
        if (position is "declaration-review" or "block-review")
        {
            var (session, options) = position == "block-review"
                ? DeclarationReviewPosition.StartBlocks(seed)
                : DeclarationReviewPosition.Start(seed);
            SessionHost.Instance.Attach(session, options);
            _demoAttached = false;
            Remember(_actions, $"start the declaration review position, seed {seed}");
            return Ok();
        }
        SessionHost.Instance.StartLocalGame(new LocalGameOptions("You", deck, bot, seed));
        Remember(_actions, $"start {deck} vs {bot} seed {seed}");
        return Ok();
    }

    /// <summary>A scripted gallery board (<see cref="DemoBoards"/>) with its prompt; the scripted
    /// engine accepts every answer (or refuses the next one after <c>refuse-next</c>).</summary>
    private JsonObject? Board(Op op)
    {
        var name = (string?)op.Req["name"] ?? throw new ArgumentException("name is required");
        if (op.Stage == 0)
        {
            var scenes = DemoBoards.Scenes(_demo.ViewerId, _demo.BotId, forScenario: true);
            var scene = scenes.FirstOrDefault(s => s.Item1 == name);
            if (scene.Item1 == null)
                return Fail($"no board '{name}'. Boards: {string.Join(", ", scenes.Select(s => s.Item1))}");
            if (!_demoAttached)
            {
                SessionHost.Instance.Attach(_demo, new LocalGameOptions("You", "Prowess", "Burn", 0));
                _demoAttached = true;
            }
            _commands.Clear();
            _actions.Clear();
            _demo.RejectWith = null;
            _demo.SearchAgain = false;
            Match?.DebugReset();
            _demo.Show(scene.Item2, scene.Item3);
            Remember(_actions, $"board {name}");
            op.Stage = 1;
            return null;
        }
        if (Elapsed(op) > 10) return Fail($"board '{name}' did not come up within 10 s");
        return Settled() ? Ok() : null;
    }

    /// <summary>A player setting, as the Settings modal would change it (set before a game).</summary>
    private JsonObject Setting(Op op)
    {
        var name = (string?)op.Req["name"];
        var value = (bool?)op.Req["value"] ?? throw new ArgumentException("value is required");
        var s = SessionHost.Instance.Settings;
        switch (name)
        {
            case "autoPayMana": s.AutoPayMana = value; break;
            default: return Fail($"unknown setting '{name}' (known: autoPayMana)");
        }
        Remember(_actions, $"setting {name} = {value}");
        return Ok();
    }

    private JsonObject RefuseNext(Op op)
    {
        _demo.RejectWith = (string?)op.Req["reason"] ?? "Refused.";
        _demo.RejectOnce = true;
        return Ok();
    }

    private JsonObject? DriveDamageDivision(Op op)
    {
        if (op.Driver == null)
        {
            if (Match is not { } match || match.Vm.CurrentPrompt is not DamageDivisionPrompt prompt)
                return Fail("no damage division prompt");
            var target = (int?)op.Req["recipient"] ?? 0;
            if (target < 0 || target >= prompt.Targets.Count) return Fail("recipient index is outside the prompt");
            var allocations = prompt.Targets.Select((t, i) =>
                new DamageDivisionAllocationDto(t.TargetId, i == target ? prompt.TotalDamage : 0)).ToArray();
            StartDriver(op, match, prompt, new ChooseDamageDivisionCommand(allocations));
            return null;
        }
        return FinishDriver(op.Driver);
    }

    private JsonObject? DriveDeclarationReview(Op op)
    {
        if (op.Driver == null)
        {
            if (Match is not { } match || match.Vm.CurrentPrompt is not
                (AttackersPrompt { Proposal: not null } or BlockersPrompt { Proposal: not null }) ||
                SessionHost.Instance.Session?.GetState() is not { } state)
                return Fail("no declaration review prompt");
            var prompt = match.Vm.CurrentPrompt;
            StartDriver(op, match, prompt, new SimplePromptAnswerer(AnswerPolicy.Passive).Answer(prompt.Raw, state));
            return null;
        }
        return FinishDriver(op.Driver);
    }

    private void StartDriver(Op op, MatchScreen match, PromptModel prompt, GameCommand command)
    {
        var input = (string?)op.Req["input"] == "keyboard" ? DriveInput.Keyboard : DriveInput.Mouse;
        op.Driver = new UiDriver(input, _ => null) { Strict = true };
        AddChild(op.Driver);
        op.Driver.Drive(match, match.Vm, prompt, command, "scenario");
    }

    private JsonObject? FinishDriver(UiDriver driver)
    {
        if (driver.Busy) return null;
        driver.QueueFree();
        return driver.Failures.FirstOrDefault() is { } failure ? Fail(failure.Reason) : Ok();
    }

    // ── Reading the screen ────────────────────────────────────────────────
    /// <summary>True when a prompt for the viewer is up, nothing is being submitted and nothing moves.</summary>
    private bool Settled()
    {
        if (GetTree().CurrentScene is Scenes.DeckSelect decks) return decks.Settled;
        var m = Match;
        var vm = SessionHost.Instance.ViewModel;
        if (m == null || vm == null || m.Vm != vm) return false;
        if (vm.Ended != null) return true;
        // A scripted board after its answer: the scripted engine sends no next prompt.
        if (vm.CurrentPrompt == null && SessionHost.Instance.Session == _demo)
            return !vm.IsSubmitting && !m.Board.LiveNodes.Any(n => n.IsMoving);
        return vm.CurrentPrompt != null && !vm.IsSubmitting && _promptAge >= 0.35 && !m.Board.LiveNodes.Any(n => n.IsMoving);
    }

    private JsonObject State()
    {
        var o = new JsonObject
        {
            ["screen"] = ScreenName(),
            ["promptSeq"] = _promptSeq,
            ["settled"] = Settled(),
            ["commands"] = new JsonArray(_commands.TakeLast(20).Select(c => (JsonNode)c!).ToArray()),
            ["actions"] = new JsonArray(_actions.TakeLast(20).Select(c => (JsonNode)c!).ToArray()),
        };
        var vm = SessionHost.Instance.ViewModel;
        var m = Match;
        if (vm == null) return o;
        var p = vm.CurrentPrompt;
        o["submitting"] = vm.IsSubmitting;
        o["ended"] = vm.Ended?.Outcome.ToString();
        o["rejection"] = vm.LastRejection;
        o["log"] = new JsonArray(vm.Log.Where(l => !l.IsMinor).TakeLast(30).Select(l => (JsonNode)l.Text!).ToArray());
        if (p != null)
            o["prompt"] = new JsonObject
            {
                ["kind"] = KindOf(p),
                ["text"] = p.Text,
            };
        var v = vm.View;
        o["turn"] = v.TurnNumber;
        o["players"] = v.Players.Count;
        o["phase"] = v.Phase;
        o["yourTurn"] = v.IsYourTurn;
        o["stack"] = new JsonArray(v.Stack.Select(s => (JsonNode)s.Description!).ToArray());
        o["you"] = Player(v.You, true);
        // The scenario protocol's "opponent" is the other player whose side of the table is drawn
        // (the scenarios are two-seat games: that is the one other player).
        o["opponent"] = Player(m?.Shown ?? TableFocus.Shown(v), false);
        if (m != null)
        {
            o["headline"] = m.Cluster.Heading;
            o["hint"] = m.Cluster.Hint;
            o["primary"] = new JsonObject
            {
                ["label"] = m.Cluster.Primary.Text,
                ["visible"] = m.Cluster.Primary.IsVisibleInTree(),
                ["enabled"] = !m.Cluster.Primary.Disabled,
            };
            o["rejectionShown"] = m.Rejection;
            o["modalOpen"] = m.ModalLayer.GetChildCount() > 0;
        o["preview"] = m.PreviewName;
        }
        o["focus"] = GetViewport().GuiGetFocusOwner()?.GetPath().ToString();
        return o;
    }

    private static string KindOf(PromptModel p) => p is ChoicePrompt { IsModes: true } ? "Modes" : p.GetType().Name.Replace("Prompt", "");

    private static JsonObject Player(PlayerView p, bool you)
    {
        static JsonArray Cards(IEnumerable<CardView> cards) => new(cards.Select(c => (JsonNode)new JsonObject
        {
            ["id"] = c.InstanceId.ToString(),
            ["name"] = c.Name,
            ["types"] = string.Join(" ", c.Types),
            ["tapped"] = c.Tapped,
            ["highlight"] = c.Highlight.ToString(),
            ["manaCost"] = c.ManaCost,
        }).ToArray());
        static JsonArray Names(IEnumerable<CardView> cards) => new(cards.Select(c => (JsonNode)(c.IsHidden ? "(hidden)" : c.Name)!).ToArray());
        return new JsonObject
        {
            ["id"] = p.Id.ToString(),
            ["name"] = p.Name,
            ["life"] = p.Life,
            ["handCount"] = p.HandCount,
            ["hand"] = you ? Cards(p.Hand) : new JsonArray(),
            ["battlefield"] = Cards(p.Lands.Concat(p.NonLands)),
            ["graveyard"] = Names(p.Graveyard),
            ["exile"] = Names(p.Exile),
            ["library"] = p.LibraryCount,
            ["command"] = Cards(p.Command),
            ["commanderTax"] = new JsonArray(p.Commanders.Select(c => (JsonNode)c.Tax!).ToArray()),
            ["commanderDamage"] = new JsonArray(p.CommanderDamage.Select(d => (JsonNode)d.Damage).ToArray()),
        };
    }

    private static IEnumerable<Node> All(Node root)
    {
        foreach (var c in root.GetChildren())
        {
            if (c.IsQueuedForDeletion()) continue;
            yield return c;
            if (c is CardNode) continue;
            foreach (var d in All(c)) yield return d;
        }
    }

    /// <summary>Everything a player could act on, with a handle back to its control.</summary>
    // The scenario protocol's zone words; a revealed card in the shown player's hand keeps the
    // word the two-seat scenarios use.
    private static string ZoneWord(BoardZone zone) => zone == BoardZone.ShownHand ? "opphand" : zone.ToString().ToLowerInvariant();

    private (List<ScreenNode> Nodes, List<Control> Controls) Collect()
    {
        var nodes = new List<ScreenNode>();
        var controls = new List<Control>();
        var m = Match;
        var vm = SessionHost.Instance.ViewModel;
        var shownCards = vm == null ? new HashSet<Guid>()
            : (m?.Shown ?? TableFocus.Shown(vm.View)).Battlefield.Select(c => c.InstanceId).ToHashSet();
        var exclude = new HashSet<Control>();
        // A modal fading out (ModalShell.Close) is already gone for the player.
        static bool Closing(Node n)
        {
            for (var x = n; x != null; x = x.GetParent())
                if (x.HasMeta(Ui.ModalShell.ClosingMeta)) return true;
            return false;
        }
        void Add(Control c, ScreenNodeKind kind, string name, Func<ScreenNode, ScreenNode> fill)
        {
            var node = fill(new ScreenNode(controls.Count, kind, name)
            {
                Rect = WindowRect(c),
                Visible = c.IsVisibleInTree(),
                Enabled = c is not BaseButton { Disabled: true },
                Focused = c.HasFocus(),
                Path = c.GetPath().ToString(),
            });
            nodes.Add(node);
            controls.Add(c);
        }
        if (m != null)
        {
            foreach (var n in m.Board.LiveNodes)
                Add(n, ScreenNodeKind.Card, n.Face.Name, s => s with
                {
                    Id = n.Key,
                    Zone = ZoneWord(n.Zone),
                    Owner = n.Zone == BoardZone.Battlefield ? (shownCards.Contains(n.Key) ? "opponent" : "you") : null,
                    Glow = n.GlowKind.ToString(),
                    GlowColour = n.GlowColourName,
                    Dim = n.IsDim,
                    Tapped = n.Card?.Tapped ?? false,
                });
            Add(m.YourPlate.LifeRing, ScreenNodeKind.Plate, "You", s => s with { Owner = "you" });
            Add(m.ShownPlate.LifeRing, ScreenNodeKind.Plate, vm == null ? "Opponent" : m.Shown.ShortName, s => s with { Owner = "opponent" });
            exclude.Add(m.YourPlate.LifeRing);
            exclude.Add(m.ShownPlate.LifeRing);
            // The graveyard / exile piles: "Grave" / "Exile" (the count is not part of the name), by owner.
            foreach (var (plate, owner) in new[] { (m.YourPlate, "you"), (m.ShownPlate, "opponent") })
                foreach (var (pile, name) in new[] { ((BaseButton)plate.GraveButton, "Grave"), ((BaseButton)plate.ExileButton, "Exile") })
                {
                    exclude.Add(pile);
                    if (pile.IsVisibleInTree()) Add(pile, ScreenNodeKind.Button, name, s => s with { Owner = owner });
                }
            // The zone fan's cards, by their id ("fan"); its large preview is not one of them.
            var fanCards = new HashSet<CardNode>();
            if (m.Fan is { Held: false } fan)
            {
                var state = fan.State().ToDictionary(x => x.Id);
                foreach (var n in All(fan).OfType<CardNode>().Where(n => state.ContainsKey(n.Key)))
                {
                    var card = state[n.Key];
                    fanCards.Add(n);
                    Add(n, ScreenNodeKind.Card, card.Name, s => s with
                    {
                        Id = n.Key,
                        Zone = "fan",
                        Glow = card.Glow.ToString(),
                        GlowColour = n.GlowColourName,
                        Dim = n.IsDim,
                    });
                }
            }
            foreach (var n in All(m.ModalLayer).OfType<CardNode>().Where(n => !fanCards.Contains(n)))
            {
                var tag = n.GetParent() is Control t && t.HasMeta(ModalController.AnswerMeta) ? (string)t.GetMeta(ModalController.AnswerMeta) : null;
                Add(n, ScreenNodeKind.Card, n.Face.Name, s => s with
                {
                    Id = n.Key == Guid.Empty ? null : n.Key,
                    Zone = "modal",
                    Tag = tag,
                    Glow = n.GlowKind.ToString(),
                    GlowColour = n.GlowColourName,
                    Dim = n.IsDim,
                });
            }
        }
        foreach (var b in All(GetTree().Root).OfType<BaseButton>())
        {
            if (exclude.Contains(b) || !b.IsVisibleInTree() || Closing(b)) continue;
            var text = b is Button bt ? bt.Text : "";
            if (b.HasMeta(ModalController.AnswerMeta))
            {
                var tag = (string)b.GetMeta(ModalController.AnswerMeta);
                Add(b, ScreenNodeKind.Row, text.Length > 0 ? text : tag, s => s with { Tag = tag });
                continue;
            }
            if (text.Length == 0) continue;
            var primary = (m != null && b == m.Cluster.Primary) || b.ThemeTypeVariation == Theme.NightglassTheme.V.Primary;
            var role = primary ? "primary" : text is "Cancel" or "Close" or "Back" ? "cancel" : null;
            Add(b, ScreenNodeKind.Button, text, s => s with { Role = role });
        }
        foreach (var field in All(GetTree().Root).OfType<LineEdit>()
            .Where(f => f.IsVisibleInTree() && !Closing(f) && f.HasMeta(ModalController.AnswerMeta)))
            Add(field, ScreenNodeKind.Row, field.Text, s => s with { Tag = field.GetMeta(ModalController.AnswerMeta).AsString() });
        return (nodes, controls);
    }

    /// <summary>The control's rectangle in window (screenshot) pixels.</summary>
    private static Box WindowRect(Control c)
    {
        var a = UiInput.PointInWindow(c, Vector2.Zero, out _);
        var b = UiInput.PointInWindow(c, Vector2.One, out _);
        return new Box(Mathf.Min(a.X, b.X), Mathf.Min(a.Y, b.Y), Mathf.Abs(b.X - a.X), Mathf.Abs(b.Y - a.Y));
    }

    private (ScreenNode Node, Control Control) Resolve(JsonObject req)
    {
        var selector = req["selector"]?.Deserialize<Selector>() ?? throw new ArgumentException("selector is required");
        var (nodes, controls) = Collect();
        var node = SelectorResolver.Resolve(selector, nodes);
        return (node, controls[node.Handle]);
    }

    /// <summary>The op's control again: the same one if still live, else the selector's match now.</summary>
    private Control? Again(Op op)
    {
        if (op.Target != null && IsInstanceValid(op.Target) && op.Target.IsInsideTree() && !op.Target.IsQueuedForDeletion()) return op.Target;
        try
        {
            op.Target = Resolve(op.Req).Control;
            return op.Target;
        }
        catch (SelectorException)
        {
            return null;
        }
    }

    private JsonObject Find(Op op)
    {
        var selector = op.Req["selector"]?.Deserialize<Selector>() ?? throw new ArgumentException("selector is required");
        var nodes = Collect().Nodes;
        var matches = SelectorResolver.Matches(selector, nodes.Where(n => n.Visible));
        return Ok(new JsonObject
        {
            ["matches"] = JsonSerializer.SerializeToNode(matches),
            ["screen"] = SelectorResolver.Describe(nodes),
        });
    }

    // ── Acting through input events ───────────────────────────────────────
    private JsonObject? Click(Op op)
    {
        if (op.Stage == 0)
        {
            var (node, control) = Resolve(op.Req);
            if (!node.Enabled) return Fail($"{node.Kind} \"{node.Name}\" is disabled");
            op.Node = node;
            op.Target = control;
            op.Stage = 1;
        }
        if (op.Stage == 3) return op.Frames >= 3 ? Ok(new JsonObject { ["node"] = JsonSerializer.SerializeToNode(op.Node) }) : null;
        // Found again at every stage before the click: a modal may rebuild its controls between
        // frames (on hover). After the click it may close; that is fine.
        var target = Again(op);
        if (target == null) return Fail($"\"{op.Node!.Name}\" went away before it could be clicked");
        if (FanOf(target) is { } inFan) return ClickFanCard(op, inFan, ((CardNode)target).Key);
        var points = UiInput.PointsFor(target);
        switch (op.Stage)
        {
            case 1:
                op.At = UiInput.PointInWindow(target, points[op.Point], out _);
                UiInput.Move(op.At);
                op.Stage = 2;
                return null;
            case 2:
                var hovered = target.GetViewport().GuiGetHoveredControl();
                if (!UiInput.Hits(target, hovered))
                {
                    if (++op.Point < points.Length) { op.Stage = 1; return null; }
                    return Fail($"\"{op.Node!.Name}\" is covered everywhere a player would click (last by {hovered?.GetPath().ToString() ?? "nothing"})");
                }
                UiInput.Click(op.At, (string?)op.Req["button"] == "right" ? MouseButton.Right : MouseButton.Left);
                Remember(_actions, $"click {op.Node!.Kind} \"{op.Node.Name}\" ({op.Node.Path})");
                op.Stage = 3;
                op.Frames = 0;
                return null;
            default:
                return null;
        }
    }

    // A click on the open fan where there is no card (#153: it closes a pile being looked through).
    private JsonObject? ClickAway(Op op)
    {
        if (op.Stage == 3) return op.Frames >= 3 ? Ok() : null;
        if (Match?.Fan is not { Held: false } fan) return Fail("no fan is open");
        var point = fan.GetGlobalRect().Position + fan.Size * new Vector2(0.3f, 0.4f);
        if (op.Stage == 0)
        {
            op.At = UiInput.PointInWindow(fan, new Vector2(0.3f, 0.4f), out _);
            UiInput.Move(op.At);
            op.Stage = 2;
            op.Frames = 0;
            return null;
        }
        if (op.Frames < 3 || fan.IsMoving) return null;
        if (fan.IdAt(point) != null) return Fail("a fan card is where the click away would go");
        var hovered = fan.GetViewport().GuiGetHoveredControl();
        if (hovered != fan) return Fail($"the fan is covered there (by {hovered?.GetPath().ToString() ?? "nothing"})");
        UiInput.Click(op.At, MouseButton.Left);
        Remember(_actions, "click away from the fan");
        op.Stage = 3;
        op.Frames = 0;
        return null;
    }

    // The zone fan a card node belongs to, or null.
    private FanView? FanOf(Control c) => c is CardNode card && Match?.Fan is { } fan && fan.IsAncestorOf(card) && fan.Has(card.Key) ? fan : null;

    private static Vector2 FanPoint(FanView fan, Guid id, Vector2 point) =>
        UiInput.PointInWindow(fan, (point - fan.GetGlobalRect().Position) / fan.Size, out _);

    // A card of the fan, as a player clicks it (#166): move to its place on the arc (the magnifier
    // brings it up under the pointer), then click inside the card where it is now.
    private JsonObject? ClickFanCard(Op op, FanView fan, Guid id)
    {
        if (fan.PointFor(id) is not Vector2 point) return Fail($"the fan has no place for \"{op.Node!.Name}\"");
        if (op.Stage == 1)
        {
            op.At = FanPoint(fan, id, point);
            UiInput.Move(op.At);
            op.Stage = 2;
            op.Frames = 0;
            return null;
        }
        if (op.Frames < 3 || fan.IsMoving) return null;
        if (fan.IdAt(point) != id) return Fail($"\"{op.Node!.Name}\" is not under the pointer once the magnifier is on it");
        var hovered = fan.GetViewport().GuiGetHoveredControl();
        if (hovered != fan) return Fail($"the fan is covered at \"{op.Node!.Name}\" (by {hovered?.GetPath().ToString() ?? "nothing"})");
        UiInput.Click(op.At, MouseButton.Left);
        Remember(_actions, $"click fan card \"{op.Node!.Name}\"");
        op.Stage = 3;
        op.Frames = 0;
        return null;
    }

    private JsonObject? Hover(Op op)
    {
        if (op.Stage == 0)
        {
            var (node, control) = Resolve(op.Req);
            UiInput.Move(FanOf(control) is { } fan && control is CardNode card && fan.PointFor(card.Key) is { } at
                ? FanPoint(fan, card.Key, at)
                : UiInput.PointInWindow(control, new Vector2(0.5f, 0.5f), out _));
            Remember(_actions, $"hover \"{node.Name}\"");
            op.Node = node;
            op.Stage = 1;
            op.Frames = 0;
            return null;
        }
        return op.Frames >= 3 ? Ok() : null;
    }

    private static readonly Dictionary<string, Key> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Tab"] = Key.Tab, ["Enter"] = Key.Enter, ["Space"] = Key.Space, ["Escape"] = Key.Escape, ["Esc"] = Key.Escape,
        ["Up"] = Key.Up, ["Down"] = Key.Down, ["Left"] = Key.Left, ["Right"] = Key.Right, ["L"] = Key.L,
    };

    private JsonObject? KeyPress(Op op)
    {
        if (op.Stage == 0)
        {
            var name = (string?)op.Req["key"] ?? throw new ArgumentException("key is required");
            if (!Keys.TryGetValue(name, out var key)) return Fail($"unknown key '{name}' (known: {string.Join(", ", Keys.Keys)})");
            var shift = (bool?)op.Req["shift"] ?? false;
            UiInput.Key(key, shift);
            Remember(_actions, $"key {(shift ? "Shift+" : "")}{name}");
            op.Stage = 1;
            op.Frames = 0;
            return null;
        }
        return op.Frames >= 3 ? Ok(new JsonObject { ["focus"] = GetViewport().GuiGetFocusOwner()?.GetPath().ToString() }) : null;
    }

    /// <summary>Keyboard only: Tab (one key every two frames) until the selected control has focus.</summary>
    private JsonObject? Focus(Op op)
    {
        if (op.Stage == 0)
        {
            var (node, control) = Resolve(op.Req);
            if (control.FocusMode != Control.FocusModeEnum.All) return Fail($"\"{node.Name}\" cannot take keyboard focus");
            op.Node = node;
            op.Target = control;
            op.Stage = 1;
        }
        var again = Again(op);
        if (again == null) return Fail($"\"{op.Node!.Name}\" went away");
        var owner = again.GetViewport().GuiGetFocusOwner();
        if (owner == again)
        {
            Remember(_actions, $"focus \"{op.Node!.Name}\" after {op.Tabs} Tab(s)");
            return Ok(new JsonObject { ["tabs"] = op.Tabs });
        }
        if (op.Frames < 2) return null;
        op.Frames = 0;
        if (++op.Tabs > 90)
            return Fail($"\"{op.Node!.Name}\" is not reachable with Tab (focus stayed on {owner?.GetPath().ToString() ?? "nothing"})");
        UiInput.Key(Key.Tab, (bool?)op.Req["backwards"] ?? false);
        return null;
    }

    // ── Waiting ───────────────────────────────────────────────────────────
    /// <summary><c>until</c>: <c>prompt</c> (a new settled prompt after <c>after</c>, the promptSeq the
    /// test last saw), <c>idle</c> (settled), <c>stack-empty</c>, <c>screen:Name</c>, <c>ended</c>,
    /// <c>kind:Name</c> (a settled prompt of that kind), <c>your-turn</c>. On timeout the reply carries
    /// a screenshot.</summary>
    private JsonObject? Wait(Op op)
    {
        var until = (string?)op.Req["until"] ?? "idle";
        var timeout = (double?)op.Req["timeout"] ?? 20;
        var after = (int?)op.Req["after"] ?? -1;
        var vm = SessionHost.Instance.ViewModel;
        var done = until switch
        {
            "prompt" => (Settled() && _promptSeq > after) || vm?.Ended != null,
            "idle" => Settled() || vm?.Ended != null || ScreenName() == nameof(Scenes.GameOver),
            "stack-empty" => Settled() && vm!.View.Stack.Count == 0,
            "ended" => vm?.Ended != null || ScreenName() == nameof(Scenes.GameOver),
            "your-turn" => Settled() && vm!.View.IsYourTurn,
            _ when until.StartsWith("screen:", StringComparison.Ordinal) => ScreenName() == until[7..],
            _ when until.StartsWith("kind:", StringComparison.Ordinal) => Settled() && vm!.CurrentPrompt is { } p && KindOf(p) == until[5..],
            _ => throw new ArgumentException($"unknown wait '{until}'"),
        };
        if (done) return Ok(State());
        if (Elapsed(op) < timeout) return null;
        var shot = Save($"timeout-{until.Replace(':', '-')}");
        var e = Fail($"timed out after {timeout} s waiting for {until}");
        e["screenshot"] = shot;
        e["state"] = State();
        return e;
    }

    // ── Capture and audit ─────────────────────────────────────────────────
    private string? Save(string name)
    {
        var dir = SessionHost.Instance.Args.Get("scenario-out") ?? ProjectSettings.GlobalizePath("user://ui-scenarios");
        System.IO.Directory.CreateDirectory(dir);
        var path = System.IO.Path.Combine(dir, $"{name}.png");
        return GetViewport().GetTexture().GetImage().SavePng(path) == Error.Ok ? path : null;
    }

    private JsonObject? Capture(Op op)
    {
        // Two frames so the last input's redraw is in the image.
        if (op.Frames < 2) return null;
        var path = Save((string?)op.Req["name"] ?? "capture");
        return path == null ? Fail("could not save the screenshot") : Ok(new JsonObject { ["path"] = path });
    }

    private JsonObject? Audit(Op op)
    {
        if (op.Frames < 2) return null;
        var findings = LayoutAudit.Run(GetTree(), (string?)op.Req["name"] ?? "scenario");
        return Ok(new JsonObject { ["findings"] = JsonSerializer.SerializeToNode(findings) });
    }
}
#endif
