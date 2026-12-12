using Majik.Client.Presentation.Match;
using Majik.Client.Presentation.Prompts;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;

namespace Majik.Client.Ui.Interaction;

// The in-progress answers the player builds by clicking. Each only accepts ids the prompt
// offered and turns the result into an Intents call; the engine stays the judge of legality.

/// <summary>Choosing targets (CR 601.2c): toggle offered candidates, then confirm at any count from
/// <see cref="Min"/> to <see cref="Max"/> (engine #4356 <c>TargetsView</c>; "up to one" confirms with
/// none, CR 115.1b). A pick beyond <see cref="Max"/> drops the oldest pick, so the client never sends
/// more than the engine takes. With no candidates offered the pick is free and the engine validates.</summary>
public sealed class TargetPick
{
    private readonly List<Guid> _selected = new();

    public TargetPick(TargetsPrompt prompt)
    {
        Prompt = prompt ?? throw new ArgumentNullException(nameof(prompt));
        Candidates = prompt.CandidateIds.ToHashSet();
        Min = Math.Max(0, prompt.MinTargets);
        var max = prompt.MaxTargets ?? int.MaxValue;
        Max = Math.Max(1, IsFree ? max : Math.Min(max, Candidates.Count));
    }

    /// <summary>Fewest targets to confirm (1 when the engine sends no count).</summary>
    public int Min { get; }

    /// <summary>Most targets: the engine's maximum, capped at the candidates offered.</summary>
    public int Max { get; }

    public TargetsPrompt Prompt { get; }

    public IReadOnlySet<Guid> Candidates { get; }

    /// <summary>No candidate list came with the prompt: any id may be tried.</summary>
    public bool IsFree => Candidates.Count == 0;

    public IReadOnlyList<Guid> Selected => _selected;

    public bool CanSelect(Guid id) => id != Guid.Empty && (IsFree || Candidates.Contains(id));

    /// <summary>Select or deselect <paramref name="id"/>; false when it is not offered.</summary>
    public bool Toggle(Guid id)
    {
        if (!CanSelect(id)) return false;
        if (_selected.Remove(id)) return true;
        // At the maximum: the oldest pick gives way (with one target, a new pick replaces it).
        if (_selected.Count >= Max) _selected.RemoveAt(0);
        _selected.Add(id);
        return true;
    }

    public bool CanConfirm => _selected.Count >= Min && _selected.Count <= Max;

    /// <summary>The primary button's words: "No target" (one "up to one" target) or "Choose none"
    /// (more) with nothing chosen and a minimum of 0 (#115's wording: declining is never Cancel);
    /// "Target Goblin Guide" for one; "Confirm 2 targets"; below the minimum "Click a target" /
    /// "Choose 1 more" (disabled).</summary>
    public string PrimaryLabel(Func<Guid, string> nameOf)
    {
        ArgumentNullException.ThrowIfNull(nameOf);
        var n = _selected.Count;
        if (n == 0) return CanConfirm ? (Prompt.MaxTargets == 1 ? NoTarget : ChooseNone) : "Click a target";
        if (n < Min) return $"Choose {Min - n} more";
        return n == 1 ? $"Target {nameOf(_selected[0])}" : $"Confirm {n} targets";
    }

    public const string NoTarget = "No target";
    public const string ChooseNone = "Choose none";

    public GameCommand Command() => Intents.Targets(_selected);
}

/// <summary>Declaring attackers (CR 508.1): click an eligible creature to send it at the defending
/// player (or its first offered defender). When the engine offers a choice of defender (a
/// planeswalker, CR 508.1b; engine #3702 <c>DefenderIds</c>), the creature just sent in is armed:
/// clicking an offered defender redirects it; clicking it again pulls it back. Only creatures and
/// defenders the prompt offers are accepted; the prompt's fields say whether the plan is legal.</summary>
public sealed class AttackPlan
{
    private readonly Dictionary<Guid, Guid> _at = new();
    private readonly List<Guid> _attackers = new();
    private readonly AttackersPrompt _prompt;

