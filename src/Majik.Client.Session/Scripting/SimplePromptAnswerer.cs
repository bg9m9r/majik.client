using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;

namespace Majik.Client.Session.Scripting;

/// <summary>
/// The scripted human: answers any prompt the engine raises with a legal, minimal choice taken
/// only from the prompt and state DTOs (the same information a UI has). Passive policy: keep
/// the opening hand, always pass priority, never attack or block, take the first candidate(s)
/// up to the minimum, say "no" to optional choices, auto-pay mana, split divided damage evenly,
/// order triggers as shown, choose the smallest X and the first mode the engine offers.
/// <see cref="AnswerPolicy.Active"/> also plays: a land whenever
/// <see cref="LegalActionsDto.PlayableLandIds"/> offers one, else the first
/// <see cref="LegalActionsDto.CastableCardIds"/> entry, and attacks with every
/// <see cref="PromptDto.EligibleAttackerIds"/>; it never blocks either. Both obey the prompt's combat
/// fields (engine #3702, <see cref="Prompts.CombatChecks"/>): a creature that must attack attacks, one
/// that can't attack alone gets company or stays home, and blocks required by "all creatures able to
/// block it do so" are made. Legality is never decided
/// here: it only picks from the ids the engine offered.
/// <para>A prompt whose shape is unknown, or which lacks what a legal answer needs, throws
/// <see cref="UnanswerablePromptException"/>; it is a gap in the prompt surface (or here),
/// never something to guess around.</para>
/// </summary>
public sealed class SimplePromptAnswerer
{
    // Actions already tried in the current step (Active policy). A listed cast can still fail
    // (the engine does not precheck targets), or be accepted and change nothing (a spell that
    // resolves to nothing goes back to the same offer once the stack empties again); without
    // this the answerer would try it forever. The window is the step, not the step and stack
    // size: the stack growing and emptying again must not reopen a card already tried.
    private readonly HashSet<Guid> _triedThisWindow = new();
    private readonly HashSet<string> _optionsTried = new();
    private readonly HashSet<Guid> _castThisWindow = new();
    // The state's sequence number when each card was cast: offered again at the same number, the
    // engine refused the cast (the prompt stays, nothing happened); later, it changed nothing.
    // and the zone it was cast from: back in that zone later, the cast changed nothing (in another
    // zone, e.g. the graveyard for flashback, it is a new cast, not a finding).
    private readonly Dictionary<Guid, (long Seq, string? Zone)> _castAt = new();
    private (int Turn, string? Phase, Guid Active)? _window;
    private Guid? _lastCast; // a cast taken back (by us or the engine, CR 732.1) is not a no-op
    // Cards cast this step whose spell another stack object targeted (e.g. Sink into Stupor returns
    // a spell to its owner's hand): back in hand later, that object moved it, so not a no-op.
    private readonly HashSet<Guid> _reachedStack = new();
    private readonly List<string> _findings = new();

    /// <summary>Casts that changed nothing: a card cast in a step and offered again later in the
    /// same step (by name, once each). A run reports them so a silent no-op shows instead of a loop.</summary>
    public IReadOnlyList<string> Findings => _findings;

    /// <summary>A passive answerer (the default) or an active one. <paramref name="usage"/>
    /// (Thorough only) is shared across games: each way to cast a card and each ability of a card
    /// is tried least-used first, so a census reaches every one. <paramref name="seed"/> (the game's
    /// seed) decides which "up to" targets prompts are answered with no target: every other one,
    /// the first with none when the seed is even (#116). Optional one-card picks from outside the
    /// game, exile, a hand or a graveyard alternate the same way, counted on their own (#169).</summary>
    public SimplePromptAnswerer(AnswerPolicy policy = AnswerPolicy.Passive, AnswerUsage? usage = null, int seed = 0)
    {
        Policy = policy;
        _usage = usage ?? new AnswerUsage();
        _upToSeen = seed;
        _optionalPicksSeen = seed;
    }

    // "Up to" targets prompts answered so far, offset by the seed: an even count answers none.
    private int _upToSeen;
    // The same for optional one-card picks.
    private int _optionalPicksSeen;

