using Majik.Client.Presentation.Match;
using Majik.Client.Presentation.Prompts;
using Majik.Client.Session.Scripting;
using Majik.Client.Ui.Interaction;
using Majik.Core.Api.Commands;

namespace Majik.Client.Session.Tests;

[Collection(EngineSessionCollection.Name)]
public sealed class DeclarationReviewTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LocalReview_CanSubmitTheFreeProposalOrEditItAndPay(bool edit)
    {
        var (session, _) = DeclarationReviewPosition.Start(5584);
        await using var game = session;
        var review = await ReachReview(game);
        var plan = new AttackPlan(review.Prompt, review.Defender);
        var proposed = Assert.Single(review.Prompt.Raw.ProposedAttackers!);
        proposed.DefenderId.Should().NotBe(review.Defender);
        review.Prompt.Notice.Should().Contain("508.1j").And.Contain("Jace Beleren");
        plan.Declarations.Should().Equal(proposed);

        plan.Clear();
        (await game.SubmitAsync(plan.Command())).RejectionReason.Should().Contain("508.1d");
        game.GetState()!.Players.SelectMany(p => p.Battlefield.Cards)
            .Single(c => c.InstanceId == proposed.AttackerInstanceId).Tapped.Should().BeFalse();

        plan.RestoreProposal();
        if (edit)
        {
            plan.Toggle(proposed.AttackerInstanceId).Should().BeTrue();
            plan.Aim(review.Defender).Should().BeTrue();
        }
        (await game.SubmitAsync(plan.Command())).Accepted.Should().BeTrue();
        if (edit)
        {
            var pay = Assert.IsType<YesNoPrompt>(await NextPrompt(game));
            pay.Question.Should().Contain("{2}");
            (await game.SubmitAsync(Intents.YesNo(true))).Accepted.Should().BeTrue();
            Assert.IsType<PayManaPrompt>(await NextPrompt(game));
            var lands = game.GetState()!.Players.Single(p => p.Id == game.ViewerId)
                .Battlefield.Cards.Where(c => c.Name == "Wastes").Select(c => c.InstanceId);
            (await game.SubmitAsync(new ChooseManaCommand(lands.ToArray()))).Accepted.Should().BeTrue();
        }
        await NextPrompt(game);
        game.GetState()!.Players.SelectMany(p => p.Battlefield.Cards)
            .Single(c => c.InstanceId == proposed.AttackerInstanceId).Tapped.Should().BeTrue();
    }

    internal static async Task<(AttackersPrompt Prompt, Guid Defender)> ReachReview(IGameSession session)
    {
        var answerer = new SimplePromptAnswerer(AnswerPolicy.Passive);
        for (var declines = 0; ;)
        {
            var prompt = await NextPrompt(session);
            var state = session.GetState()!;
            var defender = state.Players.Single(p => p.Id != session.ViewerId).Id;
            if (prompt is AttackersPrompt attack && declines == 8) return (attack, defender);
            var command = prompt switch
            {
                AttackersPrompt offered => Intents.Attack(offered.EligibleAttackerIds, defender),
                YesNoPrompt => Intents.YesNo(false),
                _ => answerer.Answer(prompt.Raw, state),
            };
            (await session.SubmitAsync(command)).Accepted.Should().BeTrue();
            if (prompt is YesNoPrompt) declines++;
        }
    }

    internal static async Task<PromptModel> NextPrompt(IGameSession session)
    {
        PromptModel? prompt = null;
        await Online.Eventually.True(() =>
        {
            while (session.TryDequeue(out var message))
            {
                if (message is EndedMessage ended)
                    throw new InvalidOperationException($"The game ended while waiting for a prompt: {ended.FaultText ?? ended.Outcome.ToString()}");
                if (message is not PromptMessage pending) continue;
                prompt = PromptClassifier.Classify(pending.Prompt);
                return true;
            }
            return false;
        }, "waiting for the next prompt");
        return prompt!;
    }
}