    /// <param name="defendingPlayerId">The player under attack unless a creature is redirected.</param>
    public AttackPlan(AttackersPrompt prompt, Guid defendingPlayerId = default)
    {
        _prompt = prompt ?? throw new ArgumentNullException(nameof(prompt));
        Eligible = prompt.EligibleAttackerIds;
        DefendingPlayerId = defendingPlayerId;
        if (prompt.Proposal != null) RestoreProposal();
    }

    public IReadOnlyList<Guid> Eligible { get; }

    public Guid DefendingPlayerId { get; }

    public IReadOnlyList<Guid> Attackers => _attackers;

    /// <summary>The attacker waiting for its defender (only when it has a choice), if any.</summary>
    public Guid? Armed { get; private set; }

    public bool IsAttacking(Guid id) => _attackers.Contains(id);

    /// <summary>What <paramref name="attacker"/> attacks, or null when it is not attacking.</summary>
    public Guid? DefenderOf(Guid attacker) => _at.TryGetValue(attacker, out var d) ? d : null;

    /// <summary>The attackers aimed at <paramref name="defender"/>, in the order sent in.</summary>
    public IReadOnlyList<Guid> AttackersOf(Guid defender) => _attackers.Where(a => _at[a] == defender).ToList();

    /// <summary>The players and planeswalkers <paramref name="attacker"/> may attack.</summary>
    public IReadOnlyList<Guid> DefendersFor(Guid attacker) =>
        _prompt.OptionFor(attacker)?.DefenderIds ?? (DefendingPlayerId == Guid.Empty ? [] : [DefendingPlayerId]);

    /// <summary>Every defender some eligible attacker may attack.</summary>
    public IReadOnlySet<Guid> Defenders => Eligible.SelectMany(DefendersFor).ToHashSet();

    /// <summary>Whether a click on <paramref name="defender"/> would aim the armed attacker at it.</summary>
    public bool CanAim(Guid defender) => Armed is Guid a && DefendersFor(a).Contains(defender);

    private bool HasChoice(Guid attacker) => DefendersFor(attacker).Count > 1;

    private Guid DefaultFor(Guid attacker) => _prompt.OptionFor(attacker) is { } o
        ? Majik.Client.Session.Prompts.CombatChecks.DefaultDefender(o, DefendingPlayerId)
        : DefendingPlayerId;

    /// <summary>A click on one of your creatures: send it in, arm it (to choose its defender), or
    /// pull it back. False when it is not an eligible attacker.</summary>
    public bool Toggle(Guid id)
    {
        if (!Eligible.Contains(id)) return false;
        if (!_attackers.Contains(id))
        {
            _attackers.Add(id);
            _at[id] = DefaultFor(id);
            Armed = HasChoice(id) ? id : null;
            return true;
        }
        if (HasChoice(id) && Armed != id)
        {
            Armed = id;
            return true;
        }
        _attackers.Remove(id);
        _at.Remove(id);
        if (Armed == id) Armed = null;
        return true;
    }

    /// <summary>A click on a player or planeswalker: aim the armed attacker at it. False when
    /// nothing is armed or the armed creature may not attack it.</summary>
    public bool Aim(Guid defender)
    {
        if (!CanAim(defender)) return false;
        _at[Armed!.Value] = defender;
        Armed = null;
        return true;
    }

    public void All()
    {
        foreach (var id in Eligible.Where(e => !_attackers.Contains(e)))
        {
            _attackers.Add(id);
            _at[id] = DefaultFor(id);
        }
        Armed = null;
    }

    public void Clear()
    {
        _attackers.Clear();
        _at.Clear();
        Armed = null;
    }

    public void RestoreProposal()
    {
        if (_prompt.Proposal is not { } proposal) return;
        Clear();
        foreach (var pair in proposal)
        {
            _attackers.Add(pair.AttackerInstanceId);
            _at.Add(pair.AttackerInstanceId, pair.DefenderId);
        }
    }