    private readonly AnswerUsage _usage;
    private bool _illegalXTried;

    /// <summary>How this answerer plays.</summary>
    public AnswerPolicy Policy { get; }

    /// <summary>Answer <paramref name="prompt"/>. The command carries the prompt's player id.</summary>
    /// <exception cref="UnanswerablePromptException">Unknown shape or missing data.</exception>
    /// <summary>The remaining cost is Phyrexian pips only, and paying them all with life leaves
    /// the player above 0 (CR 119.4).</summary>
    private static bool OnlyPhyrexian(ManaPaymentViewDto payment) =>
        payment.PhyrexianPips is { Count: > 0 } pips && payment.LifeTotal is { } life && life > 2 * pips.Count
        && string.Concat(pips) == payment.RemainingCost;

    public GameCommand Answer(PromptDto prompt, GameStateDto state)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentNullException.ThrowIfNull(state);
        var kinds = prompt.ExpectedKinds;
        bool Has(string kind) => kinds.Contains(kind);
        foreach (var spell in state.Stack)
        {
            if (spell.IsBeingCast || spell.SourceCardId is not Guid source || !_castThisWindow.Contains(source)) continue;
            if (state.Stack.Any(o => o.Id != spell.Id && (o.Targets ?? []).Any(t => t.Id == spell.Id || t.Id == source)))
                _reachedStack.Add(source);
        }

        GameCommand command =
            Has(nameof(MulliganCommand)) ? new MulliganCommand(Keep: true)
            : Has(nameof(ChooseCardsToBottomCommand)) ? Bottom(prompt, state)
            // Priority: PassPriorityCommand plus any of land / cast / activate (CR 117.3d — passing is always legal).
            : Has(nameof(PassPriorityCommand)) ? Priority(prompt, state)
            // CR 601.2g-h: when the engine says auto-pay cannot pay (and the script cannot pick
            // sources), take the cast back (CancelCastCommand is offered at the mana prompt).
            // CR 107.4f: a cost of Phyrexian pips only (Mutagenic Growth, Surgical Extraction) is
            // paid with 2 life a pip while that leaves life to spare.
            : Has(nameof(ChooseManaCommand)) && prompt.ManaPayment is { AutoPayAvailable: false } lifeOnly && OnlyPhyrexian(lifeOnly)
                ? new ChooseManaCommand([], Enumerable.Range(0, lifeOnly.PhyrexianPips!.Count).ToList())
            : Has(nameof(ChooseManaCommand)) && prompt.ManaPayment is { AutoPayAvailable: false } && Has(nameof(CancelCastCommand))
                ? new CancelCastCommand()
            // Empty source list = engine auto-pay (ManaPaymentResolver.TryAutoSelectSources).
            : Has(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
            // CR 601.2: nothing offered to pick (no target, no choosable mode) while the engine
            // lets the cast be taken back: take it back rather than send an answer it must refuse.
            // An "up to" requirement (CR 115.1b) with nothing offered is answered with no target.
            : Has(nameof(ChooseTargetsCommand)) && Has(nameof(CancelCastCommand)) && NoTargets(prompt) && prompt.TargetsView is not { MinTargets: 0 }
                ? new CancelCastCommand()
            : Has(nameof(ChooseModeCommand)) && Has(nameof(CancelCastCommand)) && prompt.ModeOptions is { Count: > 0 } offered && !offered.Any(m => m.IsChoosable)
                ? new CancelCastCommand()
            : Has(nameof(ChooseTargetsCommand)) ? Targets(prompt)
            // CR 107.3 — the engine's smallest legal X (0 when it sends none).
            : Has(nameof(ChooseXCommand)) ? ChooseX(prompt, state)
            : Has(nameof(ChooseModeCommand)) ? Mode(prompt)
            : Has(nameof(OrderTriggersCommand)) ? OrderTriggers(prompt)
            // CR 508.1 / 509.1 — declaring no attackers / no blockers is always legal.
            : Has(nameof(DeclareAttackersCommand)) ? Attackers(prompt, state)
            : Has(nameof(DeclareBlockersCommand)) ? Blockers(prompt)
            : Has(nameof(ChooseScryCommand)) ? Scry(prompt)
            : Has(nameof(ChooseSurveilCommand)) ? Surveil(prompt)
            : Has(nameof(ChooseLibraryPickCommand)) ? new ChooseLibraryPickCommand(prompt.Candidates?.FirstOrDefault()?.InstanceId)
            : Has(nameof(ChooseFromRevealedCommand)) ? Revealed(prompt)
            : Has(nameof(ChooseYesNoCommand)) ? new ChooseYesNoCommand(false)
            : Has(nameof(ChoiceCommand)) ? Choice(prompt)
            : Has(nameof(ChooseDamageDivisionCommand)) ? DamageDivision(prompt)
            : throw new UnanswerablePromptException(prompt, "no answer for these command kinds");

        if (command is CancelCastCommand && _lastCast is Guid cancelled) _castThisWindow.Remove(cancelled);
        return command with { PlayerId = prompt.PlayerId };
    }

