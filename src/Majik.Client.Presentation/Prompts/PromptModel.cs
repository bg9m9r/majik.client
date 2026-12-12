using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;

namespace Majik.Client.Presentation.Prompts;

/// <summary>
/// A <see cref="PromptDto"/> classified into the closed set of prompts the match screen handles
/// (spec, "Prompt models"). Each model exposes only what its UI needs, taken verbatim from the
/// DTO: no legality is decided here. <see cref="Raw"/> is always the prompt as the engine sent it.
/// </summary>
public abstract record PromptModel(PromptDto Raw)
{
    /// <summary>The seat being asked.</summary>
    public Guid PlayerId => Raw.PlayerId;

    /// <summary>One line for the prompt bar: what is being asked.</summary>
    public abstract string Text { get; }

    /// <summary>A pick is required but the engine offered nothing to pick (an engine defect,
    /// spec "Prompt models"). The UI shows the prompt, offers concede and logs it; it must
    /// never be a dead end.</summary>
    public virtual bool IsEmptyRequired => false;

    /// <summary>CR 601.2: a cast is in progress and the engine lets the player take it back at this
    /// step (targets, modes, X, a cost choice, payment): the card returns to hand.</summary>
    public bool CanCancelCast => Raw.ExpectedKinds?.Contains("CancelCastCommand") == true;

    /// <summary>CR 732.1: why the player's last action was reversed (e.g. a cast that found no legal
    /// target), sent once on their next prompt. Null when there is nothing to tell.</summary>
    public string? Notice => Raw.Notice;
}

/// <summary>Priority (CR 117): pass, or one of the actions the engine listed.</summary>
/// <param name="PlayableLandIds">Hand cards the engine says may be played as a land now.</param>
/// <param name="CastableCardIds">Cards the engine says may be cast now. A listed cast can
/// still be refused (targets are not prechecked); the rejection is shown.</param>
/// <param name="Abilities">Abilities the engine says may be activated now.</param>
/// <param name="HasActionList">False when the engine sent no <see cref="LegalActionsDto"/>
/// (then the lists are empty and only Pass is offered).</param>
/// <param name="CastOptions">CR 601.2b / 118.9: every way the engine lets each castable card be
/// cast now (printed cost, flashback, a pitch cost, a cast from exile), in the engine's order,
/// with the engine's labels. Empty from an engine that sends none (then a cast is from hand).</param>
/// <param name="Unavailable">#114 (engine <c>LegalActionsDto.UnavailableAbilities</c>): the activated
/// and loyalty abilities of your permanents the engine does not offer now, each with its reason, for
/// the ability menu to grey out. Null from an engine that sends none. Display only.</param>
public sealed record PriorityPrompt(PromptDto Raw,
    IReadOnlyList<Guid> PlayableLandIds,
    IReadOnlyList<Guid> CastableCardIds,
    IReadOnlyList<AbilityRefDto> Abilities,
    bool HasActionList,
    IReadOnlyList<CastOptionDto>? CastOptions = null,
    IReadOnlyList<UnavailableAbilityDto>? Unavailable = null) : PromptModel(Raw)
{
    /// <summary>The ways to cast one card, in the engine's order.</summary>
    public IReadOnlyList<CastOptionDto> OptionsFor(Guid cardInstanceId) =>
        (CastOptions ?? []).Where(o => o.CardInstanceId == cardInstanceId).ToList();

    /// <summary>Castable cards that the engine lets be cast from <paramref name="zone"/>
    /// (<c>"Graveyard"</c> or <c>"Exile"</c>), each once, in the engine's order.</summary>
    public IReadOnlyList<Guid> CastableFrom(string zone) =>
        (CastOptions ?? []).Where(o => o.Zone == zone && CastableCardIds.Contains(o.CardInstanceId))
            .Select(o => o.CardInstanceId).Distinct().ToList();

    public override string Text => PlayableLandIds.Count + CastableCardIds.Count + Abilities.Count == 0
        ? "Pass priority"
        : "Play, cast or activate - or pass";

    /// <summary>The activatable abilities of one permanent, in the engine's order.</summary>
    public IReadOnlyList<AbilityRefDto> AbilitiesOf(Guid permanentInstanceId) =>
        Abilities.Where(a => a.PermanentInstanceId == permanentInstanceId).ToList();

    /// <summary>The abilities of one permanent the engine says can't be activated now, with reasons
    /// (null from an engine that sends no such list).</summary>
    public IReadOnlyList<UnavailableAbilityDto>? UnavailableOf(Guid permanentInstanceId) =>
        Unavailable?.Where(a => a.PermanentInstanceId == permanentInstanceId).ToList();
}