    /// <summary>The declaration as it stands.</summary>
    public IReadOnlyList<AttackerDeclarationDto> Declarations => _attackers.Select(a => new AttackerDeclarationDto(a, _at[a])).ToList();

    /// <summary>A problem found by the normal editor's precheck (engine #3702).
    /// During review the engine judges edits and returns its specific refusal.</summary>
    public Majik.Client.Session.Prompts.CombatProblem? Problem =>
        _prompt.Proposal != null ? null
            : Majik.Client.Session.Prompts.CombatChecks.Attack(_prompt.Options, _prompt.RequirementsToObey, Declarations);

    /// <summary>The creatures flagged "attacks each combat if able" (CR 508.1d).</summary>
    public bool MustAttack(Guid id) => _prompt.OptionFor(id)?.MustAttack == true;

    /// <summary>Every chosen attacker at its defender.</summary>
    public GameCommand Command() => _attackers.Count == 0 ? Intents.NoAttack() : Intents.Attack(Declarations);

    /// <summary>Every chosen attacker attacks <paramref name="defenderId"/> (the defending player picked for the declaration).</summary>
    public GameCommand Command(Guid defenderId) =>
        _attackers.Count == 0 ? Intents.NoAttack() : Intents.Attack(_attackers, defenderId);
}

/// <summary>Declaring blockers (CR 509.1): click one of your creatures that can block, then the
/// attacker it blocks (only attackers it may legally block, engine #3702 <c>BlockOptions</c>).
/// Clicking an assigned blocker again removes its block.</summary>
public sealed class BlockPlan
{
    private readonly List<BlockerDeclarationDto> _blocks = new();
    private readonly BlockersPrompt _prompt;

    public BlockPlan(BlockersPrompt prompt)
    {
        _prompt = prompt ?? throw new ArgumentNullException(nameof(prompt));
        Eligible = prompt.Blockers;
        Attackers = prompt.AttackerIds;
        if (prompt.Proposal != null) RestoreProposal();
    }

    /// <summary>The creatures that can block something now.</summary>
    public IReadOnlyList<Guid> Eligible { get; }

    public IReadOnlyList<Guid> Attackers { get; }

    /// <summary>Whether the armed blocker may block <paramref name="attacker"/>.</summary>
    public bool CanAssign(Guid attacker) => Armed is Guid b && _prompt.CanBlock(b, attacker);

    /// <summary>The blockers assigned to <paramref name="attacker"/>.</summary>
    public int BlockersOn(Guid attacker) => _blocks.Count(p => p.AttackerInstanceId == attacker);

    /// <summary>A problem found by the normal editor's precheck (engine #3702).
    /// During review the engine judges edits and returns its specific refusal.</summary>
    public Majik.Client.Session.Prompts.CombatProblem? Problem =>
        _prompt.Proposal != null ? null
            : Majik.Client.Session.Prompts.CombatChecks.Block(_prompt.Options, _prompt.Rules, _prompt.RequirementsToObey, _blocks);

    /// <summary>The blocker waiting for its attacker, if any.</summary>
    public Guid? Armed { get; private set; }

    /// <summary>Blocker → attacker, in the order they were assigned.</summary>
    public IReadOnlyList<(Guid Blocker, Guid Attacker)> Blocks =>
        _blocks.Select(p => (p.BlockerInstanceId, p.AttackerInstanceId)).ToList();

    public Guid? AttackerOf(Guid blocker) => _blocks.Find(p => p.BlockerInstanceId == blocker)?.AttackerInstanceId;

    public bool IsBlocked(Guid attacker) => _blocks.Exists(p => p.AttackerInstanceId == attacker);

    /// <summary>Handle a click on a creature. Returns false when the click means nothing here.</summary>
    public bool Click(Guid id)
    {
        if (Eligible.Contains(id))
        {
            if (_blocks.RemoveAll(p => p.BlockerInstanceId == id) > 0)
            {
                Armed = null;
                return true;
            }
            Armed = Armed == id ? null : id;
            return true;
        }
        if (Attackers.Contains(id) && Armed is Guid blocker && _prompt.CanBlock(blocker, id))
        {
            _blocks.Add(new BlockerDeclarationDto(blocker, id));
            Armed = null;
            return true;
        }
        return false;
    }