    private GameCommand Priority(PromptDto prompt, GameStateDto state)
    {
        if (Policy == AnswerPolicy.Passive || prompt.LegalActions is not { } legal) return new PassPriorityCommand();

        if (prompt.Notice != null && _lastCast is Guid reversed) _castThisWindow.Remove(reversed);
        var window = (state.TurnNumber, state.Phase, state.ActivePlayerId);
        if (_window != window)
        {
            _window = window;
            _triedThisWindow.Clear();
            _optionsTried.Clear();
            _castThisWindow.Clear();
            _castAt.Clear();
            _reachedStack.Clear();
        }
        // A card already cast in this step and offered again: the cast changed nothing.
        foreach (var again in legal.CastableCardIds.Where(id => _castThisWindow.Contains(id) && !_reachedStack.Contains(id)
            && _castAt.TryGetValue(id, out var at) && at.Seq != state.Seq && at.Zone == ZoneOf(state, id)))
        {
            var finding = $"no-op cast: {NameOf(state, again)} was offered again after it was cast (turn {state.TurnNumber}, {state.Phase})";
            if (!_findings.Any(f => f.StartsWith($"no-op cast: {NameOf(state, again)} ", StringComparison.Ordinal))) _findings.Add(finding);
        }

        // Thorough: each non-mana ability the engine offers (fetches, sacrifice costs, channel from
        // hand, loyalty), once per step, before the land drop (CR 602.2, 606.3).
        if (Policy == AnswerPolicy.Thorough)
        {
            // Least-used first (a planeswalker activates once a turn: each of its abilities in turn).
            var toward = BuildTowardUnused(state, legal.ActivatableAbilities).ToList();
            foreach (var ability in legal.ActivatableAbilities
                         .OrderBy(a => toward.Contains(a) ? 0 : 1)
                         .ThenBy(a => _usage.Count(AbilityNames.Key(state, a))))
            {
                if (ability.Kind == "Mana" || !_optionsTried.Add($"ability:{ability.PermanentInstanceId}:{ability.AbilityId}")) continue;
                _usage.Used(AbilityNames.Key(state, ability));
                return ability.Kind == "Loyalty"
                    ? new ActivateLoyaltyAbilityCommand(ability.PermanentInstanceId, ability.AbilityId)
                    : new ActivateAbilityCommand(ability.PermanentInstanceId, ability.AbilityId);
            }
        }
        // CR 305.1 — a land the engine says may be played now.
        if (legal.PlayableLandIds.FirstOrDefault(id => !_triedThisWindow.Contains(id)) is var land && land != Guid.Empty)
        {
            _triedThisWindow.Add(land);
            return new PlayLandCommand(land);
        }
        // CR 601.2b — each way the engine lists to cast a card (printed cost, pitch, flashback, from
        // exile), once per window, by echoing the option's id.
        // Thorough: the least-used way to cast each card first (split halves, fuse, evoke...).
        var options = Policy == AnswerPolicy.Thorough
            ? (legal.CastOptions ?? []).OrderBy(o => _usage.Count(OptionKey(state, o))).ToList()
            : legal.CastOptions ?? [];
        foreach (var option in options)
        {
            var key = $"{option.CardInstanceId}:{option.Id}";
            if (!legal.CastableCardIds.Contains(option.CardInstanceId) || Hold(state, prompt.PlayerId, option)
                || !_optionsTried.Add(key)) continue;
            if (_castThisWindow.Contains(option.CardInstanceId)) continue;
            _usage.Used(OptionKey(state, option));
            _triedThisWindow.Add(option.CardInstanceId);
            _castThisWindow.Add(option.CardInstanceId);
            _castAt[option.CardInstanceId] = (state.Seq, ZoneOf(state, option.CardInstanceId));
            _lastCast = option.CardInstanceId;
            return new CastSpellCommand(option.CardInstanceId, [], null, null, option.Id);
        }
        // CR 601.2 — a card the engine says may be cast now; targets, X and modes are asked for later.
        if (legal.CastableCardIds.FirstOrDefault(id => !_triedThisWindow.Contains(id)
                && !(legal.CastOptions ?? []).Any(o => o.CardInstanceId == id && Hold(state, prompt.PlayerId, o))) is var spell
            && spell != Guid.Empty)
        {
            _triedThisWindow.Add(spell);
            _castThisWindow.Add(spell);
            _castAt[spell] = (state.Seq, ZoneOf(state, spell));
            _lastCast = spell;
            return new CastSpellCommand(spell, [], null, null);
        }
        return new PassPriorityCommand();
    }

