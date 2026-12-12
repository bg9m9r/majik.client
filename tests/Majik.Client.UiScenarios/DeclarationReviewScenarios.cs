using Majik.Client.UiScenarios.Driver;
using Xunit.Abstractions;

namespace Majik.Client.UiScenarios;

public sealed class DeclarationReviewScenarios(ClientProcess client, ITestOutputHelper output) : ScenarioTest(client, output)
{
    [UiScenarioFact]
    public void Review_ShowsTheFreeAttackAndCanBeAnsweredByClick()
    {
        using var app = Launch(new ScenarioOptions { Position = "declaration-review", Seed = 5584 });
        app.Mulligan.Keep();
        app.PassUntil(s => s.PromptKind == "Attackers");
        var juggernaut = app.Board.Card("Juggernaut");
        var jace = app.OpponentBoard.Card("Jace Beleren");
        for (var i = 0; i < 8; i++)
        {
            juggernaut.Click();
            app.Plate("opponent").Click();
            app.Primary.Click();
            app.WaitForPrompt("YesNo");
            app.Modal.Button("Don't pay").Click();
            app.WaitForPrompt("Attackers");
        }

        app.Prompt.Should().BeAttackers().WithHeadline("Review your attack");
        app.State.RejectionShown.Should().Contain("was not paid").And.Contain("Jace Beleren");
        juggernaut.Should().Glow(Glow.Attacking);
        var proposed = $"{juggernaut.Node.Id}>{jace.Node.Id}";

        app.Button("Clear").Click();
        app.Primary.Click();
        var refused = app.WaitUntilIdle();
        refused.RejectionShown.Should().Contain("508.1d").And.Contain("was not paid");
        app.Prompt.Should().BeAttackers();
        app.Layout.ShouldBeClean();
        app.Button("Restore proposal").Click();
        app.Primary.Click();
        app.WaitUntilIdle().Commands.Last(c => c.StartsWith("DeclareAttackers ", StringComparison.Ordinal))
            .Should().Contain(proposed);
        app.Log.Should().ContainLine("Juggernaut attacks Jace Beleren");
    }
}