    public void Clear()
    {
        _blocks.Clear();
        Armed = null;
    }

    public void RestoreProposal()
    {
        if (_prompt.Proposal is not { } proposal) return;
        Clear();
        _blocks.AddRange(proposal);
    }

    /// <summary>Blocker–attacker pairs in assignment order.</summary>
    public GameCommand Command() => Intents.Block(_blocks);
}

/// <summary>Picking between <see cref="Min"/> and <see cref="Max"/> of the offered ids, in click order.
/// With <see cref="Max"/> 1 a new pick replaces the old one.</summary>
public sealed class PickSet
{
    private readonly List<Guid> _picked = new();

    public PickSet(IEnumerable<Guid> eligible, int min, int max)
    {
        Eligible = eligible.ToHashSet();
        Min = Math.Max(0, min);
        Max = Math.Max(Min, max);
    }

    public IReadOnlySet<Guid> Eligible { get; }
    public int Min { get; }
    public int Max { get; }
    public IReadOnlyList<Guid> Picked => _picked;

    public bool IsPicked(Guid id) => _picked.Contains(id);

    public bool Toggle(Guid id)
    {
        if (!Eligible.Contains(id)) return false;
        if (_picked.Remove(id)) return true;
        if (Max == 1) _picked.Clear();
        else if (_picked.Count >= Max) return false;
        _picked.Add(id);
        return true;
    }

    public bool CanConfirm => _picked.Count >= Min && _picked.Count <= Max;
}

/// <summary>A choice of cards that are all in your own hand (a discard, e.g. the cleanup discard
/// down to the maximum hand size, CR 514.1, engine #3714): picked in the hand itself, on the
/// board, rather than in a modal (the design keeps modals for hidden or off-board cards).</summary>
public static class HandPick
{
    public static bool Applies(ChoicePrompt prompt, IEnumerable<Guid> handIds)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        ArgumentNullException.ThrowIfNull(handIds);
        if (prompt.IsYesNo || prompt.IsModes || prompt.IsOrderAll || prompt.Options.Count == 0) return false;
        if (!string.Equals(prompt.Kind, "PickN", StringComparison.OrdinalIgnoreCase) && !string.Equals(prompt.Kind, "PickOne", StringComparison.OrdinalIgnoreCase)) return false;
        var hand = handIds.ToHashSet();
        return prompt.Options.All(o => o.Kind == "Card" && hand.Contains(o.Id));
    }

    /// <summary>The word on a picked card's tag: "Discard" when the engine's label says so, else "Chosen".</summary>
    public static string Verb(ChoicePrompt prompt) =>
        prompt?.Label is { } l && l.StartsWith("Discard", StringComparison.OrdinalIgnoreCase) ? "Discard" : "Chosen";
}

/// <summary>Two piles: scry (top / bottom, CR 701.20), surveil (top / graveyard, CR 701.42), or
/// split into piles. Pile one keeps its order (first = new top of library).</summary>
public sealed class PileSort
{
    private readonly List<Guid> _one;
    private readonly List<Guid> _two = new();

    public PileSort(IEnumerable<Guid> ids, int startInPileOne = int.MaxValue)
    {
        var all = ids.ToList();
        _one = all.Take(startInPileOne).ToList();
        _two.AddRange(all.Skip(startInPileOne));
    }

    public IReadOnlyList<Guid> PileOne => _one;
    public IReadOnlyList<Guid> PileTwo => _two;

    public bool InPileOne(Guid id) => _one.Contains(id);

    public bool Move(Guid id)
    {
        if (_one.Remove(id)) { _two.Add(id); return true; }
        if (_two.Remove(id)) { _one.Add(id); return true; }
        return false;
    }

    /// <summary>Move a pile-one card one place earlier (towards the top).</summary>
    public bool Earlier(Guid id)
    {
        var i = _one.IndexOf(id);
        if (i <= 0) return false;
        (_one[i - 1], _one[i]) = (_one[i], _one[i - 1]);
        return true;
    }

