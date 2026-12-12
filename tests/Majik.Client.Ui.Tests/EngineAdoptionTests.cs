using Majik.Client.Presentation.Cards;
using Majik.Client.Presentation.Match;
using Majik.Client.Presentation.Prompts;
using Majik.Client.Session.Prompts;
using Majik.Client.Ui.Board;
using Majik.Client.Ui.Interaction;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;

namespace Majik.Client.Ui.Tests;

/// <summary>#42: engine 7e1d2709 — legal combat declarations (#3702), hand and graveyard abilities
/// (#3716), the cleanup discard (#3714), unknown cast option kinds (#3732).</summary>
public class EngineAdoptionTests
{
    private static readonly Guid Opp = Make.Bot;

    private static AttackersPrompt Attack(int? requirements, params AttackOptionDto[] options) =>
        (AttackersPrompt)PromptClassifier.Classify(Make.Dto(nameof(DeclareAttackersCommand)) with
        {
            EligibleAttackerIds = options.Select(o => o.AttackerId).ToList(),
            AttackOptions = options,
            RequirementsToObey = requirements,
        });

    private static BlockersPrompt Block(IReadOnlyList<Guid> attackers, int? requirements, BlockOptionDto[] options, params AttackerBlockRuleDto[] rules) =>
        (BlockersPrompt)PromptClassifier.Classify(Make.Dto(nameof(DeclareBlockersCommand)) with
        {
            AttackerIds = attackers,
            EligibleBlockerIds = options.Select(o => o.BlockerId).Append(Guid.NewGuid()).ToList(),
            BlockOptions = options,
            AttackerBlockRules = rules,
            RequirementsToObey = requirements,
        });

    // ── Attacks ───────────────────────────────────────────────────────────

    [Fact]
    public void MustAttack_KeepsNoAttacksIllegal_UntilItAttacks()
    {
        var juggernaut = Guid.NewGuid();
        var plan = new AttackPlan(Attack(1, new AttackOptionDto(juggernaut, [Opp], MustAttack: true, CantAttackAlone: false)), Opp);
        plan.Problem.Should().Be(new CombatProblem(CombatProblemKind.MustAttack, juggernaut));
        plan.MustAttack(juggernaut).Should().BeTrue();
        plan.Toggle(juggernaut).Should().BeTrue();
        plan.Problem.Should().BeNull();
        plan.Command().Should().BeOfType<DeclareAttackersCommand>().Which.Attackers.Should().Equal(new AttackerDeclarationDto(juggernaut, Opp));
    }

    [Fact]
    public void CantAttackAlone_NeedsCompany()
    {
        var flunkies = Guid.NewGuid();
        var bears = Guid.NewGuid();
        var plan = new AttackPlan(Attack(0, new AttackOptionDto(flunkies, [Opp], false, CantAttackAlone: true),
            new AttackOptionDto(bears, [Opp], false, false)), Opp);
        plan.Problem.Should().BeNull("not attacking is legal");
        plan.Toggle(flunkies);
        plan.Problem!.Kind.Should().Be(CombatProblemKind.CantAttackAlone);
        CombatCopy.Reason(plan.Problem, _ => "Mogg Flunkies").Should().Be("Mogg Flunkies can't attack alone.");
        plan.Toggle(bears);
        plan.Problem.Should().BeNull();
    }

    [Fact]
    public void APlaneswalkerDefender_ArmsTheAttacker_AndAClickAimsIt()
    {
        // CR 508.1b: DefenderIds lists the player and the planeswalker.
        var walker = Guid.NewGuid();
        var spear = Guid.NewGuid();
        var plan = new AttackPlan(Attack(0, new AttackOptionDto(spear, [Opp, walker], false, false)), Opp);
        plan.Toggle(spear).Should().BeTrue();
        plan.DefenderOf(spear).Should().Be(Opp, "the player by default");
        plan.Armed.Should().Be(spear);
        plan.CanAim(walker).Should().BeTrue();
        plan.Aim(walker).Should().BeTrue();
        plan.Armed.Should().BeNull();
        plan.AttackersOf(walker).Should().Equal(spear);
        plan.Command().Should().BeOfType<DeclareAttackersCommand>().Which.Attackers.Should().Equal(new AttackerDeclarationDto(spear, walker));
        // A second click arms it again (to re-aim); a third pulls it back.
        plan.Toggle(spear);
        plan.Armed.Should().Be(spear);
        plan.Toggle(spear);
        plan.IsAttacking(spear).Should().BeFalse();
        plan.Aim(walker).Should().BeFalse("nothing is armed");
    }