/// <summary>Keep or mulligan the opening hand (CR 103.5).</summary>
public sealed record MulliganPrompt(PromptDto Raw) : PromptModel(Raw)
{
    public override string Text => "Keep this hand or mulligan?";
}

/// <summary>Put <paramref name="Count"/> hand cards on the bottom (CR 103.4, London mulligan).</summary>
public sealed record BottomCardsPrompt(PromptDto Raw, int Count) : PromptModel(Raw)
{
    public override string Text => Count == 1 ? "Put 1 card on the bottom of your library" : $"Put {Count} cards on the bottom of your library";
}

/// <summary>Choose targets (CR 601.2c / 602.2b) among the cards, players and spells offered.</summary>
public sealed record TargetsPrompt(PromptDto Raw,
    string? Label,
    IReadOnlyList<CardSnapshotDto> Cards,
    IReadOnlyList<PlayerCandidateDto> Players,
    IReadOnlyList<StackCandidateDto> Spells) : PromptModel(Raw)
{
    /// <summary>Every offered target id (cards, then players, then spells).</summary>
    public IReadOnlyList<Guid> CandidateIds { get; } =
        Cards.Select(c => c.InstanceId).Concat(Players.Select(p => p.Id)).Concat(Spells.Select(s => s.Id)).ToList();

    /// <summary>Fewest targets a legal answer names (engine #4356, <c>TargetsView.MinTargets</c>): 0 for
    /// "up to N" and "any number of" (CR 115.1b). 1 when the engine sends no view.</summary>
    public int MinTargets => Raw.TargetsView?.MinTargets ?? 1;

    /// <summary>Most targets a legal answer names, as the engine sends it (may be
    /// <see cref="int.MaxValue"/> for "any number of"); null when it sends no view.</summary>
    public int? MaxTargets => Raw.TargetsView?.MaxTargets;

    /// <summary>"Target 2 of 2" when the spell or ability has several target requirements (asked one
    /// at a time, in printed order, CR 601.2c), else null.</summary>
    public string? Step => Raw.TargetsView is { RequirementCount: > 1 } v ? $"Target {v.RequirementIndex + 1} of {v.RequirementCount}" : null;

    /// <summary>How many targets the view allows, in words: "Choose a target", "Choose up to one
    /// target", "Choose 2 targets", "Choose 1 to 3 targets", "Choose any number of targets".</summary>
    public string CountWords => Raw.TargetsView is not { } v ? "Choose targets"
        : (v.MinTargets, v.MaxTargets) switch
        {
            (_, int.MaxValue) => v.MinTargets == 0 ? "Choose any number of targets" : $"Choose {v.MinTargets} or more targets",
            (1, 1) => "Choose a target",
            (0, 1) => "Choose up to one target",
            (0, var max) => $"Choose up to {max} targets",
            var (min, max) when min == max => $"Choose {min} targets",
            var (min, max) => $"Choose {min} to {max} targets",
        };

    /// <summary>Without a view, the old words ("Choose targets: any target"). With one, the label when it
    /// states the requirement ("Choose up to one target creature"), else the count words and the label;
    /// prefixed by <see cref="Step"/> when there are several requirements.</summary>
    public override string Text
    {
        get
        {
            if (Raw.TargetsView is null) return string.IsNullOrWhiteSpace(Label) ? "Choose targets" : $"Choose targets: {Label}";
            var label = Label?.Trim() ?? "";
            // "Yawgmoth, Thran Physician: up to one target creature": the source, then the requirement.
            var colon = label.IndexOf(": ", StringComparison.Ordinal);
            var (source, requirement) = colon > 0 ? (label[..colon], label[(colon + 2)..]) : ((string?)null, label);
            var body = label.Length == 0 ? CountWords
                : requirement.Contains("target", StringComparison.OrdinalIgnoreCase)
                    ? source is null ? "Choose " + Lower(requirement) : $"{source}: choose {Lower(requirement)}"
                : $"{CountWords}: {label}";
            return Step is { } step ? $"{step} · {body}" : body;
        }
    }

    // "Up to one target creature" → "up to one target creature"; a name ("Goblin Guide ...") keeps its capital.
    private static string Lower(string s) =>
        s.Length > 1 && char.IsUpper(s[0]) && char.IsLower(s[1]) && s.Split(' ')[0] is "Up" or "Any" or "Target" or "Another" or "One" or "Two" or "Three"
            ? char.ToLowerInvariant(s[0]) + s[1..] : s;

    /// <summary>A required pick with nothing offered; an "up to" requirement with no candidate is
    /// answered with no target.</summary>
    public override bool IsEmptyRequired => CandidateIds.Count == 0 && MinTargets > 0;
}

