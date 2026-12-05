# CLAUDE.md

Guidance for Claude Code working in **majik.client**, the desktop client for the Majik
MTG rules engine.

Design: `../docs/superpowers/specs/2026-11-27-godot-desktop-client-design.md` (umbrella repo).
Plan: `../docs/superpowers/plans/2026-11-27-godot-desktop-client-m1.md`.

## Build and test

The engine is referenced from the sibling checkout `../majik.core`. Those projects do not see
this repo's `nuget.config`, so always pass the nuget.org source:

```powershell
dotnet restore Majik.Client.sln --source https://api.nuget.org/v3/index.json
dotnet build   Majik.Client.sln --no-restore
dotnet test    Majik.Client.sln --no-build
dotnet test    Majik.Client.sln --no-build --filter "Category!=FullGame"   # skip the full-game suite
```

Never change user- or machine-level NuGet config. Never edit `../majik.core` from a client
task; engine changes are separate PRs on that repo.

## Layers

```
Godot project (game/)                     renders view state, raises intents; main thread only
Majik.Client.Ui                           Godot-free UI logic: layouts, selections, auto-pass (tested)
Majik.Client.Presentation                 view state, prompt models, intents, image cache (no Godot)
Majik.Client.Session                      IGameSession; LocalGameSession wraps GameFacade
Majik.Core.Api / Majik.Core / Majik.Bot   from ../majik.core
```

- `IGameSession` is the only thing the rest of the client knows about a game. Its names and
  signatures are fixed by the plan's "Shared interfaces" block; do not rename them.
- `GameHost` owns one engine game (facade, engine task, fault routing, disposal) and is
  seat-agnostic: each seat (`Seat.Alice` / `Seat.Bob`) is `SeatController.Human` (default
  `RemoteAgent`, driven through `host.SessionFor(seat)`) or `SeatController.Bot`
  (`BotPlayerAgent`, `BotPolicy.Heuristic` by default; never make MCTS the default). Nothing may
  assume one human seat or that the viewer is Alice.
- `LocalGameSession` is a thin wrapper: human = Alice, bot = Bob. Disposing it disposes the host.
- The engine runs inside `Task.Run`; engine callbacks (prompts, events) only enqueue onto each
  seat session's `ConcurrentQueue<SessionMessage>`, which the UI thread drains with `TryDequeue`.
- A refused answer comes back as `SubmitResult.Rejected(reason)` and the same prompt stays
  pending (the engine raises no new prompt); `SubmitAsync` never throws for a rejection.
- `GetState()` off the engine thread returns the engine's published snapshot (exact at a prompt).
- `ConcedeAsync` calls `GameFacade.ConcedeAsync`: `Lost` for the conceder, `Won` for the other seat.
- Event-handler faults (`GameFacade.OnEventHandlerError`, process-wide static) are routed per
  game through `EngineFaultRouter` to that game's `EndedMessage(Faulted)`.

## Presentation

- `Prompts/PromptClassifier.Classify(PromptDto)` → one `PromptModel` record per prompt kind;
  a prompt it cannot read (or a required view missing) becomes `UnknownPrompt`.