    public GameCommand Scry() => Intents.Scry(_two, _one);

    public GameCommand Surveil() => Intents.Surveil(_two, _one);

    /// <summary>SplitIntoPiles: the picked subset is pile one (the rest is pile two).</summary>
    public GameCommand Split(ChoicePrompt prompt) => Intents.Choose(prompt, _one);
}

/// <summary>Order every item (trigger order, CR 603.3b; choice kind Order).</summary>
public sealed class OrderList
{
    private readonly List<Guid> _items;

    public OrderList(IEnumerable<Guid> items) => _items = items.ToList();

    public IReadOnlyList<Guid> Items => _items;

    public bool MoveUp(int index)
    {
        if (index <= 0 || index >= _items.Count) return false;
        (_items[index - 1], _items[index]) = (_items[index], _items[index - 1]);
        return true;
    }

    public bool MoveDown(int index) => MoveUp(index + 1);
}

/// <summary>Edit a damage division within the engine's offered minimums and total.</summary>
public sealed class DamageSplit
{
    private readonly int[] _amounts;

    public DamageSplit(DamageDivisionPrompt prompt)
    {
        Prompt = prompt ?? throw new ArgumentNullException(nameof(prompt));
        _amounts = prompt.Targets.Select(t => Math.Max(t.SuggestedAmount ?? t.MinimumAmount, t.MinimumAmount)).ToArray();
        var withoutSuggestion = prompt.Targets.Count(t => t.SuggestedAmount is null);
        if (withoutSuggestion == 0) return;

        // Older prompts leave the starting split to the client. Share the unassigned damage evenly.
        var unassigned = (int)Math.Max(Remaining, 0);
        var share = unassigned / withoutSuggestion;
        var remainder = unassigned % withoutSuggestion;
        for (var i = 0; i < _amounts.Length; i++)
            if (prompt.Targets[i].SuggestedAmount is null)
                _amounts[i] += share + (remainder-- > 0 ? 1 : 0);
    }

    public DamageDivisionPrompt Prompt { get; }
    public IReadOnlyList<int> Amounts => _amounts;
    public int Total => Prompt.TotalDamage;
    public long Assigned => _amounts.Sum(amount => (long)amount);
    public long Remaining => Total - Assigned;

    public bool CanIncrease(int i) => i >= 0 && i < _amounts.Length && Remaining > 0;

    public bool CanDecrease(int i) => i >= 0 && i < _amounts.Length && _amounts[i] > Prompt.Targets[i].MinimumAmount;

    public bool Increase(int i)
    {
        if (!CanIncrease(i)) return false;
        _amounts[i]++;
        return true;
    }

    public bool Decrease(int i)
    {
        if (!CanDecrease(i)) return false;
        _amounts[i]--;
        return true;
    }

    public bool TrySetAmount(int index, int amount)
    {
        if (index < 0 || index >= _amounts.Length || amount < Prompt.Targets[index].MinimumAmount || amount > Total) return false;
        _amounts[index] = amount;
        return true;
    }

    public bool CanConfirm => _amounts.Length > 0 && Remaining == 0;

    public GameCommand Command() =>
        Intents.DivideDamage(Prompt.Targets.Select((t, i) => new DamageDivisionAllocationDto(t.TargetId, _amounts[i])));
}

/// <summary>A number between <see cref="Min"/> and an optional <see cref="Max"/> (X, CR 107.3).</summary>
public sealed class NumberEntry
{
    public NumberEntry(int min, int? max, int? start = null)
    {
        Min = min;
        Max = max is int m && m >= min ? m : null;
        Value = Math.Clamp(start ?? min, Min, Max ?? int.MaxValue);
    }

    public int Min { get; }
    public int? Max { get; }
    public int Value { get; private set; }

    public void Set(int value) => Value = Math.Clamp(value, Min, Max ?? int.MaxValue);
    public void Increase() => Set(Value + 1);
    public void Decrease() => Set(Value - 1);
}