/// <summary>Announce X (CR 107.3). <paramref name="Max"/> is the engine's affordability hint and may be null.</summary>
public sealed record ChooseXPrompt(PromptDto Raw, int Min, int? Max) : PromptModel(Raw)
{
    public override string Text => Max is int max ? $"Choose X ({Min}-{max})" : $"Choose X (at least {Min})";
}

/// <summary>Choose a mode (CR 700.2), answered with <c>ChooseModeCommand(Index)</c>.</summary>
public sealed record ModePrompt(PromptDto Raw, IReadOnlyList<ModeOptionDto> Modes, int MinModes, int MaxModes) : PromptModel(Raw)
{
    public override string Text => "Choose a mode";

    public override bool IsEmptyRequired => Modes.Count == 0;
}

/// <summary>Pay a mana cost: auto-pay, or choose sources; cancel when the engine allows it.</summary>
public sealed record PayManaPrompt(PromptDto Raw, bool CanCancel) : PromptModel(Raw)
{
    public override string Text => Heading ?? "Pay mana";

    private ManaPaymentViewDto? Payment => Raw.ManaPayment;

    /// <summary>"Pay {1}{R} for Lightning Bolt" (CR 601.2g-h), or null without a payment view.</summary>
    public string? Heading => Payment is { } p ? $"Pay {p.TotalCost} for {p.SourceName}" : null;

    /// <summary>"Remaining: {R}" once part of the cost is covered; null before (the heading says it all).</summary>
    public string? Remaining => Payment is { } p && p.RemainingCost != p.TotalCost
        ? p.RemainingCost == "{0}" ? "Nothing left to pay" : $"Remaining: {p.RemainingCost}"
        : null;

    /// <summary>Whether "Pay automatically" pays the cost (the engine says; true without a view).</summary>
    public bool CanAutoPay => Payment?.AutoPayAvailable ?? true;

    /// <summary>CR 107.4f: the cost's Phyrexian pips ("{B/P}"), each paid with mana or 2 life (engine #4042).</summary>
    public IReadOnlyList<string> PhyrexianPips => Payment?.PhyrexianPips ?? [];

    /// <summary>The payer's life total, sent with Phyrexian pips (CR 119.4).</summary>
    public int? LifeTotal => Payment?.LifeTotal;

    /// <summary>What is being paid for: the stack entry it will have, and its card.</summary>
    public (Guid? StackEntryId, Guid SourceCardId)? PaysFor => Payment is { } p ? (p.StackEntryId, p.SourceCardId) : null;
}

/// <summary>Order simultaneous triggers (CR 603.3b); <paramref name="Triggers"/> is the engine's default order.</summary>
public sealed record OrderTriggersPrompt(PromptDto Raw, IReadOnlyList<TriggerOptionDto> Triggers) : PromptModel(Raw)
{
    public override string Text => "Order your triggered abilities (first = put on the stack first)";

    public override bool IsEmptyRequired => Triggers.Count == 0;
}

/// <summary>Declare attackers (CR 508.1) from the creatures the engine says can attack.</summary>
public sealed record AttackersPrompt(PromptDto Raw, IReadOnlyList<Guid> EligibleAttackerIds) : PromptModel(Raw)
{
    public override string Text => EligibleAttackerIds.Count == 0 ? "No creature can attack" : "Declare attackers";

    public IReadOnlyList<AttackerDeclarationDto>? Proposal => Raw.ProposedAttackers;

    /// <summary>Engine #3702 (CR 508.1): per attacker, what it may attack (players and
    /// planeswalkers), whether it must attack and whether it can't attack alone. Null from an
    /// engine that sends none (then every attacker attacks the defending player the prompt's controller names).</summary>
    public IReadOnlyList<AttackOptionDto>? Options => Raw.AttackOptions;

    /// <summary>CR 508.1d: how many must-attack creatures a legal declaration attacks with.</summary>
    public int? RequirementsToObey => Raw.RequirementsToObey;