    private static string OptionKey(GameStateDto state, CastOptionDto option) =>
        $"{NameOf(state, option.CardInstanceId)}|cast {option.Id.Split(':')[0]}";

    // CR 107.3: the smallest X the engine allows. Thorough: the largest the engine says can be
    // paid; with no bound (an X paid in life, Toxic Deluge) once per game more than your life, to
    // reach the engine's "Cannot cast" notice (CR 119.4, 601.2h: the cast is reversed, CR 732.1),
    // else the smallest.
    private ChooseXCommand ChooseX(PromptDto prompt, GameStateDto state)
    {
        var min = prompt.MinX ?? 0;
        if (Policy != AnswerPolicy.Thorough) return new ChooseXCommand(min);
        if (prompt.MaxX is int max) return new ChooseXCommand(Math.Max(min, max));
        if (_illegalXTried || state.Players.FirstOrDefault(p => p.Id == prompt.PlayerId) is not { } you) return new ChooseXCommand(min);
        _illegalXTried = true;
        return new ChooseXCommand(Math.Max(min, you.Life + 1));
    }

    private bool Hold(GameStateDto state, Guid playerId, CastOptionDto option) =>
        HoldForX(state, playerId, option) || HoldForFuse(state, option);

    // Thorough, for a card named to AnswerUsage.WaitForFuse: once a half has been cast, it waits
    // until the card has been cast fused (CR 702.102). A half cast whenever it can be removes one of
    // the two targets the fused spell needs. A scripted habit, like HoldForX.
    private bool HoldForFuse(GameStateDto state, CastOptionDto option)
    {
        if (Policy != AnswerPolicy.Thorough || option.Kind != "SplitHalf") return false;
        var name = NameOf(state, option.CardInstanceId);
        return _usage.WaitsForFuse(name) && _usage.Count($"{name}|cast fuse") == 0
            && _usage.Count(OptionKey(state, option)) > 0;
    }