- `Match/MatchViewBuilder.Build(state, viewerId, prompt)` → immutable `MatchView` (stack top
  first; highlights only from ids the viewer's prompt carries).
- `Match/MatchViewModel` is owned by the thread that constructs it. Call `Pump()` every frame;
  it drains the session, re-snapshots once and raises `Changed` once. `Submit` never throws:
  a refusal sets `LastRejection` and keeps `CurrentPrompt`.
- `MatchView.PriorityPlayerId` means exactly "the engine is waiting for this player's
  priority decision now": the viewer while a priority prompt is pending for them, else
  `GameStateDto.PriorityPlayerId` (null during state-based actions, triggers going on the
  stack, resolution, or any non-priority prompt). A prompt for the viewer is authoritative:
  never hide or disable it because of this field, and never infer the holder from the turn.
- `Match/EngineActivity`: the waiting line ("Bot is deciding...", "Bot is casting X",
  "Resolving X", else "Working...") from the holder, the stack and the latest events
  (`MatchViewModel.Activity`).
- `StackItemView.IsBeingCast`: a spell still being cast (CR 601.2a) is the top stack entry from
  the moment it leaves the hand, with the id it keeps once cast and its targets filling in; it
  disappears if the cast is cancelled. Abilities being activated are not shown.
- `Match/GameLog` formats every log line from event payloads (one per view model, tested in
  `GameLogTests`): "You" with second-person verbs, the opponent by short name ("Bot", from
  `PlayerView.ShortName`; the full "Bot — Burn" only on the plate); a tap folded into its
  mana ability / attack / activation and targets folded into the cast line become minor;
  consecutive mana abilities of one payment are one line ("You tap Steam Vents and Mountain
  for {U}{R}"); the payment right before a cast goes on the cast line ("Bot casts Goblin Guide
  for {R}"); a permanent spell's resolve and enter are one line; a counter names its source or
  says the targets are gone; masked or unknown names read "a card" / "a permanent", never an
  id. "Enters the battlefield tapped" comes from `CardMoved.tapped`; damage names its source
  (`sourceName`); a creature going battlefield → graveyard "dies"; a cancelled cast (hand →
  stack → hand with no `SpellCast`) prints nothing (its lines go minor). An ability's "resolves"
  line goes minor when its effect lines (since the last `AllPlayersPassed`) show; a sacrifice and
  its battlefield → graveyard move are one line; a fetch land's activation, life payment and
  sacrifice are "Bot cracks Arid Mesa for Steam Vents (pays 1 life)" (the found land only when
  its search shows it, never past an intervening line). A trigger line's
  `LogEntry.Link` is its ability id, so the log can point at the stack entry. `Match/LogSections` gives the reader's log: chronological, minor lines out, each turn's
  header ("Turn 3 · Your turn") above its lines.
- Several modes (CR 700.2) arrive as a `ChoicePrompt` with `Modes` (`IsModes`); its text is
  the printed pick words (`ChoicePrompt.ModeWords`: "Choose two", "Choose one or both").
  A mode with `IsChoosable` false is shown disabled with its `UnavailableReason`
  (`ChoicePrompt.Unavailable`); `SimplePromptAnswerer` never picks one.
- Keywords (engine #3785): `CardView.Keywords` from the snapshot; `CardFace.GainedKeywords` are
  the ones the printed text does not mention ("Ward 2" matches "Ward {2}"). The preview's note
  under the card is `CardFace.StateNote`: the current P/T when an effect changed it, then
  "Has Flying, ..." for gained keywords.
- `PayManaPrompt` reads `PromptDto.ManaPayment` when present: `Heading` ("Pay {1}{R} for
  Lightning Bolt"), `Remaining` (only as the engine reports it; the client never subtracts),
  `CanAutoPay` and `PaysFor` (stack entry, else source card, to light). Null → the old wording.
  Every mana prompt lights your untapped permanents with a mana ability (`ProducedManaColors`;
  the prompt lists no sources) as Selectable, so they are clickable and in the Tab ring. With
  `CanAutoPay` false (a Treasure-only cost, an attack tax, escalate) there is never a one-click
  or automatic pay, even with the AutoPayMana setting. The hint says why in the engine's terms only
  (`ManaPick.NoAutoPayHint`; the prompt carries no reason, so "Paying this needs a source you would
  lose or restricted mana: choose the sources", naming no source): pick sources, then "Pay with N chosen",
  or Cancel / Esc (gallery 43d). While picking, Enter or Space on a focused lit source picks it
  (Space elsewhere pays), and the info line lists what each chosen source can make against the
  engine's cost (`Ui.Interaction.ManaPick`: "Chosen 2: Forest {G}, Treasure {W}/{U}/{B}/{R}/{G} ·
  cost {1}{G}"; no client judgement of what pays; gallery 43e).
- Phyrexian mana (CR 107.4f, engine #4042): auto-pay never spends life. A mana prompt with
  `ManaPayment.PhyrexianPips` always stops (even with AutoPayMana) and shows one toggle per pip
  (`Ui.Interaction.PhyrexianChoice`: "Black: 2 life" / "Black: mana", starting on life when the
  engine says it cannot pay automatically) and "Paying 4 life (you have 17)"; Pay sends the life
  pips by index with auto-pay (or the chosen sources) for the rest (`Intents.AutoPayMana(lifePips)`),
  disabled when the life total is short (CR 119.4). The scripted player pays a cost of Phyrexian
  pips only with life while that leaves life to spare, else takes the cast back. Gallery 43f.
- The X chooser's words come from the spell being cast (`Ui.Interaction.XCopy`): a "pay X life"
  spell (Toxic Deluge, CR 119.4) reads "X is the life you pay for Toxic Deluge" and "You have N
  life."; otherwise the engine's mana bound (gallery 39b).
- A split half, fused card or adventure on the stack is named for its face (engine #3813):
  `CardFace.ForStackItem` draws that face (`ICardInfoService.GetFace`: the face's part of the
  joined cost and type line) when the whole-card lookup misses.
- Bot seats are built in one place, `GameHost.CreateBot`: the engine's `BotSeat.Create(player,
  deck, seed, strategy)` (#45), the same bot the engine's full-game gate plays; who plays first
  when no one chose is `BotSeat.FirstPlayerSlot(seed)`.
- Face-down permanents (CR 708): `CardView.IsFaceDown`, and `FaceDownCard` for the controller
  only; never show a name the DTO does not give.
- `MatchViewModel.SafetyNetMessage`: the engine's loop safety net ended the game (a draw,
  reported as an engine fault on GameOver).
- `Match/Intents` builds every `GameCommand`; Godot scripts never construct commands.
- `Cards/CardInfoService` reads printed card text from the embedded pool.
- `Cards/ScryfallImageCache` (`ICardImageCache`) fetches card images. Scryfall's rules, which
  it enforces: a generic `User-Agent` (`MajikClient/0.1`) and an `Accept` header on every
  request; at most 10 requests a second (at least 100 ms apart); honour 429 / Retry-After;
  cache forever and never re-download. Only the card name is sent. `RequestCount` and
  `Cached(names)` report what a run fetched and what is on disk. Tests use a fake
  `HttpMessageHandler`; automated tests never touch the network.

## Godot project (game/)

- `autoload/SessionHost` owns the session and the `MatchViewModel` (created on the main
  thread) and calls `Pump()` every frame. Starting a game prefetches both decks' images
  (online only); Loading shows "Fetching card images: n of N" and the match starts when they
  are in or after `SessionHost.ImageWait` (12 s), late images popping in. Screens: `scenes/` MainMenu, DeckSelect, Loading,
  Match, GameOver.
- Theme: every colour and size is in `theme/Tokens.cs`; `theme/NightglassTheme.cs` builds the
  one `Theme` (type variations in `NightglassTheme.V`). No per-node colour overrides outside
  the card scene, plates and arrows. Fonts (Inter, Marcellus, Marcellus SC; OFL 1.1) are bundled in `game/assets/fonts/`.
  Numerals that stand alone (life totals, P/T plaques and counts, damage numbers, game-over
  counts, the number picker) are Inter SemiBold lining tabular figures (`V.Numeral`,
  `V.NumeralBig`, #31): Marcellus's zero reads as a capital O. The game-end banner's line is one
  line up to `Tokens.EndBannerMax`, else two balanced lines (`Ui.Layout.BannerLines`).
  Painted surfaces (card frames, art windows, card backs, glows) come from `theme/Paints.cs`,
  rasterised by `Ui/Paint/Painter` (CSS-style gradients, inset rings, Gaussian shadows) and
  cached; 9-slice textures are painted at 1x.
- Window size and scale (#39, owner-approved rule; `Ui.Layout.UiScale`, `BoardSizes`,
  `WindowPlacement`, applied by `SessionHost.ApplyScale`): the design size is 1920x1080 logical.
  - **Factor.** `min(w/1920, h/1080)`, snapped down to 1, 4/3, 3/2 or 2 at or above the design size, so
    2560x1440 is 1920x1080 at exactly 4/3. Below the design size the factor is 1, except under 800 px
    tall, where it is h/800 and never below `Tokens.MinUiScale` 0.9.
  - **How it is applied.** The base size is the window (`ContentScaleSize`), so the stretch is 1 and
    `ContentScaleFactor` is the factor.
  - **Play area.** At most 16:9, centred (`Match.CentrePlayArea`); on an ultrawide the table runs on to
    the edges.
  - **Sizes.** Card and column sizes (`Tokens.CardBattlefield`, `FrontRowMax`, `CardHand`, `HandRoom`,
    `CardPreview`, `CardModal*`, `CardMulligan`, `RightColumn`, `LogWideByDefault`) are properties set
    from `BoardSizes.For(logical canvas)`. They are designed at 1920x1080 and never below today's
    values (`BoardSizes.Minimum`, what 1440x900 and 1280x720 get), growing smoothly in between. The
    log starts wide from a 1800 px play width.
  - **What stays absolute.** Type sizes, hit areas and paddings.
  - **Faces.** `CardNode.Canonical` (the size faces are built at) stays 156x218. `CardNode.BakeScale` is
    `UiScale.BakeScale(factor)` (2, 3 at 4/3 and 3/2, 4 at 2), and every face re-bakes when it changes.
  - **Person's run.** It opens at the remembered size and mode (`ClientSettings.WindowMode` /
    `WindowSize`), else 1920x1080 when the display's usable area fits it, else the largest supported
    size that fits. F11 and Alt+Enter toggle full screen. Debug runs (gallery, autoplay, scenario,
    `--resolution`) never touch the saved window.
- Buttons (#28): one component, `theme/ButtonBox` (a StyleBox), for every button variant
  (primary gold / combat ember / block green, secondary glass, destructive, off, phase stop and
  the current stop, chip, small chip, icon, zone, row, tile, the life sphere). Each variant is a
  `Ui.Paint.ButtonLook` in `Tokens.Buttons`; `Ui.Paint.ButtonSkin` paints it per state (rest,
  hover, pressed, disabled, on) at the button's exact device size (never 9-slice: a slice painted
  at one height squashed the pill's ends at another). Fill, lip and ring come from one outline
  (rect + radius, pill = half the height, the same for every layer); the ring is inset, so its
  outer edge is the button's edge; the lip is a band inside the outline (never a shadow below
  it); the glow is never offset; ring widths are whole device pixels. Pressed: the lip collapses
  to 1 px and the face drops 1 px. Disabled: flat, hatched, paler ring, no lip or glow. Focus: a
  ring of the same shape, 2 px outside. Godot's "pressed" box is On for toggles (stops, chips,
  tiles) and Pressed otherwise. `NightglassTheme.Skin` sets content margins so the hit area is at
  least 44 px and the label's caps sit on the face's centre (`LabelMargins`, cap heights in
  Tokens). Audit rules (pure, tested): `outline-flush` (`Ui.Paint.OutlineCheck`: body and ring
  masks' outer boundaries within 0.5 device px on every side and corner, at the button's real
  size, scale and sub-pixel position), `button-text-clear`, `label-centred`, `button-hit`. Gallery
  85-buttons / 85b-buttons-small show every variant in every state; `--button-sheets=dir` writes
  400% crops of each variant's ends.
- Colour meaning is fixed: gold = playable (including a creature that can attack or block),
  cyan = selectable / target, ember = declared attacker or on the stack, green = assigned
  blocker, dimmed = not actionable (`Ui.Board.CombatGlow` pins the combat cases). A tapped
  permanent is rotated and only slightly dimmed (`CardLook.Slight`, `Tokens.TappedBrightness`);
  the full dim is for cards a prompt does not offer. A declared attacker steps
  `Tokens.AttackStep` toward the combat line (`Ui.Layout.AttackStep`).
- `theme/RichRow`: a focusable Button row whose text holds mana pips, with an optional reason
  line; used by mode, choice and cast-sheet lists (Enter / Space and disabled behave like any
  Button).
- `match/BoardView` keeps one `CardNode` per instance id; positions come from region
  controls plus `Majik.Client.Ui.Layout`. `match/prompts/` has one controller per prompt
  family (`PromptController.For`), each turning clicks into an `Intents` call.
- Priority words (`Ui.Interaction.PriorityCopy`) are literal: "Bot's X will resolve if you
  pass" with "Pass"; "Resolve" only when the top object is yours; "Pass" on an empty stack
  (the prompt does not say what passing leads to). A modal prompt leaves the status area at
  "Answer the question"; the question is only in the modal.
- Client pass preference: `AutoPass` passes a priority window whose only actions are mana
  abilities unless Full control or a phase stop (bot's turn) says otherwise. It decides no
  legality. Priority comes back to the caster after a cast (CR 117.3c, engine 66cabd6f): the
  same rule applies, so with nothing else to cast or activate the client passes for you (a cast
  never needs a second click); with something castable it stops on "Resolve"; Full control
  always stops.
- Cast options (CR 601.2b, `LegalActionsDto.CastOptions`, `PriorityPrompt.OptionsFor` /
  `CastableFrom`): `Ui.Interaction.CastChoice` reads them; one way casts at once with its id
  (`Intents.Cast(id, optionId)`), several ways open a "How do you cast it?" sheet with the
  engine's labels in its order (`CastChoice.RowText` adds the cost when the label has none, and the
  true total, engine #3833, beside a label naming a different printed cost: "... {R}  (total {1}{R})";
  rows tagged `cast:<option id>`; Cancel / Esc closes it). Cards castable from your graveyard or
  exile light that pile (`V.ZoneLit`, gold, with a count disc); the pile joins the Tab ring and
  its viewer lights those cards (tagged with their id) and casts on click / Enter. A two-faced card's
  back face is one more option (kind `BackFace`, id `back-face`, "Play Soporific Springs (land)",
  engine #3643; gallery 42i). A spell cast
  from a pile starts its stack node at the pile (`BoardView`, from the last laid-out view); a
  cancelled one flies back there and a flashback spell leaving the stack flies to exile, both by
  `Destination`. Gallery 42e-42h.
- Card actions (engine #3716, `Ui.Interaction.CardActions`): clicking a card in your hand or a pile lists
  what the priority prompt offers for it, in this order: play it as a land (`land`), each cast option
  (`cast:<id>`), each listed non-mana ability (`ability:<id>|`; cycling, channel, graveyard abilities). One
  row acts at once; several open the sheet ("How do you cast it?" when every row is a cast, else "What do
  you do with it?"). Only listed abilities count (engine #3740: `ExpectedKinds` may name
  `ActivateAbilityCommand` with nothing listed). The pile viewer says "use" instead of "cast" when its
  cards have abilities. Ability rows are labelled by `AbilityText` from the printed text for the card's
  zone (the snapshot names activated abilities by type, bg9m9r/majik#3764); a readable description wins.
  Unknown cast option kinds (split halves, fuse, adventure, engine #3732) show the engine's label.
  Gallery 58, 58b, 42j.
- Ability menu (#114, owner decision 2026-12-04; `Ui.Interaction.AbilityMenu`, `Ui.Layout.MenuPlacement`,
  `match/AbilityMenuPanel`, `theme/AbilityRowButton`): clicking one of your permanents at priority lists one
  row per action: the mana colours offered (as before), then every activated and loyalty ability in printed
  order, then the abilities lent by other cards (Agatha's Soul Cauldron, engine #4350) with "from <card>".
  Each row has its cost in a fixed column (pips, a loyalty shield, short words: "Remove a +1/+1 counter"),
  the ability's whole text, and its number key. Abilities the engine does not offer are greyed and can't be
  picked, with the engine's reason (`PriorityPrompt.Unavailable`, engine `LegalActionsDto.UnavailableAbilities`,
  bg9m9r/majik#4362; "Can't activate now" when it gives none; an older engine with no list shows only
  offered rows). Identical rows get "(copy N)". One offered row and nothing greyed, or a single mana row,
  acts on the click (`AbilityMenu.ActsAtOnce`); greyed rows alone still open the menu. The menu sits on the
  modal layer beside the card as drawn (right side first, else left, moved up and clamped on screen),
  never at the mouse; number keys 1-9, Enter / Space, a click; Esc or a click outside closes it. Tab goes
  round the enabled rows. Rows keep the tags `ability:<id>|<colour>` (greyed: `ability-off:<id>`). Gallery
  58c (lent), 58d (Grist, −5 greyed), 58e (near the edge). Guard: `AbilityMenuInAGameTests` (FullGame).
- Combat options (engine #3702, `Session.Prompts.CombatChecks`, `Ui.Interaction.AttackPlan` /
  `BlockPlan`, words in `CombatCopy`): attacks and blocks come only from `AttackOptions` / `BlockOptions`.
  An attacker that may attack a planeswalker (`DefenderIds`, CR 508.1b) is armed when sent in: click the
  planeswalker (cyan) or the plate; it attacks the player by default. Must-attack creatures are tagged
  "Must attack", attackers by their block rule ("2+ blockers", "Must be blocked"). The primary stays
  disabled, with the reason first in the info lines, until the declaration obeys every restriction and
  `RequirementsToObey` (CR 508.1d, 509.1c). The scripted player declares the nearest legal attack and block
  (`CombatChecks.LegalAttack` / `LegalBlock`). An older engine without the fields checks nothing.
  Gallery 56, 56b, 57, 57b.
- Picks in a pile (#92, class): `Ui.Interaction.PickHomes` is the one place that says where each
  legal candidate of a prompt is clicked: the board (battlefield, your hand, a revealed opponent hand
  card, the stack, a player), a pile (either player's graveyard or exile) or the prompt's modal. A
  targets prompt with a candidate in a pile lights that pile cyan (`V.ZoneTarget`, with the count) on
  either plate (`PromptController.Pile`); its viewer (`ZoneViewer`, choose mode) lights the candidates
  cyan, shows picks made as "Target", and a click toggles the pick exactly as a board click does
  (`PromptController.PilePicked`), then closes; the hint names the lit pile (`PickHomes.TargetHint`)
  and the arrow ends at the pile. Priority keeps the gold pile through the same code. Guards:
  `PickHomesTests` (Ui) and `GraveyardTargetHomeTests` (Session, FullGame: Agatha's Soul Cauldron with
  its target in the bot's graveyard); `PickHomes.Unhomed` must stay empty. The layout audit's
  `answerable` counts a lit pile; the via-UI driver opens the pile before clicking a target in it.
  The engine offers no cancel at an ability's targets yet (bg9m9r/majik#4343): only Clear. Gallery 42l, 42m.
- Target counts (#116, engine #4356 `PromptDto.TargetsView`): `TargetsPrompt.MinTargets` / `MaxTargets` /
  `Step`; `TargetPick` confirms at any count from the minimum to the maximum (capped at the candidates
  offered; 1..any without a view), and a pick beyond the maximum drops the oldest (one target: a new
  pick replaces it). With nothing chosen and a minimum of 0 the primary reads "No target" (one "up to
  one" target) or "Choose none" (CR 115.1b; #115's wording, never Cancel). The heading states the
  requirement from the label ("Choose up to one target creature"; a label naming its source keeps it
  first: "Yawgmoth, Thran Physician: choose up to one target creature"), else the view's count words, and
  "Target 1 of 2 · " with several requirements. `PromptReach` counts "No target" as an action. The
  scripted player answers every other "up to" prompt with no target (the first when the seed is even;
  `SimplePromptAnswerer(seed:)`, autoplay passes `--seed`), else the minimum (at least one); the
  via-UI driver counts it as `Targets(no target)` and prints `[via-ui] no target: ...`. Guard:
  `UpToTargetTests` (FullGame: Yawgmoth's ability with no target draws). Gallery 42n, 42o.
- Picking cards in your own hand (`HandPickController`, `HandPick.Applies`: a PickN/PickOne choice whose
  options are all cards in your hand, e.g. the cleanup discard, CR 514.1, engine #3714) happens on the
  board, not in a modal: picked cards glow brighter and rise, the primary reads "Discard N". Gallery 59.
- While a creature of yours shows a tag, your half row steps down `Tokens.CompactTagClear` and land piles
  get `PileTagClear` more room, so the tag never covers a tile's name or a pile count (#41, gallery 55h).
- Stack nodes are keyed by stack id (each trigger firing has its own). A spell being cast is
  one continuous node: `BoardView.Continue` re-keys the hand card's node to the new stack entry
  (and back on a cancelled cast), paired by `StackObjectDto.SourceCardId` (`Ui.Board.CastContinuity`),
  never by name. Hovering an ability on the stack rings its source permanent. An ability is
  drawn over its source card, dimmed (`CardFace.Source`), with its description as the title and
  `RulesText` under it; the preview shows the ability's full text. A trigger's log line and
  its trigger pulse reach the stack entry by `AbilityId`. A spell countered because its targets
  are gone shows "Fizzled" over the stack column. A card leaving the stack flies to the zone its
  `CardMoved` names (exile for flashback).
- The opponent's hand is a row of card backs over the top edge (`HiddenHandLayout`, at most
  seven; land-card size, 58 px showing, the count beside them), drawn under the board. A card the
  engine sends in full in that hand (`Presentation.Match.HandReveal`, `CardView.IsRevealed`, CR
  701.20) is revealed: a face-up board node (`BoardZone.OppHand`) in its own position, named on a
  bottom tab, hoverable and in the Tab ring, for exactly as long as the state sends it (never
  remembered from events; every revealed card is drawn, backs fill the rest up to seven). Your own
  card the opponent can see now gets a "Revealed" tag (`CardSnapshotDto.IsRevealed`, engine #3660). A
  reveal event the viewer may not see (`hidden: true`, empty card id) is logged as "reveals a card",
  never named. Gallery 36b-36d.
- Battlefield ranks (#34, `Presentation.Match.BattlefieldRank`, current types only): creatures
  in the front rank (`PlayerView.Creatures`), lands that are not creatures in the back rank,
  planeswalkers and battles (they can be attacked) full-size in their own spot at the front rank's
  left end by the life plates (`PlayerView.Attackables`, `Tokens.AttackableGap`; loyalty on the
  plaque from the state's "Loyalty" counter, `CardFace.CurrentLoyalty`, drawn as a shield,
  `V.LoyaltyPanel`; a creature planeswalker, engine #3645, sits in the creature rank while its types
  include Creature with its P/T plaque and the loyalty shield just left of it, `CardFace.LoyaltyBesidePlaque`,
  #35, gallery 55e/55f; loyalty is never a generic counter badge), and everything else
  (artifacts, enchantments, Clue and other noncreature tokens) in a half row of compact tiles between them (`PlayerView.Others`; `CardNode.CompactTile`: name bar
  and art window, `Tokens.CompactFrameHeight`; an image shows its top, `Tokens.CompactImageCrop`).
  The half row takes height only while it has tiles. `Ui.Layout.BoardRows.Split` divides the battlefield
  height: every row first gets its minimum (`Tokens.FrontRowMin`, `CompactRowMin`, `LandRowMin`, or
  `LandRowMinShared` beside a half row), then the spare goes to the creature rows up to `FrontRowMax`,
  then the half rows up to `CompactRowMax`, then the lands (the shorter side catching up first, so the
  combat line stays centred). Identical permanents pile with a count (`LandGroups`, keyed by name,
  highlight and tapped: tapped and untapped piles are separate). A crowded opponent land row may tighten
  the hidden hand (`HiddenHandLayout` `tight`, `TightStep`) when that shows more of each land. Quiet
  markers show where the planeswalker spot (dashed outline) and the half row (a faint rail) are
  (`BoardView.Markers`, `Tokens.SpotMarker`, `Rail*`). Audit rule `badge-apart` (hard, #38): a board
  card's badge never covers another card's badge or upright name bar (same card or pile allowed). A tapped tile stays upright, slightly dimmed (`CardLook.Slight`), with the tap
  mark (`match/TapMark`: a disc with the tap arrow, `Tokens.TapMarkSize` screen px, bottom-right of the art window, the pile count bottom-left;
  owner decision on #34), which is what tells it from a tile a prompt does not offer (full dim, no mark). Gallery 55-55d. The log
  panel is oldest-first and follows new lines unless scrolled up ("New entries" jumps back).
  A tapped painted frame draws its name upright on a pill. With no image a card is the
  painted frame of `Board/FrameTint` (colours from the engine's printed Colors / ColorIdentity). The right side follows board E: the action cluster's width
  (`Tokens.RightColumn`, 416) split into the stack column and a narrow log column
  (`Tokens.LogCompact`, 122; its header button widens it to `Tokens.LogWide`, 252). L hides or
  shows the log. `HandFanLayout.MinRestVisible`: every hand card
  at rest keeps its top 62% above the window edge. Mana costs are pips from `Tokens.Mana*`
  (`theme/ManaPips`; round pips in the log via `PipTextures`, `Tokens.LogPip` = cap height plus a
  little, inline, so a line never breaks around a pip). A card's name bar never shows "…": one
  line shrinking a little, else two lines shrinking until they hold it (`TextFit.FitLines`; the
  tapped card's upright name too); the audit's `no-cut-card-name` rule is hard. The log type stays at the
  13 px floor (`FontBodyMin`); smaller breaks the legibility audit at 1280x720. A covered hand card with an image never gets a name tab
  (its strip shows the printed name, or only the cost chip); a painted frame gets one only when
  the whole name fits, never a cut name (`Ui.Board.HandTab`, `TextFit`).
- Hover preview (#77, owner decision 2026-12-03): `match/PreviewPanel` floats beside the hovered
  card, over the board and arrows and under modals, about `Tokens.PreviewFloatScale` (1.7) times
  the old docked preview (`Tokens.PreviewDocked`, 200), shrinking only to fit, and hides when the
  hover ends. `Ui.Layout.PreviewPlacement` (pure, tested) puts it right of the card when there is
  room, else left, centred on it vertically, inside the window, never over the hovered card, the
  action cluster, the log column or the stack's words; the note (face-down, on the stack, what
  changed) goes under it. The left column keeps the hint "Hover any card to enlarge it". Audit rule
  `preview-clear` (hard); arrows and board text under the floating preview are not findings.
- `Majik.Client.Ui.Layout`: `StackLayout` (anchored) centres the top object on the combat line
  at the right of the stack column, older objects fanning upward, all inside the column; the
  "On the stack" caption sits over the highest entry and the info line under the top card, or
  under the caption when it would run into the action cluster (it never pushes the card off
  the line). An arrow to a player stops at the top of their life sphere.
  Hand cards are `Tokens.CardHand` (156x218, also the canonical card size); the hovered or
  focused one is raised, upright and `HandFanLayout.HoverScale` larger. A hand card shows a cost
  chip only when its own cost corner is under the next card (`HandTab.CostCovered`). Button
  labels are the action; the key is a keycap at the LEFT edge, vertically centred on the face, full-strength ink on a visible fill and border (#147, `Ui.Interaction.KeycapStyle`; `Tokens.FontKeycap` 16, small 14; `Ui.Interaction.KeyHint`
  splits "Pass  ·  Space"); the label never runs into it (#23, `KeycapFit`: centred on the button when it clears the keycap, else centred in the space right of it, else shrunk to
  `Tokens.FontPrimaryMin`, else the keycap is not drawn; audit rule `keycap-clear`). Combat draws no line across the board in either direction: an
  ember marker at the defending plate and "Taking (up to) N" on it; with nothing able to block,
  the hint says what happens ("Goblin Guide deals 2 to you"). Land rows take the spare height
  (lands up to creature size, centred, `Tokens.LandRowGap` clear of the creature rows' tags);
  with no creatures a land row also takes the empty creature row; the opponent's land row stops
  before their hidden hand or runs below it, whichever shows more of each card (`BoardView.OppLandsLimit`). A preview
  of a real image shows the image alone (no P/T plaque; "Now 3/2 (printed 2/2)" under it when
  they differ). A painted modal tile or preview puts P/T at the end of its type line; a modal
  tile with a real image has the plaque inside its corner over the printed box (#26; audit rule
  `badge-clear`: never over its rules text, never under another modal card), and a type line shrinks to fit (`Tokens.TypeShrinkFloor`), never cut. The opening hand is a full sheet
  (`ModalShell.Sheet`, `Tokens.CardMulligan`). The preview's painted frame grows downward
  (`CardNode.FrameHeight`) to show the whole rules text before its type shrinks; never cut. `HandFanLayout.MinVisibleStrip` keeps each covered hand card's left edge
  in view (up to 10 cards), where `CardNode.SetStrip` shows a cost-then-name tab.
- Card faces are baked (#24): a Control drawn under a rotation rasterises its text and 1 px lines
  at an angle (glyphs snap and wobble, hairlines stair-step; MSAA does not help, and has no effect
  under Compatibility anyway). So `CardNode` renders its face (image or painted frame with its
  text, the hairline, the hand tab, an ability's panel) upright into a per-card `SubViewport` at
  `CardNode.BakeScale` (2x) with a transparent margin, copies it to an `ImageTexture` with
  mipmaps, and shows that one quad; the card's rotation and scale only turn the quad. A draw,
  visibility or rect change inside the face re-bakes next frame; dim and casting tint are on the
  quad (no re-bake). Live overlays stay nodes and stay upright or axis-aligned (glow, rings,
  shadow, counter-rotated badges and upright name). The preview draws live (upright, growing
  frame) in MSDF copies of the theme fonts (`NightglassTheme.PreviewTheme`, `PreviewPipFont`, #77),
  so its text is sharp at any scale; board cards keep the mipmapped fonts. Measured: about 0.7 ms per bake; a face costs about 1.3 MB (texture with mipmaps plus the
  kept render target; resizing the viewport to free it redraws and re-bakes every frame); peak 20
  faces (26 MB) in Prowess v Burn, 71 (94 MB) in Eldrazi v Affinity; frame time unchanged
  (0.67-0.84 ms in the gallery). A viewport does not pass its window's theme on: the face sets
  `Theme` itself. Shaders on canvas items read `COLOR` (already texture x modulate), never
  `texture(TEXTURE, UV)` times `COLOR` (that squares the image). Layout audit rule
  `no-rotated-text` (hard): no live text or 1 px bordered panel under a transform that is not a
  multiple of 90 degrees (a card mid-move is exempt). Polygons (`DrawColoredPolygon`) get a soft
  1 px antialiased outline. Snap defaults kept (`gui/common/snap_controls_to_pixels` true for
  upright UI text; `rendering/2d/snap/*` false). Debug: `--no-bake` draws faces live (the before
  picture), `--msaa=0|2|4|8`, `--gallery --frame-time=S` prints frame time and bake stats per scene,
  and a game prints `[faces]` stats on exit. Screenshots read the viewport texture, the same image
  the window shows. `tools/visual-check.ps1` clears only what its tier writes (crops in
  `artifacts/visual-check/aa/` and other folders stay).
- Table (#27; the owner picked b2, 2026-11-29): the match screen's whole background is the arena
  (`match/ArenaSurface`, look `Tokens.Arena`); there is no other table and no `--table` switch.
  Each half is lit in its deck's colours (`Ui.Board.DeckIdentity` from the deck list's colour
  identity, lands left out, a colour counts at 15% of coloured spells; a scripted board uses the
  plate's deck name, else the visible cards; mono / pair gradient / gold / steel) edge to edge,
  pooling toward each plate and your hand; a front line blending both runs the full width, with
  back rank (lands) and front rank (creatures) bands and dashed ghost slots while a rank is empty;
  the active half a little brighter, the line flaring while attackers are declared and the
  defending half's window edges flashing on combat damage to a player. Reduce motion freezes the
  energy and drops the flash. Soft glass sits behind each text block only (plates, preview hint,
  stack text, log, action cluster: `Match.GlassBlocks`, at most `ArenaSurface.GlassMax`),
  fading out over `Tokens.ArenaScrimEdge` (colour `ArenaScrim`, strength the look's `Scrim`). The
  layout audit reads contrast over the arena from the rendered frame (the median of a ring just
  outside each text rect) instead of a table gradient; other screens keep `TableBackground`.
- Deck select (#19, `scenes/DeckSelect`): `DeckTile`s (three key cards fanned, as images when
  cached / online and painted frames otherwise, never bundled art; colour pips; archetype; a line
  on how it plays; card count; `CurveStrip`), search plus chips All / Aggro / Midrange / Control /
  Combo (`Ui.Decks.DeckFilter`: chip and search combine; search also matches the description and
  key cards). Counts, pips and curve come from the deck list (`Ui.Decks.DeckSummary`: pips are the
  plain coloured symbols of the spells' costs, a hybrid or Phyrexian symbol only when nothing
  else names a colour; curve buckets 0-5 and 6+). Archetype, description and key cards are the
  hand-written table `Presentation.Decks.DeckProfiles` (one per built-in deck, every key card in
  its list: `DeckProfilesTests`). The bot's deck: the same tiles in a modal, plus "Random opponent"
  (picked from the seed at Start). Who goes first: Coin flip / Me / Bot → `LocalGameOptions.FirstSeat`
  (`GameHost.StartingSlot`; null = the seed's flip, CR 103.1). Tab ring: search, chips, visible
  tiles, panel buttons, Start; Space starts (not while typing), Esc closes a modal or goes back.
  Gallery 81-84; any `ModalShell` counts as a modal for the layout audit.
- Game over (#20, `scenes/GameOver`): the result word (warm / cool blue / grey, a soft halo
  behind it), the final blow (the source card of the last damage event to the loser, ringed in the
  result's colour, "Monastery Swiftspear attacked for 4." / "Lightning Bolt dealt 3 damage."),
  six counts (turns, damage to the bot, damage to you, spells you cast, cards you drew after the
  opening hand, biggest hit), Play again (same decks) / Change decks / Review the game log / Main
  menu (Save the log only for a fault or the safety net). Everything comes from
  `Presentation.Match.GameRecap` (`MatchViewModel.Recap`, fed every event; `MatchResult.Recap`): a
  card only from a damage payload's `sourceName`; life loss after the last damage, poison (ten
  counters from `CounterAddedEvent`), an empty library, a concession (`MatchViewModel.YouConceded`)
  or an unexplained loss say so in the line under the word, never a guessed card. Gallery 70-73
  (`DemoGames` event streams).
- Motion: tweens are 150-250 ms and never block input; Settings > Reduce motion
  (`Settings.ReduceMotion`) makes every move, pulse, flash and fade instant. Event cues
  (`Match.Cue`): a countered spell flashes and fades; a trigger's source pulses once.
  Transitions (#22, `Ui/Motion`, tokens in the Transitions section): modals scale-and-fade in and
  `ModalShell.Close()` fades them out (always close a modal with `Close()`, never `QueueFree`: it
  re-parents the modal to the window root with `ClosingMeta`, so lookups, focus, input and
  automation skip it at once); damage flashes the hit card or life sphere and floats the amount
  up (`Presentation.Match.DamageCues`, simultaneous hits summed); at game end the board dims and
  the final blow shows for `EndHoldSeconds`, then the result fades in. Motion kinds for the strips:
  damage, modal-open, modal-close, game-end, game-over.
- Casting prompts (CR 601.2): when the engine lists `CancelCastCommand` (`PromptModel.CanCancelCast`:
  targets, modes, X, a cost choice, payment) the board shows "Cancel" in the cluster and a
  modal adds a "Cancel cast" button; Esc cancels (at targets Esc first clears a pick). A cast the
  engine reverses comes back as the same priority prompt with `PromptDto.Notice` (CR 732.1),
  shown once where a refusal shows ("Taken back: ...", `RejectionText.Notice`).
- Optional choices (#115, `Ui.Interaction.OptionalChoice`): a declining answer is never Cancel. A yes / no
  answers in the question's own words ("Sacrifice a creature" / "Don't sacrifice"; the engine's labels win;
  a question that is not an action keeps Yes / No); an "up to" choice confirms "Choose none" / "Discard
  none"; searches and reveals decline with "Find nothing" / "Take nothing". While a spell or ability
  resolves (`MatchViewModel.Resolving`, `Match/Resolution`: followed through `StackObjectAddedEvent` and
  `AllPlayersPassedEvent`, because the engine takes the object off the stack before it resolves and may
  auto-pass for you; re-read from the snapshot only at a prompt) a modal says so: "Resolving · Grist, the
  Hunger Tide" and "Your Grist, the Hunger Tide ability is resolving. It can't be taken back now." Cancel /
  Esc only with `CancelCastCommand` (`OptionalChoice.CancelLabel`). Gallery 41c.
- Keyboard: Space = primary action, Esc = cancel / close, L = hide / show the log; Tab or an arrow with nothing focused
  focuses the first actionable card, then Tab / Shift+Tab / arrows move focus (pale ring, the
  card is enlarged) and Enter acts on the focused card. Focusable: hand cards, glowing cards,
  clickable modal tiles.
- Debug: `--autoplay` (smoke) and `--gallery` (scripted boards, `debug/Gallery.cs`) are
  offline unless `--online`. The gallery starts a fresh match per scene (nothing leaks from the
  scene before; a scene's log is only its `DemoBoards.Logs` events) and, online, fetches every
  scene's images before the first shot. Scenes 90-94 are the Nightglass mockup moments.
  `--await-images` makes the loading screen wait for every image (design review). `--autoplay --live --turns=N` renders a scripted game and saves the
  first screen of each prompt kind into `docs/screenshots/live/`; `--freeze-cues` holds every
  event cue at its peak for screenshots. See README for switches.
- Never open the editor GUI. An export runs Godot in editor mode, which writes `*.cs.uid`
  (ignored) and would upgrade the csproj if it lacked an explicit `TargetFramework`.

## Visual check (README "Visual check")

- **Automated runs never show a window or take focus** (the machine may be in use). Every
  rendering run an agent or a tool starts goes through `tools/VisualCheck hidden -- <godot> ...`:
  Godot runs on its own Win32 desktop (`CreateDesktop`), so no window, focus change, taskbar entry
  or mouse/keyboard reaches it, and it dies with the launcher (job object). It renders the same:
  the goldens match the visible-window run within tolerance (pixel-identical in the check,
  1280x720 and 1440x900). `tools/visual-check.ps1` does this by default (`-Visible` shows the
  windows, for debugging the tool) and passes `--audio-driver Dummy`; the scenario host
  (`ClientProcess`) does too (`MAJIK_SCENARIO_VISIBLE=1` shows it). The launcher warns
  `[hidden] WARNING: the foreground window changed...` (naming the program) if the visible
  desktop's foreground changes during a run; visual-check prints those as warnings. Input in
  via-UI and scenario runs is injected into Godot (`UiInput`), never OS-level: nothing calls
  `WarpMouse` or captures the mouse, and the real mouse cannot reach another desktop.
  Headless runs (`--headless`, `dotnet test`) need nothing. `tools/run.ps1` is for a person and
  shows a normal window. Never start a bare Godot window from an automated task.

- `tools/visual-check.ps1` (`-Quick` default: gallery audit + goldens at 1920x1080 and 1280x720, #39;
  `-Full`: the gallery at all four sizes (1280x720, 1440x900, 1920x1080, 2560x1440), plus via-UI play
  by mouse and keyboard and one mouse game at each size, UI scenario tests, review pack; `-DesignReview`:
  online gallery + two via-UI playthroughs at both sizes with sidecars and contact sheets; `-Motion`
  (also in Full): a `--write-movie` .avi, then three via-UI games at `--fixed-fps 60` with
  `--motion=dir` (`debug/MotionRecorder`: a 30-frame burst after each `debug/MotionTrace` mark
  — cast, resolve, stack-leave, tap, attack, damage, death, arrow, modal-open, draw, hover,
  game-over) cut by `VisualCheck strips` into `motion/strips/<kind>.png` + sidecar, with the
  measures and checks of `Ui.Imaging.MotionStrip` (slow, jump, instant, unsettled) in
  `strips/findings.txt`;
  `-Scenes`, `-Tests`, `-UpdateGolden`, `-ChangedOnly`). `tools/VisualCheck fidelity` builds
  mockup / build side-by-sides. Run Quick after a UI change, Full before a milestone. It is
  not in `dotnet test` and not a CI gate. Output: `artifacts/visual-check/` (gitignored).
- Layers: `debug/LayoutAudit.cs` + `Ui.Audit.LayoutAuditRules` (allowed overlaps are listed
  there with reasons: add one there, with a test, never suppress in Godot code). Rules from real
  games: no arrow crosses the previewed card, no battlefield card under the hidden hand, no cut
  hand tab, no defect text, stack and log columns apart, no two texts intersecting (`text-apart`);
  a literal "…" elsewhere (outside the log
  and `EllipsisCopy`) is a warning. Gallery scenes 50b and 54 reproduce the real-game cases;
  `debug/UiDriver.cs` (via-UI); `--gallery --golden` + `tools/VisualCheck` (baselines in
  `tests/golden/<size>/`, rewritten only by `-UpdateGolden`; look at the diffs first);
  review pack + `rubric.md`; `debug/ScenarioHost.cs` + `tests/Majik.Client.UiScenarios`.
- `debug/UiInput` sends real input events; the via-UI driver and the scenario host must never
  call `Intents` or the session to play (setting up a game or a scripted board is allowed).
- Keyboard: `Match.LinkTabRing` links one explicit Tab ring (cards in layout order, a selectable
  plate, a lit pile of either player, the big button, secondary buttons, phase stops); an open `ModalShell`
  keeps focus (`KeepFocusInModal`). Do not rely on tree order for Tab: the board reorders
  children by z. Focus resting outside the ring (a button disabled under it, #29) is linked into
  the ring every frame, a control leaving the ring loses its links, and `ActionCluster.SetSecondary`
  reuses its buttons (relinking at once when the set changes), so no link names a freed node.
- Golden / scenario mode: `SessionHost.Steady` (text-only cards, no motion, cues frozen, fixed
  size; golden also ignores the real mouse) and `SessionHost.Now` (a fixed clock in golden mode;
  use it for anything drawn on screen that shows a time).
- A seed replays the same game: the bot is the engine's `BotSeat.Create` (engine #3906), whose
  combat search is bounded by work (`SimCombatWorkBudget`), not time, and random rules choices are
  seeded (engine 66cabd6f). `SameSeedTests` plays seeded games twice with the default options and
  compares every command and event. `BotPolicy.Mcts` is still wall-clock bounded (MCTS budget), so
  it does not replay.

## Global constraints (from the plan)

- `net10.0` everywhere; nullable on; warnings are errors.
- The engine never runs on Godot's main thread. Session callbacks never touch Godot objects.
- No rules logic in the client: legality comes only from the prompt and state DTOs.
- No `Majik.Core` type other than `Majik.Core.Api` DTOs/commands in `Presentation`'s public
  API or in any Godot script. (`Session` may use engine types internally.)
- Godot scripts hold no game logic; gestures become commands in `Presentation`.
- Godot is fetched by `tools/get-godot.ps1` into `tools/godot/` (gitignored). No system
  installs; never open the Godot editor GUI.
- Licence Apache-2.0. The only runtime network use is the Scryfall image cache (can be turned
  off: setting or `--offline`). Card images are never committed.
- Cite Comprehensive Rules numbers where a rule decides behaviour.
- Commit after every task with a conventional message.

## Godot commands

```powershell
$g = "tools/godot/Godot_v4.7.2-stable_mono_win64/Godot_v4.7.2-stable_mono_win64_console.exe"
dotnet build Majik.Client.sln
& $g --headless --path game -- --autoplay --seed=1     # smoke; exit 0 = pass
& $g --path game -- --gallery --shots=docs/screenshots # every modal + stress board
tools/export-windows.ps1                               # needs export templates (not downloaded)
```

## Releasing

- Bump `application/file_version` and `product_version` in `game/export_presets.cfg`, export with
  `tools/export-windows.ps1`, zip with `tools/release/pack-zip.ps1 -Version <v>` (README.txt, LICENSE,
  NOTICE, Majik.exe, Majik.pck and the data folder; no card images), then publish only with
  `tools/release/publish-release.ps1` (`-DryRun` runs the zip and notes checks without `gh`).
- A release with Epic lobbies: `export-windows.ps1 -Eos` (the single place a release gets
  `EOSSDK-Win64-Shipping.dll`; it needs `EOS_SDK_DIR` and `EOS_CREDENTIALS` set to the RELEASE
  credentials file, never the dev one). `pack-zip.ps1` then adds `EPIC-TERMS.txt` and `PRIVACY.txt`
  (from `release/`; legal text, approved by the owner 2026-12-04: any change to either text needs the
  owner's review, and PRIVACY.txt must stay true of the code, so change it with the feature it describes) and the SDK's
  `ThirdPartyNotices` as `ThirdPartyNotices/EOS/`. `tools/release/Test-ReleaseZip.ps1` (run by
  `publish-release.ps1`) refuses a zip with the DLL but without any of those, and any zip containing
  an `eos-*.json` or `EosCredentials*` file. Checks: `tools/release/tests/Test-ReleaseZip.Tests.ps1`;
  `tools/release/tests/Check-NoCredentials.ps1 -Zip <zip> -Log <log>` confirms no credential value is
  in a zip or log (it prints file names only). Never commit SDK files or credentials.
- Every release carries the trademark notice (owner rule, 2026-12-04), both in `README.txt` inside the
  zip and on the GitHub release page: "Magic: The Gathering is a trademark of Wizards of the Coast.
  Majik is not affiliated with, endorsed by or sponsored by Wizards of the Coast." The script refuses
  a zip whose README.txt lacks it, adds it to the notes if missing, and checks the published zip is
  byte-for-byte the tested one.
- Click-driven games (#94): before a build is offered for hand testing, `tools/click-games.ps1` passes
  for the decks under test (default Yawg vs Burn, both seats, seeds 1-5, `--policy=thorough`; `-Decks`,
  `-Seeds`). Each game is `--autoplay --clicks` on a hidden desktop: the scripted player picks its
  answer, and only the on-screen control performs it (board card, lit pile then its viewer entry,
  prompt-panel button, pass / done / cancel; `UiDriver.Strict`); a prompt or choice no control does,
  or a candidate `PickHomes` homes on the board with no `BoardView` node (#102), is exit 2 naming the
  prompt and the choice. The handoff to the owner states what was and wasn't driven through the UI:
  the decks, seats and seeds played, the prompt kinds the script prints as driven, what the client
  answered by itself (auto-pass), and anything not played this way (other decks, cards the games
  never drew, online play).

## Online lobbies through Epic (`src/Majik.Client.Online.Eos`)

- Builds only with Epic's C# SDK: `EOS_SDK_DIR` names the folder holding `SDK/Source` and `SDK/Bin`;
  the project and its tests are not in `Majik.Client.sln`, so CI and contributors build without it.
  Never commit SDK source, Epic binaries or credentials (`.gitignore` and a CI step refuse
  `eos-*.json`, `EosCredentials.g.cs` and any ClientSecret key in JSON). `EosCredentials` is generated into
  `obj/` from `EOS_CREDENTIALS` (default `<user profile>/.majik/eos-dev.json`); no file gives
  `EosRuntime.CredentialsAvailable` false. Never print ids or the secret.
- `EosRuntime`: one platform logged in with the OS user's device id (`FreshDevice` deletes it first,
  for two users on one PC in tests). Every Epic call is on the one process-wide EOS thread
  (`EosThread`: 2 ms tick, woken by queued work); Epic is initialised once per process, never shut down.
- `EosP2PStream`: writes split into 1170-byte packets (`PacketChunker`, in Session), reliable ordered on
  channel 0, `LimitExceeded` retried next tick; a link opens with a marker on channel 1; a closed or
  interrupted link ends the stream. `EosLobbyBackend` implements `ILobbyBackend` (a search result has
  no member list: its owner is the one known member).
- The game references the project and defines `MAJIK_EOS` only when `EOS_SDK_DIR` is set at build
  time (`game/Majik.Client.Game.csproj`). `autoload/OnlineServices.GetBackendAsync()` signs in on
  first use (cache under `user://eos`) and returns null, with `UnavailableReason` (an `OnlineCopy` line: online play is not available), without `MAJIK_EOS`, without credentials or when sign-in fails; it
  remakes the backend when the name changed. Every Epic runtime forces relays (`ForceRelays`, #142; no setting, no direct path). Settings > "Forget my online id" (Epic builds only,
  `OnlineServices.ForgetOnlineIdAsync` > `Ui.Online.ForgetOnlineId`) leaves the lobbies, has Epic delete the
  device id (`EosRuntime.ForgetDeviceIdAsync`; the id is in Epic's per-OS-user store, not in `user://eos`) and
  deletes `user://eos`; the next sign-in is a new user. Godot loads game assemblies from memory,
  so it resolves Epic's native library itself (next to the program, in an export's `data_*` folder,
  in a project run's `.godot/mono/temp/bin/<config>`).
- Screens: Main menu > Play online (name) > deck select (`DeckSelectMode.Online`) > `scenes/PlayOnline`
  (public list from `Ui.Online.PublicGames`: oldest first, 5 s refresh plus Refresh, one search at a
  time; Host a public / private game; Join with an invite, `majik://eos/...` only: an address gets a plain refusal) >
  `scenes/Lobby` (waiting and joining). There is no play by address (#143): the game has no TCP transport. `SessionHost`:
  `StartHostingLobby`, `StartJoiningLobby`, `StartJoining(string)`; a joined game's
  `LobbyGuestTransport` is disposed after its session. Scripted runs never write the OS clipboard
  (`Lobby.Copied`). Autoplay: `--online=public|private`, `--fake-lobbies`, `--reach`,
  `--invite-file`, `--eos-fresh-device` (README).
- Tests (`Category=Eos`, real Dev sandbox, about 90 s) are opt-in because they open Epic's P2P sockets
  (Windows Firewall prompt, #124): without `MAJIK_EOS_TESTS=1` they skip with that reason
  (`EosOptIn`):
  `EOS_SDK_DIR=<sdk folder> MAJIK_EOS_TESTS=1 dotnet test tests/Majik.Client.Online.Eos.Tests`.
- Online smoke (`tools/online-smoke.ps1 -Exe <export>`): two copies of the export play one Epic private
  game (relay forced, guest as a second Epic user). Run it on the release export before publishing.

## Tests

Tests never listen on a public interface (#124), and the shipped game has no TCP play at all (#143):
the TCP transports (`TcpHostTransport`, `TcpGuestTransport`, the address `Invite`) live only in
`tests/Majik.Client.Session.Tests/Online/Tcp/`, next to the in-process `LoopbackTransport`. Every test
hosts through `TestHost.Listen` (loopback: IPv6 `::1` where available, else `127.0.0.1`; connect to
`host.TcpAddress()`, not a literal) and joins through `TestHost.Join`. `LoopbackHostGuardTests` fails a
test that calls `TcpHostTransport.Listen` or binds `IPAddress.Any` itself, and fails if `game/` or
`src/` mention a TCP transport, a raw socket or listener (`TcpClient`, `UdpClient`, `HttpListener`,
`.Bind(`, `IPAddress.Any`), a relay mode other than `ForceRelays`, or Direct connect (the debug-only
`ScenarioHost` is exempt). Denying a Windows Firewall prompt for `testhost`,
`dotnet` or `Majik` during tests is safe: nothing needs a non-loopback connection.

xUnit + FluentAssertions. Session tests start real engine games, so they share the
`EngineSession` xUnit collection (no intra-collection parallelism). `FullGameTests` plays the
scripted human (`SimplePromptAnswerer`) against the bot under both `AnswerPolicy.Active`
(plays lands, casts, attacks with everything eligible) and `AnswerPolicy.Passive`: every
ordered deck pair x seeds 1-3 x both policies (3,750 games), split over eight
`FullGameTests_ShardN` classes so xUnit runs them in parallel; about 80 s on 16 threads. Known
engine defects that stop a game are listed in `tests/Majik.Client.Session.Tests/KnownStuckGames.cs`
and skipped with a reason. With the engine's default combat budget a game is reproducible per
seed only on an idle machine (the deep combat pass is wall-clock bounded; `SameSeedTests` replays
two games with a generous budget), so defects that strike only some runs are matched by failure
signature (`KnownStuckGames.IntermittentFaults`) and written to the test output, not failed.
Every prompt a full game raises for the scripted human is also checked against what is clickable
(#93, `Ui.Interaction.PromptReach`, from the same `PickHomes` / `PromptSurfaces` model the screen
draws): every legal choice has a clickable home (board, hand, stack, a lit pile and its viewer, or the
prompt's panel) and something is always clickable (a choice, pass, done, decline or cancel); a miss
fails the game naming the prompt kind, the card, the choice and its zone, with deck pair and seed.
`SimplePromptAnswerer` tries each cast option once per priority window, and never casts the same
card twice in one step (the stack growing and emptying does not reopen it): a card offered again
after it was cast and not taken back, back in the zone it was cast from with the state moved on, is a
no-op cast (a refused cast leaves the state as it was and is not one; a flashback recast is not one) (`SimplePromptAnswerer.Findings`, by name),
written as `FINDING` in the full-game output and as `via-ui: no-op casts` in a via-UI run.
Add an entry only with the exact failure text and a repro (none today: since engine d8a8563a a
cast with no choosable mode or no target offers `CancelCastCommand`, and the scripted player takes
the cast back).
`AnswerPolicy.Thorough` (as Active, and it also activates each non-mana ability offered once per
step, before the land drop: fetches, sacrifice costs, channel, loyalty) drives
`DeckPromptCensusTests`. With an `AnswerUsage` shared across games it tries each way to cast a
card (split halves, fuse, evoke) and each ability (`AbilityNames.Key`: "Grist, the Hunger Tide|ability
3") least-used first; a planeswalker with a loyalty ability never used and not offered yet uses its
"+" ability to build toward it; an {X} spell waits until a plain count of untapped mana sources
allows X = 1 (cast at once it would be X = 0 with no prompt); X is the engine's maximum, and an X
with no bound (paid in life) is once per game more than your life, to reach the engine's "Cannot
cast" notice. The census: the owner's decks (Yawg and Burn), main deck and sideboard, in both
seats: 20 main-deck games, then sideboard-heavy games (`SessionTestHooks.AliceDeckCards` /
`BobDeckCards`: the bot plays its whole sideboard, the human every card of its 75 not yet seen
plus the cards a missing fact needs) until every card of the human's 75 was cast or played and
every `Required` fact was reached (Toxic Deluge's X and its "Cannot cast" notice, an opponent's
Sheoldred's Edict pick, a modal spell's mode then targets, Grist's three loyalty abilities, an
ability Agatha's Soul Cauldron granted, Tear and fused Wear // Tear), at most 60. `EngineGaps`
lists facts an engine defect keeps out of reach (printed; reaching one fails the test so it moves to
`Required`). Every prompt must classify (never `UnknownPrompt`). The output is a census (prompt
kinds, options, choices, X chosen against the engine's maximum), a per-card table (`CARD name |
uses | how | prompts it produced`), each human ability with the prompts it produced (`ABILITY`),
the bot's casts and its reversed casts per game (`CastReversals`; the full-game suite prints `BOT
REVERSALS` and `GAME ... Won/Lost/Draw in N turns`). `UndyingLogTests` (Presentation, FullGame)
plays Yawg through the view model: no move announced twice, no event making two visible log lines,
and undying returns listed (an unannounced return is reported, not failed).
`CastCostCheck` (in the census and `TaxedCastCostTests`, a bot deck of Thalia and Trinisphere)
asserts that a cast option's cost is what the following mana prompt asks (engine #3833, CR 601.2f).