    /// <summary>The option for one attacker, or null.</summary>
    public AttackOptionDto? OptionFor(Guid attackerId) => Options?.FirstOrDefault(o => o.AttackerId == attackerId);
}

/// <summary>Declare blockers (CR 509.1) for the attacking creatures.</summary>
public sealed record BlockersPrompt(PromptDto Raw, IReadOnlyList<Guid> AttackerIds, IReadOnlyList<Guid> EligibleBlockerIds) : PromptModel(Raw)
{
    public override string Text => Blockers.Count == 0 ? "No creature can block" : "Declare blockers";

    public IReadOnlyList<BlockerDeclarationDto>? Proposal => Raw.ProposedBlockers;

    /// <summary>Engine #3702 (CR 509.1a-b): per blocker that can block something, the attackers it
    /// may legally block. A client draws blocks only from these. Null from an older engine.</summary>
    public IReadOnlyList<BlockOptionDto>? Options => Raw.BlockOptions;

    /// <summary>Per attacker: the fewest blockers it needs if blocked, and whether all creatures able
    /// to block it must (CR 509.1b-c). Empty when the engine sends none.</summary>
    public IReadOnlyList<AttackerBlockRuleDto> Rules => Raw.AttackerBlockRules ?? [];

    /// <summary>CR 509.1c: how many blockers a legal declaration puts on must-be-blocked attackers.</summary>
    public int? RequirementsToObey => Raw.RequirementsToObey;

    /// <summary>The creatures that can block now: those with a block option, else (an older
    /// engine) every eligible blocker.</summary>
    public IReadOnlyList<Guid> Blockers => Options?.Select(o => o.BlockerId).ToList() ?? EligibleBlockerIds;

    /// <summary>Whether <paramref name="blocker"/> may block <paramref name="attacker"/>.</summary>
    public bool CanBlock(Guid blocker, Guid attacker) => Options is { } options
        ? options.Any(o => o.BlockerId == blocker && o.AttackerIds.Contains(attacker))
        : EligibleBlockerIds.Contains(blocker) && AttackerIds.Contains(attacker);

    /// <summary>The rule for one attacker, or null.</summary>
    public AttackerBlockRuleDto? RuleFor(Guid attackerId) => Rules.FirstOrDefault(r => r.AttackerId == attackerId);
}

/// <summary>Scry (CR 701.20): each card to the top (in order) or the bottom.</summary>
public sealed record ScryPrompt(PromptDto Raw, IReadOnlyList<CardSnapshotDto> Cards) : PromptModel(Raw)
{
    public override string Text => $"Scry {Cards.Count}";
}

/// <summary>Surveil (CR 701.42): each card to the top (in order) or the graveyard.</summary>
public sealed record SurveilPrompt(PromptDto Raw, IReadOnlyList<CardSnapshotDto> Cards) : PromptModel(Raw)
{
    public override string Text => $"Surveil {Cards.Count}";
}

/// <summary>Pick one of <paramref name="Candidates"/> from your library (CR 701.19), or nothing where
/// <see cref="LibraryPickPrompt.CanDecline"/>.</summary>
/// <param name="Library">The whole library in order (CR 701.19a), for display.</param>
public sealed record LibraryPickPrompt(PromptDto Raw, string? Label,
    IReadOnlyList<CardSnapshotDto> Candidates, IReadOnlyList<CardSnapshotDto> Library) : PromptModel(Raw)
{
    public override string Text => string.IsNullOrWhiteSpace(Label) ? "Search your library" : Label;

    /// <summary>The engine accepts a decline (null pick): not where a card must be taken (engine
    /// #5199, minimum 1; CR 608.2d), unless there is none to take.</summary>
    public bool CanDecline => Candidates.Count == 0 || Raw.ChoiceView?.Min is not > 0;
}

/// <summary>Choose from revealed cards; decline is allowed when <paramref name="Optional"/> or nothing is eligible.</summary>
public sealed record RevealPrompt(PromptDto Raw, string Label, IReadOnlyList<CardSnapshotDto> Revealed,
    IReadOnlySet<Guid> EligibleIds, bool Optional) : PromptModel(Raw)
{
    /// <summary>The engine accepts a decline (null pick).</summary>
    public bool CanDecline => Optional || EligibleIds.Count == 0;

    public override string Text => string.IsNullOrWhiteSpace(Label) ? "Choose a revealed card" : Label;
}