    [Fact]
    public void OnlyOneDefender_ClicksToggleAsBefore()
    {
        var spear = Guid.NewGuid();
        var plan = new AttackPlan(Attack(0, new AttackOptionDto(spear, [Opp], false, false)), Opp);
        plan.Toggle(spear);
        plan.Armed.Should().BeNull();
        plan.Toggle(spear);
        plan.IsAttacking(spear).Should().BeFalse();
    }

    [Fact]
    public void AnOlderEngine_WithoutOptions_ChecksNothing()
    {
        var a = Guid.NewGuid();
        var prompt = (AttackersPrompt)PromptClassifier.Classify(Make.Dto(nameof(DeclareAttackersCommand)) with { EligibleAttackerIds = [a] });
        var plan = new AttackPlan(prompt, Opp);
        plan.Toggle(a);
        plan.Problem.Should().BeNull();
        plan.DefenderOf(a).Should().Be(Opp);
    }

    // ── Blocks ────────────────────────────────────────────────────────────

    [Fact]
    public void DeclarationReview_PreservesOrderedPairsWhenASeparateBlockerIsEdited()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var multi = Guid.NewGuid();
        var other = Guid.NewGuid();
        BlockerDeclarationDto[] proposal = [new(multi, second), new(other, second), new(multi, first)];
        var raw = Make.Dto(nameof(DeclareBlockersCommand)) with
        {
            AttackerIds = [first, second],
            EligibleBlockerIds = [multi, other],
            BlockOptions = [new(multi, [first, second], false, MaxAttackers: 2), new(other, [first, second], false)],
            ProposedBlockers = proposal,
            Notice = "CR 509.1f: the cost was not paid.",
        };
        var plan = new BlockPlan(Assert.IsType<BlockersPrompt>(PromptClassifier.Classify(raw)));
        Assert.IsType<DeclareBlockersCommand>(plan.Command()).Blockers.Should().Equal(proposal);
        plan.Click(other).Should().BeTrue();
        plan.Click(other).Should().BeTrue();
        plan.Click(first).Should().BeTrue();
        Assert.IsType<DeclareBlockersCommand>(plan.Command()).Blockers.Should().Equal(proposal[0], proposal[2], new(other, first));
    }

    [Fact]
    public void Blocks_ComeOnlyFromBlockOptions()
    {
        // Serra Angel flies: Grizzly Bears may block only the Neonate (engine #3702).
        var angel = Guid.NewGuid();
        var neonate = Guid.NewGuid();
        var bears = Guid.NewGuid();
        var prompt = Block([angel, neonate], 0, [new BlockOptionDto(bears, [neonate], false)]);
        prompt.Blockers.Should().Equal(bears);
        var plan = new BlockPlan(prompt);
        plan.Click(bears).Should().BeTrue();
        plan.CanAssign(angel).Should().BeFalse();
        plan.Click(angel).Should().BeFalse("the Bears cannot block a flier");
        plan.Click(neonate).Should().BeTrue();
        plan.Blocks.Should().Equal((bears, neonate));
    }

    [Fact]
    public void Menace_NeedsTwoBlockers()
    {
        var neonate = Guid.NewGuid();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var plan = new BlockPlan(Block([neonate], 0, [new BlockOptionDto(a, [neonate], false), new BlockOptionDto(b, [neonate], false)],
            new AttackerBlockRuleDto(neonate, 2, false)));
        plan.Click(a);
        plan.Click(neonate);
        plan.Problem.Should().Be(new CombatProblem(CombatProblemKind.TooFewBlockers, neonate, 2));
        CombatCopy.Reason(plan.Problem!, _ => "Insolent Neonate").Should().Contain("2 or more");
        plan.Click(b);
        plan.Click(neonate);
        plan.Problem.Should().BeNull();
        CombatCopy.BlockRuleTag(2, false).Should().Be("2+ blockers");
        CombatCopy.MarksAttacker("2+ blockers").Should().BeTrue();
        CombatCopy.MarksAttacker("Taking up to 3").Should().BeFalse();
    }

    [Fact]
    public void MustBeBlockedByAll_CountsTheRequirement()
    {
        var breaker = Guid.NewGuid();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var prompt = Block([breaker], 2, [new BlockOptionDto(a, [breaker], false), new BlockOptionDto(b, [breaker], false)],
            new AttackerBlockRuleDto(breaker, 1, true));
        var plan = new BlockPlan(prompt);
        plan.Problem!.Kind.Should().Be(CombatProblemKind.MustBeBlocked);
        plan.Click(a);
        plan.Click(breaker);
        plan.Problem!.Kind.Should().Be(CombatProblemKind.MustBeBlocked);
        plan.Click(b);
        plan.Click(breaker);
        plan.Problem.Should().BeNull();
    }

    [Fact]
    public void ScriptedPlayer_FindsTheLegalDeclarations()
    {
        var breaker = Guid.NewGuid();
        var a = Guid.NewGuid();
        var dto = Make.Dto(nameof(DeclareBlockersCommand)) with
        {
            AttackerIds = [breaker],
            BlockOptions = [new BlockOptionDto(a, [breaker], false)],
            AttackerBlockRules = [new AttackerBlockRuleDto(breaker, 1, true)],
            RequirementsToObey = 1,
        };
        CombatChecks.LegalBlock(dto).Should().Equal(new BlockerDeclarationDto(a, breaker));

        var flunkies = Guid.NewGuid();
        var jugg = Guid.NewGuid();
        var attack = Make.Dto(nameof(DeclareAttackersCommand)) with
        {
            EligibleAttackerIds = [flunkies, jugg],
            AttackOptions = [new AttackOptionDto(flunkies, [Opp], false, true), new AttackOptionDto(jugg, [Opp], true, false)],
            RequirementsToObey = 1,
        };
        CombatChecks.LegalAttack(attack, Opp, []).Should().Equal(new AttackerDeclarationDto(jugg, Opp));
        CombatChecks.LegalAttack(attack, Opp, [flunkies, jugg]).Should().HaveCount(2);
    }

    // ── Hand and graveyard abilities ──────────────────────────────────────

    private static CardView HandCard(string name, Guid abilityId) =>
        Make.Card(name, land: false) with { Abilities = [new AbilityDto("Activated", "ActivatedAbility", abilityId)] };

    [Fact]
    public void ACastableCardWithCycling_AsksWhich()
    {
        var abilityId = Guid.NewGuid();
        var censor = HandCard("Censor", abilityId);
        var ability = new AbilityRefDto(censor.InstanceId, abilityId, "Activated");
        var prompt = (PriorityPrompt)PromptClassifier.Classify(Make.Dto(nameof(PassPriorityCommand)) with
        {
            LegalActions = new LegalActionsDto([], [censor.InstanceId], [ability],
                [new CastOptionDto("normal", censor.InstanceId, "Hand", "Normal", "{1}{U}", "Cast Censor")]),
        });
        var rows = CardActions.For(prompt, censor, "Counter target spell unless its controller pays {1}.\nCycling {U} ({U}, Discard this card: Draw a card.)");
        rows.Select(r => r.Text).Should().Equal("Cast Censor  {1}{U}", "Cycle {U}");
        rows.Select(r => r.Tag).Should().Equal("cast:normal", $"ability:{abilityId}|");
        rows[1].Command.Should().Be(new ActivateAbilityCommand(censor.InstanceId, abilityId));
        CardActions.Sheet("Censor", rows).Should().Be(("Censor", "What do you do with it?"));
    }

    [Fact]
    public void ACardWithOnlyAnAbility_HasOneRow()
    {
        var abilityId = Guid.NewGuid();
        var wraith = HandCard("Street Wraith", abilityId);
        var prompt = Make.Priority(abilities: [new AbilityRefDto(wraith.InstanceId, abilityId, "Activated")]);
        var rows = CardActions.For(prompt, wraith, "Swampwalk\nCycling—Pay 2 life. (Pay 2 life, Discard this card: Draw a card.)");
        rows.Should().ContainSingle().Which.Tag.Should().Be($"ability:{abilityId}|");
    }

    [Fact]
    public void ALandThatCycles_OffersPlayAndCycle()
    {
        var abilityId = Guid.NewGuid();
        var triome = HandCard("Raugrin Triome", abilityId);
        var prompt = Make.Priority(lands: [triome.InstanceId], abilities: [new AbilityRefDto(triome.InstanceId, abilityId, "Activated")]);
        var rows = CardActions.For(prompt, triome, "({T}: Add {U}, {R}, or {W}.)\nRaugrin Triome enters the battlefield tapped.\nCycling {3} ({3}, Discard this card: Draw a card.)");
        rows.Select(r => r.Text).Should().Equal("Play Raugrin Triome", "Cycle {3}");
        rows[0].Tag.Should().Be("land");
    }

    [Fact]
    public void AbilityText_ReadsThePrintedLineForTheZone()
    {
        const string boseiju = "Destroy target ... \nChannel — {1}{G}, Discard Boseiju, Who Endures: Destroy target artifact, enchantment, or nonbasic land an opponent controls. That player may search their library.";
        AbilityText.Lines(boseiju, "Boseiju, Who Endures").Should().ContainSingle()
            .Which.Label.Should().Be("Channel — {1}{G}, Discard Boseiju, Who Endures: Destroy target artifact, enchantment, or nonbasic land an opponent controls.");
        AbilityText.ZoneOf("Channel — {1}{G}, Discard Boseiju, Who Endures: Destroy", "Boseiju, Who Endures").Should().Be("Hand");
        AbilityText.ZoneOf("{3}{R}{R}, Exile Seasoned Pyromancer from your graveyard: Create two 1/1 red Elemental creature tokens.", "Seasoned Pyromancer").Should().Be("Graveyard");
        AbilityText.ZoneOf("{R}, {T}, Exile two cards from your graveyard: Grim Lavamancer deals 2 damage to any target.", "Grim Lavamancer").Should().Be("Battlefield");
        AbilityText.Lines("{T}: Add {G}.\n+1: Draw a card.", "X").Should().BeEmpty("mana and loyalty abilities are not activated-ability rows");
    }

    // ── Cleanup discard and cast option kinds ─────────────────────────────

    [Fact]
    public void CleanupDiscard_IsPickedInTheHand()
    {
        var hand = Enumerable.Range(0, 9).Select(_ => Guid.NewGuid()).ToList();
        var prompt = (ChoicePrompt)PromptClassifier.Classify(Make.Dto(nameof(ChoiceCommand)) with
        {
            Label = "Discard 2 cards (maximum hand size 7)",
            ChoiceView = new ChoiceViewDto("PickN", 2, 2),
            ChoiceOptions = hand.Select(id => new ChoiceOptionDto(id, "Card", "x")).ToList(),
            Candidates = hand.Select(id => Make.Snapshot("x", id)).ToList(),
        });
        HandPick.Applies(prompt, hand).Should().BeTrue();
        HandPick.Applies(prompt, hand.Skip(1)).Should().BeFalse("a card outside the hand: the modal row");
        HandPick.Verb(prompt).Should().Be("Discard");
    }

    [Fact]
    public void UnknownCastOptionKinds_ShowTheEnginesLabels()
    {
        // Engine #3732: a split card has no Normal option; its halves (and fuse, an adventure) are new kinds.
        var card = Guid.NewGuid();
        var prompt = (PriorityPrompt)PromptClassifier.Classify(Make.Dto(nameof(PassPriorityCommand)) with
        {
            LegalActions = new LegalActionsDto([], [card], [],
            [
                new CastOptionDto("split-left", card, "Hand", "SplitHalf", "{R}", "Cast Wear"),
                new CastOptionDto("split-right", card, "Hand", "SplitHalf", "{W}", "Cast Tear"),
                new CastOptionDto("fuse", card, "Hand", "Fuse", "{1}{R}{W}", "Cast both halves (fuse)"),
            ]),
        });
        CastChoice.For(prompt, card).Should().BeOfType<CastChoice.Ask>().Which.Options.Select(CastChoice.RowText)
            .Should().Equal("Cast Wear  {R}", "Cast Tear  {W}", "Cast both halves (fuse)  {1}{R}{W}");
        var rows = CardActions.For(prompt, Make.Card("Wear // Tear", land: false, id: card), null);
        rows.Select(r => r.Tag).Should().Equal("cast:split-left", "cast:split-right", "cast:fuse");
        rows[2].Command.Should().Be(new CastSpellCommand(card, [], null, null, "fuse"));
    }

    [Fact]
    public void StateNote_IsTheCurrentPower_AndNeverTheAddedKeywords()
    {
        // What was added is drawn in blue by AddedText; the note keeps only the numbers.
        var face = new CardFace("Goblin Guide", "{R}", "Creature", "Haste", "3/3", null, "Goblin Guide", false)
        {
            PrintedPowerToughness = "2/2",
            Added = [new AddedLine("Flying", "Swiftfoot Boots")],
        };
        face.StateNote.Should().Be("Now 3/3 (printed 2/2)");
        (face with { PowerToughness = "2/2" }).StateNote.Should().BeNull();
    }

    // Engine #3813: a split half or an adventure is on the stack as that face.
    private sealed class FaceCards : ICardInfoService
    {
        public CardInfo? Get(string cardName) => cardName == "Wear // Tear" ? new CardInfo("Wear // Tear", "{1}{R} // {W}", "Instant // Instant", "", null, null) : null;
        public CardInfo? GetFace(string faceName) => faceName == "Tear" ? new CardInfo("Tear", "{W}", "Instant", "", null, null) : null;
    }

    [Fact]
    public void StackSpell_NamedForAFace_ShowsThatFace()
    {
        var face = CardFace.ForStackItem(new StackItemView(Guid.NewGuid(), "Spell", Make.Me, "Tear", false), new FaceCards());
        face.Name.Should().Be("Tear");
        face.ManaCost.Should().Be("{W}");
        face.TypeLine.Should().Be("Instant");
        // The whole card (fused) is still the whole card.
        CardFace.ForStackItem(new StackItemView(Guid.NewGuid(), "Spell", Make.Me, "Wear // Tear", false), new FaceCards())
            .ManaCost.Should().Be("{1}{R} // {W}");
    }

    [Fact]
    public void ManaPick_ListsWhatEachChosenSourceMakes_AgainstTheEnginesCost()
    {
        ManaPick.Symbols("R").Should().Be("{R}");
        ManaPick.Symbols("WUBRG").Should().Be("{W}/{U}/{B}/{R}/{G}");
        ManaPick.ChosenLine([], "{1}{G}").Should().BeNull();
        ManaPick.ChosenLine([("Forest", "G"), ("Treasure", "WUBRG")], "{1}{G}")
            .Should().Be("Chosen 2: Forest {G}, Treasure {W}/{U}/{B}/{R}/{G}  ·  cost {1}{G}");
        ManaPick.ChosenLine([("Forest", "G")], null).Should().Be("Chosen 1: Forest {G}");
    }

    [Fact]
    public void ManaPick_NoAutoPay_SaysWhyInTheEnginesTermsOnly()
    {
        // The prompt carries no reason: the two cases the engine refuses, no source named.
        ManaPick.NoAutoPayHint(null, canCancel: true).Should().Be(
            "Paying this needs a source you would lose or restricted mana: choose the sources"
            + " (click, or Enter / Space on one), then pay. Esc cancels.");
        ManaPick.NoAutoPayHint("", canCancel: false).Should().NotContain("Esc");
        // A reason the engine sends replaces the sentence.
        ManaPick.NoAutoPayHint("Only an Eldrazi Spawn can pay {1}.", canCancel: false)
            .Should().StartWith("Only an Eldrazi Spawn can pay {1}: choose the sources");
    }

    [Fact]
    public void XChooser_ForAPayXLifeSpell_TalksAboutLife()
    {
        // CR 119.4 / 601.2b: Toxic Deluge's X is life, not mana.
        XCopy.For("Choose X (at least 0)", null, "Toxic Deluge",
                "As an additional cost to cast this spell, pay X life.\nAll creatures get -X/-X until end of turn.", 17)
            .Should().Be(("X is the life you pay for Toxic Deluge.", "You have 17 life."));
        XCopy.For("Choose X (0-3)", 3, "Green Sun's Zenith", "Search your library for a green creature card with mana value X or less", 17)
            .Should().Be(("Choose X (0-3)", "You can afford up to 3."));
    }
}