    // Thorough: a spell with {X} in its cost waits until X can be at least 1 by a plain count of
    // your untapped permanents that make mana (one mana each, X counted once per {X}); cast at
    // once it would be X = 0 with no X prompt at all. The count uses the option's cost and the
    // card's printed cost, whichever needs more ({X}{X} for Walking Ballista). A scripted habit,
    // not a legality check: the engine still decides what can be paid.
    private bool HoldForX(GameStateDto state, Guid playerId, CastOptionDto option)
    {
        if (Policy != AnswerPolicy.Thorough) return false;
        var printed = state.Players.SelectMany(p => p.Hand.Cards.Concat(p.Graveyard.Cards).Concat(p.Exile.Cards))
            .FirstOrDefault(c => c.InstanceId == option.CardInstanceId)?.ManaCost;
        static int Need(string? cost) => cost is null || !cost.Contains("{X}", StringComparison.Ordinal) ? 0
            : cost.Split('{', StringSplitOptions.RemoveEmptyEntries).Select(t => t.TrimEnd('}'))
                .Sum(symbol => int.TryParse(symbol, out var generic) ? generic : 1);
        var need = Math.Max(Need(option.ManaCost), option.Kind == "Normal" ? Need(printed) : 0);
        if (need == 0) return false;
        var sources = state.Players.FirstOrDefault(p => p.Id == playerId)?.Battlefield.Cards
            .Count(c => !c.Tapped && !string.IsNullOrEmpty(c.ProducedManaColors)) ?? 0;
        return sources < need;
    }

    // Thorough: a planeswalker with a loyalty ability never used yet that is not offered now (its
    // cost is more than the loyalty) builds toward it with its "+" ability (CR 606.3).
    private IEnumerable<AbilityRefDto> BuildTowardUnused(GameStateDto state, IReadOnlyList<AbilityRefDto> offered)
    {
        foreach (var plus in offered.Where(a => a.Kind == "Loyalty"
                     && AbilityNames.Description(state, a)?.StartsWith('+') == true))
        {
            var card = state.Players.SelectMany(p => p.Battlefield.Cards).FirstOrDefault(c => c.InstanceId == plus.PermanentInstanceId);
            if (card is null) continue;
            var waiting = card.Abilities.Select((a, i) => (a, i)).Any(x => x.a.Kind == "Loyalty" && x.a.Id is Guid id
                && !offered.Any(o => o.PermanentInstanceId == card.InstanceId && o.AbilityId == id)
                && _usage.Count($"{card.Name}|ability {x.i + 1}") == 0);
            if (waiting) yield return plus;
        }
    }

    private static string? ZoneOf(GameStateDto state, Guid id) =>
        state.Players.SelectMany(p => new[] { ("Hand", p.Hand), ("Graveyard", p.Graveyard), ("Exile", p.Exile) })
            .FirstOrDefault(z => z.Item2.Cards.Any(c => c.InstanceId == id)).Item1;

    private static string NameOf(GameStateDto state, Guid id) =>
        state.Players.SelectMany(p => p.Hand.Cards.Concat(p.Graveyard.Cards).Concat(p.Exile.Cards))
            .FirstOrDefault(c => c.InstanceId == id)?.Name ?? id.ToString();

    // CR 508.1 — passive declares no attackers; active attacks with everything eligible, at the next
    // player in turn order still in the game (each attacker's own options say where it may go).
    // Either way the declaration obeys the prompt's combat fields (engine #3702): a creature that
    // must attack attacks, one that can't attack alone gets company or stays home.
    private DeclareAttackersCommand Attackers(PromptDto prompt, GameStateDto state)
    {
        if (prompt.ProposedAttackers is { } proposal) return new DeclareAttackersCommand(proposal);
        if (Policy == AnswerPolicy.Passive && prompt.AttackOptions is not { Count: > 0 }) return new DeclareAttackersCommand([]);
        if (prompt.EligibleAttackerIds is not { } eligible)
            throw new UnanswerablePromptException(prompt, "attack prompt without EligibleAttackerIds");
        if (eligible.Count == 0) return new DeclareAttackersCommand([]);
        var seat = state.Players.ToList().FindIndex(p => p.Id == prompt.PlayerId);
        var round = Enumerable.Range(1, Math.Max(0, state.Players.Count - 1))
            .Select(i => state.Players[(seat + i) % state.Players.Count])
            .Where(p => p.Id != prompt.PlayerId).ToList();
        var defender = round.FirstOrDefault(p => !p.HasLost) ?? round.FirstOrDefault()
            ?? throw new UnanswerablePromptException(prompt, "no other player in the state to attack");
        IReadOnlyList<Guid> wanted = Policy == AnswerPolicy.Passive ? [] : eligible;
        var declaration = Prompts.CombatChecks.LegalAttack(prompt, defender.Id, wanted)
            ?? throw new UnanswerablePromptException(prompt, "no attack declaration obeys the prompt's combat requirements");
        return new DeclareAttackersCommand(declaration.ToList());
    }