/// <summary>A yes/no question.</summary>
public sealed record YesNoPrompt(PromptDto Raw, string Question, string YesLabel, string NoLabel, string? SourceCardName) : PromptModel(Raw)
{
    public override string Text => SourceCardName is { Length: > 0 } source ? $"{source}: {Question}" : Question;
}

/// <summary>A generic declarative choice (<c>ChoiceCommand</c>).</summary>
/// <param name="Kind">Echoed back in the command: PickOne, PickN, OrderedPickN, Order, SplitIntoPiles, YesNo, …</param>
/// <param name="Min">Fewest options to pick.</param>
/// <param name="Max">Most options to pick.</param>
/// <param name="Options">Every option with the id the engine accepts back.</param>
/// <param name="Cards">Snapshots of the card options, for display.</param>
public sealed record ChoicePrompt(PromptDto Raw, string Kind, int Min, int Max, string? Label,
    IReadOnlyList<ChoiceOptionDto> Options, IReadOnlyList<CardSnapshotDto> Cards) : PromptModel(Raw)
{
    /// <summary>A yes/no choice (answered with the YesNo flag, no picks).</summary>
    public bool IsYesNo => string.Equals(Kind, "YesNo", StringComparison.OrdinalIgnoreCase);

    /// <summary>Every option must be listed, in the chosen order.</summary>
    public bool IsOrderAll => string.Equals(Kind, "Order", StringComparison.OrdinalIgnoreCase);

    /// <summary>The printed modes when this choice picks modes of a modal spell (CR 700.2: "choose
    /// two", "choose one or both", "choose one or more"); each is also an <see cref="Options"/>
    /// entry, in the same order. Empty for any other choice.</summary>
    public IReadOnlyList<ModeOptionDto> Modes { get; init; } = [];

    /// <summary>Picks several modes of a modal spell.</summary>
    public bool IsModes => Modes.Count > 0;

    /// <summary>Why the option cannot be picked (CR 700.2: a mode the engine marks unchoosable,
    /// matched by position), or null when it can.</summary>
    public string? Unavailable(Guid optionId)
    {
        if (Modes.Count != Options.Count) return null;
        for (var i = 0; i < Options.Count; i++)
            if (Options[i].Id == optionId)
                return Modes[i].IsChoosable ? null : Modes[i].UnavailableReason ?? "This mode can't be chosen now.";
        return null;
    }

    public override string Text => IsModes ? ModeWords(Min, Max, Options.Count)
        : !string.IsNullOrWhiteSpace(Label) ? Label
        : IsYesNo ? "Choose yes or no"
        : Min == Max ? $"Choose {Min}" : $"Choose {Min}-{Max}";

    private static readonly string[] Numbers = ["zero", "one", "two", "three", "four", "five", "six"];

    private static string Word(int n) => n >= 0 && n < Numbers.Length ? Numbers[n] : n.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The printed pick words: "Choose two", "Choose one or both", "Choose one or more",
    /// else "Choose one to three".</summary>
    public static string ModeWords(int min, int max, int count) =>
        min == max ? $"Choose {Word(min)}"
        : min == 1 && max == 2 && count == 2 ? "Choose one or both"
        : min == 1 && max >= count ? "Choose one or more"
        : $"Choose {Word(min)} to {Word(max)}";

    public override bool IsEmptyRequired => !IsYesNo && (IsOrderAll ? Options.Count == 0 : Min > Options.Count);
}

/// <summary>A recipient with the lower bound and optional starting amount offered by the engine.</summary>
public sealed record DamageDivisionTarget(Guid TargetId, string Name, int MinimumAmount, int? SuggestedAmount = null);

/// <summary>Divide spell or combat damage among the offered recipients (CR 601.2d, 510.1).</summary>
public sealed record DamageDivisionPrompt(PromptDto Raw, string SourceCardName, int TotalDamage,
    IReadOnlyList<DamageDivisionTarget> Targets) : PromptModel(Raw)
{
    public override string Text => string.IsNullOrWhiteSpace(Raw.Label)
        ? $"{SourceCardName}: divide {TotalDamage} damage"
        : Raw.Label;

    public override bool IsEmptyRequired => Targets.Count == 0;
}

/// <summary>A prompt no other model matches, or one missing the data its model needs. The UI
/// shows the expected kinds, offers concede and logs the prompt as a defect.</summary>
public sealed record UnknownPrompt(PromptDto Raw, string Reason) : PromptModel(Raw)
{
    public override string Text => $"Unrecognised prompt ({string.Join(", ", Raw.ExpectedKinds)})";
}