    // CR 509.1 — no blocks, unless the prompt's requirements (all creatures able to block an
    // attacker must) make that illegal: then the fewest blocks the prompt accepts.
    private static DeclareBlockersCommand Blockers(PromptDto prompt) =>
        (prompt.ProposedBlockers ?? Prompts.CombatChecks.LegalBlock(prompt)) is { } blocks
            ? new DeclareBlockersCommand(blocks.ToList())
            : throw new UnanswerablePromptException(prompt, "no block declaration obeys the prompt's combat requirements");

    // CR 103.4 — put exactly BottomCount cards from hand on the bottom.
    private static ChooseCardsToBottomCommand Bottom(PromptDto prompt, GameStateDto state)
    {
        if (prompt.BottomCount is not int count)
            throw new UnanswerablePromptException(prompt, "bottom prompt without BottomCount");
        var hand = state.Players.FirstOrDefault(p => p.Id == prompt.PlayerId)?.Hand.Cards
            ?? throw new UnanswerablePromptException(prompt, "the prompted player is not in the state");
        if (hand.Count < count)
            throw new UnanswerablePromptException(prompt, $"must bottom {count} cards but the hand has {hand.Count}");
        return new ChooseCardsToBottomCommand(hand.Take(count).Select(c => c.InstanceId).ToList());
    }

    private static bool NoTargets(PromptDto prompt) =>
        (prompt.Candidates?.Count ?? 0) + (prompt.PlayerCandidates?.Count ?? 0) + (prompt.StackCandidates?.Count ?? 0) == 0;

    // CR 115.1b / 601.2c: the engine's minimum (engine #4356 TargetsView; one when it sends none),
    // at least one, never more than its maximum. Cards first, then players, then stack objects. An
    // "up to" requirement (minimum 0) is answered with no target every other time (#116), so games
    // reach the "No target" answer and the "draw anyway" half of Yawgmoth's ability.
    private ChooseTargetsCommand Targets(PromptDto prompt)
    {
        var view = prompt.TargetsView;
        if (view is { MinTargets: 0 } && _upToSeen++ % 2 == 0) return new ChooseTargetsCommand([]);
        var offered = (prompt.Candidates ?? []).Select(c => c.InstanceId)
            .Concat((prompt.PlayerCandidates ?? []).Select(p => p.Id))
            .Concat((prompt.StackCandidates ?? []).Select(s => s.Id))
            .Distinct();
        var count = Math.Min(Math.Max(1, view?.MinTargets ?? 1), Math.Max(1, view?.MaxTargets ?? 1));
        return new ChooseTargetsCommand(offered.Take(count).ToList());
    }

    // CR 700.2 — the first mode the engine offers that it says can be chosen.
    private static ChooseModeCommand Mode(PromptDto prompt)
    {
        if (prompt.ModeOptions is not { Count: > 0 } modes)
            throw new UnanswerablePromptException(prompt, "choose-mode prompt without ModeOptions");
        return modes.FirstOrDefault(m => m.IsChoosable) is { } mode
            ? new ChooseModeCommand(mode.Index)
            : throw new UnanswerablePromptException(prompt, "no mode can be chosen: " + string.Join("; ", modes.Select(m => m.UnavailableReason)));
    }

    // CR 603.3b — every trigger exactly once, in the order shown (the engine's default order).
    private static OrderTriggersCommand OrderTriggers(PromptDto prompt) =>
        prompt.TriggerOptions is { } triggers
            ? new OrderTriggersCommand(triggers.Select(t => t.TriggerId).ToList())
            : throw new UnanswerablePromptException(prompt,
                "order-triggers prompt without TriggerOptions, and OrderTriggersCommand must list every trigger");

    // CR 701.20 — keep every peeked card on top, in the order shown.
    private static ChooseScryCommand Scry(PromptDto prompt) =>
        prompt.ScryView is { } view
            ? new ChooseScryCommand([], view.Select(c => c.InstanceId).ToList())
            : throw new UnanswerablePromptException(prompt, "scry prompt without ScryView");

    // CR 701.42 — keep every peeked card on top, in the order shown.
    private static ChooseSurveilCommand Surveil(PromptDto prompt) =>
        prompt.SurveilView is { } view
            ? new ChooseSurveilCommand([], view.Select(c => c.InstanceId).ToList())
            : throw new UnanswerablePromptException(prompt, "surveil prompt without SurveilView");

    // CR 701.15 — decline when allowed ("you may", or nothing eligible); otherwise the first
    // eligible card in reveal order.
    private static ChooseFromRevealedCommand Revealed(PromptDto prompt)
    {
        if (prompt.RevealView is not { } view)
            throw new UnanswerablePromptException(prompt, "reveal prompt without RevealView");
        if (view.Optional || view.EligibleInstanceIds.Count == 0) return new ChooseFromRevealedCommand(null);
        var pick = view.Revealed.FirstOrDefault(c => view.EligibleInstanceIds.Contains(c.InstanceId))?.InstanceId
                   ?? view.EligibleInstanceIds.First();
        return new ChooseFromRevealedCommand(pick);
    }

    private ChoiceCommand Choice(PromptDto prompt)
    {
        if (prompt.ChoiceView is not { } view)
            throw new UnanswerablePromptException(prompt, "choice prompt without ChoiceView");

        if (string.Equals(view.Kind, "YesNo", StringComparison.OrdinalIgnoreCase))
            return new ChoiceCommand(view.Kind, [], YesNo: false);

        // ChoiceOptions lists every option (cards, players, spells, values) with the id the
        // engine accepts back; Candidates only carries the card snapshots.
        if (prompt.ChoiceOptions is not { } options)
            throw new UnanswerablePromptException(prompt, "choice prompt without ChoiceOptions");
        // "Order" ranks every option; everything else picks the first Min of them, except an optional
        // one-card pick (below).
        var needed = string.Equals(view.Kind, "Order", StringComparison.OrdinalIgnoreCase)
            ? options.Count
            : Math.Max(0, view.Min);
        if (Policy != AnswerPolicy.Passive && IsOptionalCardPick(prompt, view, options) && _optionalPicksSeen++ % 2 != 0)
            needed = 1;
        if (needed > options.Count)
            throw new UnanswerablePromptException(prompt,
                $"{view.Kind} needs at least {view.Min} pick(s) but the prompt offers {options.Count} option(s)");
        // Several modes (CR 700.2): ChoiceOptions are the modes in ModeOptions order; skip the
        // ones the engine marks unchoosable.
        IEnumerable<ChoiceOptionDto> offered = options;
        if (prompt.ModeOptions is { } modes && modes.Count == options.Count)
            offered = options.Where((_, i) => modes[i].IsChoosable);
        var pickable = offered.ToList();
        if (needed > pickable.Count)
            throw new UnanswerablePromptException(prompt,
                $"{view.Kind} needs {needed} pick(s) but only {pickable.Count} option(s) can be chosen");
        return new ChoiceCommand(view.Kind, pickable.Take(needed).Select(o => o.Id).ToList());
    }

    // CR 608.2d: "you may" take one card, sent with minimum 0: from outside the game or exile (Karn,
    // the Great Creator −2, the Wishes; engine #4400), or from a hand or graveyard (Arboreal Grazer,
    // Grapple with the Past; engine #5199). Taking nothing every time would leave those paths unplayed
    // (#169). Other minimum-0 choices keep taking nothing.
    private static bool IsOptionalCardPick(PromptDto prompt, ChoiceViewDto view, IReadOnlyList<ChoiceOptionDto> options) =>
        view is { Min: 0, Max: 1 } && options.Count > 0
        && options.All(o => prompt.Candidates?.Any(c => c.InstanceId == o.Id
            && c.Zone is "Sideboard" or "Exile" or "Hand" or "Graveyard") == true);

    // Use the combat judge's suggested division. Spell prompts (CR 601.2d) default to an even split.
    private static ChooseDamageDivisionCommand DamageDivision(PromptDto prompt)
    {
        if (prompt.DamageDivisionView is not { Targets.Count: > 0 } view)
            throw new UnanswerablePromptException(prompt, "damage-division prompt without targets");
        var n = view.Targets.Count;
        var hasSuggestion = view.Targets.All(t => t.SuggestedAmount.HasValue);
        var allocations = view.Targets
            .Select((t, i) => new DamageDivisionAllocationDto(t.TargetId,
                hasSuggestion ? t.SuggestedAmount!.Value : view.TotalDamage / n + (i < view.TotalDamage % n ? 1 : 0)))
            .ToList();
        return new ChooseDamageDivisionCommand(allocations);
    }
}

/// <summary>How a <see cref="SimplePromptAnswerer"/> plays.</summary>
public enum AnswerPolicy
{
    /// <summary>Keep, pass, no attacks, no blocks: the minimal legal answer everywhere.</summary>
    Passive,

    /// <summary>Plays lands, casts the first castable card, attacks with everything eligible;
    /// never blocks; takes a card at every other optional pick from outside the game or exile.
    /// Otherwise as passive.</summary>
    Active,

    /// <summary>As active, and also activates each non-mana ability offered (fetch lands,
    /// sacrifice costs, channel from hand, loyalty abilities) once per step, before playing a
    /// land: to reach a deck's abilities in a census (<c>DeckPromptCensusTests</c>).</summary>
    Thorough,
}

/// <summary>The prompt's shape is unknown, or it lacks what a legal answer needs.</summary>
public sealed class UnanswerablePromptException(PromptDto prompt, string reason)
    : Exception($"Cannot answer prompt [{string.Join("/", prompt.ExpectedKinds)}]: {reason}")
{
    public PromptDto Prompt { get; } = prompt;
    public string Reason { get; } = reason;
}

/// <summary>How often a <see cref="SimplePromptAnswerer"/> has used each way to cast a card and each
/// ability of a card ("Wear // Tear|cast split-right", "Grist, the Hunger Tide|ability 2"), shared
/// across games so a census tries the least-used one first.</summary>
public sealed class AnswerUsage
{
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _waitForFuse = new(StringComparer.Ordinal);

    /// <summary>Cast each half of <paramref name="card"/> once, then keep the halves in hand until it
    /// has been cast fused.</summary>
    public void WaitForFuse(string card) => _waitForFuse.Add(card);

    public bool WaitsForFuse(string card) => _waitForFuse.Contains(card);

    public int Count(string key) => _counts.GetValueOrDefault(key);

    public void Used(string key) => _counts[key] = Count(key) + 1;
}

/// <summary>Names an offered ability by its card and its place in the card's ability list (the
/// snapshot names activated abilities by type, so the index tells them apart).</summary>
public static class AbilityNames
{
    /// <summary>"Grist, the Hunger Tide|ability 2" (1-based), or "...|ability ?" when the
    /// card's snapshot does not list it (a granted ability).</summary>
    public static string Key(GameStateDto state, AbilityRefDto ability)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(ability);
        var card = state.Players.SelectMany(p => new[] { p.Battlefield, p.Hand, p.Graveyard, p.Exile }.SelectMany(z => z.Cards))
            .FirstOrDefault(c => c.InstanceId == ability.PermanentInstanceId);
        if (card is null) return $"?|ability ?";
        var index = card.Abilities.Select((a, i) => (a, i)).FirstOrDefault(x => x.a.Id == ability.AbilityId) is { a: not null } hit ? hit.i + 1 : 0;
        return $"{card.Name}|ability {(index == 0 ? "?" : index.ToString(System.Globalization.CultureInfo.InvariantCulture))}";
    }

    /// <summary>The snapshot's description of the ability, if it lists it.</summary>
    public static string? Description(GameStateDto state, AbilityRefDto ability) =>
        state.Players.SelectMany(p => new[] { p.Battlefield, p.Hand, p.Graveyard, p.Exile }.SelectMany(z => z.Cards))
            .FirstOrDefault(c => c.InstanceId == ability.PermanentInstanceId)?.Abilities.FirstOrDefault(a => a.Id == ability.AbilityId)?.Description;
}
