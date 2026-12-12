using Majik.Client.Presentation.Cards;
using Majik.Client.Presentation.Match;
using Majik.Client.Presentation.Prompts;
using Majik.Client.Session.Scripting;
using Majik.Client.Ui.Board;
using Majik.Client.Ui.Decks;
using Majik.Core.Zones;

namespace Majik.Client.Session.Tests;

/// <summary>#52 with the real engine: the deck check names the refused cards of a deck in plain
/// words, and in a game a refused card is shown refused.</summary>
[Collection(EngineSessionCollection.Name)]
public sealed class RefusedCardsTests
{
    [Fact]
    public void TheDeckCheck_NamesWhatEachRefusedCardIsMissing_InPlainWords()
    {
        var refused = DeckSupport.Unsupported(["Ragavan, Nimble Pilferer", "Lightning Bolt", "Mountain", "Fertile Ground",
            "Ragavan, Nimble Pilferer", "No Such Card"]);

        refused.Should().Equal(
            new UnsupportedCard("Fertile Ground", "This Aura is not supported yet."),
            new UnsupportedCard("No Such Card", "This card is not in the card data."),
            new UnsupportedCard("Ragavan, Nimble Pilferer", "Dash is not supported yet."));
        DeckSupport.Unsupported(["Lightning Bolt", "Mountain"]).Should().BeEmpty();
        DeckSupport.Unsupported(["Mountain", "Ragavan, Nimble Pilferer"]).Should().ContainSingle("a second ask gives the same verdict")
            .Which.Why.Should().Be("Dash is not supported yet.");
    }

    /// <summary>A deck a player types or imports (#185) names a card as its list does: a two-faced
    /// card by its front face or by "Front // Back", a reprint by its own name. Each refused line is
    /// reported under the name the list gives it, so <see cref="DeckRefusals"/> counts every copy; a
    /// reprint of a playable card is not reported.</summary>
    [Fact]
    public void TheDeckCheck_ReportsACardUnderTheNameTheListGivesIt()
    {
        const string front = "Glasswing Grace";
        const string both = "Glasswing Grace // Age-Graced Chapel";
        string[] main = [front, front, both, "Assaultron Invader", "Plains"];

        var why = DeckSupport.Unsupported(main).ToDictionary(c => c.Name, c => c.Why, StringComparer.Ordinal);

        why.Should().Equal(new Dictionary<string, string>
        {
            [front] = "This Aura is not supported yet.",
            [both] = "This Aura is not supported yet.",
        });
        DeckRefusals.From(main, [], why).Copies.Should().Be(3, "no refused line of the list is missed");
    }

    /// <summary>Every refused card of every built-in deck has a reason a player can read: a sentence
    /// with no item number, no card name (it is shown beside the card) and no engine word. The
    /// deck screen's count is by copy, main deck and sideboard together. Every list is read, the decks
    /// a game is not dealt yet included (#205): the decks that are dealt may hold no refused card.</summary>
    [Fact]
    public void EveryBuiltInDecksRefusedCards_HaveAReasonAPlayerCanRead()
    {
        var why = DeckSupport.Unsupported(BuiltInDecks.AllNames.SelectMany(n => BuiltInDecks.GetCardNames(n).Concat(BuiltInDecks.GetSideboardNames(n))))
            .ToDictionary(c => c.Name, c => c.Why, StringComparer.Ordinal);

        why.Should().NotBeEmpty("today some built-in decks hold refused cards; when none does, drop this line");
        foreach (var (name, reason) in why)
        {
            reason.Should().NotBeNullOrWhiteSpace(name);
            reason.Should().NotContain("#", "{0}: an item number is not for a player", name);
            reason.Should().NotContain(name, "the reason is shown beside the card");
            reason.Should().NotContainAny(["engine", "template", "factory", "~"], name);
        }
        foreach (var deck in BuiltInDecks.AllNames)
        {
            var main = BuiltInDecks.GetCardNames(deck);
            var side = BuiltInDecks.GetSideboardNames(deck);
            var refused = DeckRefusals.From(main, side, why);
            refused.Copies.Should().Be(main.Concat(side).Count(why.ContainsKey), deck);
            refused.Any.Should().Be(main.Concat(side).Any(why.ContainsKey), deck);
        }
    }

    /// <summary>A real game with Ragavan in hand (dash is never offered, so the engine refuses the
    /// card): at every prompt of two turns it is refused in the view, never lit, drawn grey and tagged,
    /// and its preview says why, while the Mountain beside it is offered and never looks refused.</summary>
    [Fact]
    public async Task InAGame_ARefusedCardInHand_LooksRefusedAtEveryPrompt_AndALandBesideItDoesNot()
    {
        await using var game = PlacedGame.Start(
            [("Ragavan, Nimble Pilferer", ZoneType.Hand), ("Mountain", ZoneType.Hand), ("Mountain", ZoneType.Battlefield)],
            maxTurns: 4);
        var refusedWithMana = 0;
        var landLit = 0;

        for (var m = game.Next(); m.View.TurnNumber < 3; m = game.Next())
        {
            var card = m.View.You.Hand.Single(c => c.Name == "Ragavan, Nimble Pilferer");
            card.NotPlayable.Should().Be("Dash is not supported yet.");
            card.Highlight.Should().NotBe(CardHighlight.Playable, "the engine never offers it");
            // A pick (the cleanup discard) offers it as it offers any card: selectable, not grey.
            if (m.Model is not ChoicePrompt) CardVisuals.Default(card, BoardZone.Hand, m.Model).Refused.Should().BeTrue();
            RefusedCard.ModalTag(CardFace.From(card, CardInfoService.Shared)).Should().Be(RefusedCard.TagText);
            CardFace.From(card, CardInfoService.Shared).StateNote.Should().StartWith("Not playable: Dash is not supported yet");
            // {R} is available: not a question of mana or timing.
            if (m.Model is PriorityPrompt && m.View.You.Lands.Any(l => !l.Tapped)) refusedWithMana++;
            var land = m.View.You.Hand.Single(c => c.Name == "Mountain");
            land.IsRefused.Should().BeFalse();
            CardVisuals.Default(land, BoardZone.Hand, m.Model).Refused.Should().BeFalse();
            if (land.Highlight == CardHighlight.Playable && m.Model is PriorityPrompt) landLit++;

            var command = game.Passive(m);
            if (m.Model is ChoicePrompt discard)
                command = Intents.Choose(discard, m.View.You.Hand.Where(c => c.Name == "Wastes").Take(discard.Min).Select(c => c.InstanceId).ToList());
            await game.SubmitAsync(command);
        }

        refusedWithMana.Should().BePositive();
        landLit.Should().BePositive("the land beside it is offered as a land play");
    }

    /// <summary>CR 712.3 with the real engine: Glasswing Grace // Age-Graced Chapel has an Aura front
    /// (refused) and a land back. The engine's verdict is about the front face, and the client says
    /// so. No card of today's pool has a refused front and a back face the engine offers (this one's
    /// land face is not offered either), so the offered branch is proved with hand-made snapshots in
    /// <c>RefusedCardTests</c> and <c>MatchViewBuilderTests</c>.</summary>
    [Fact]
    public async Task InAGame_ATwoFacedCardWithARefusedFront_SaysItsFrontFaceIsRefused()
    {
        await using var game = PlacedGame.Start([("Glasswing Grace // Age-Graced Chapel", ZoneType.Hand)]);
        var m = await FirstMainPriorityAsync(game);

        var card = m.View.You.Hand.Single(c => c.Name.StartsWith("Glasswing Grace", StringComparison.Ordinal));
        card.NotPlayable.Should().Be("This Aura is not supported yet.");
        var face = CardFace.From(card, CardInfoService.Shared);
        face.IsDoubleFaced.Should().BeTrue();
        face.StateNote.Should().StartWith("Front face not playable: This Aura is not supported yet");
        card.Highlight.Should().Be(CardHighlight.None, "neither face is offered");
        CardVisuals.Default(card, BoardZone.Hand, m.Model).Refused.Should().BeTrue();
        RefusedCard.ModalTag(face).Should().Be(RefusedCard.FrontTagText);
    }

    private static async Task<PlacedGame.Moment> FirstMainPriorityAsync(PlacedGame game)
    {
        var m = game.Next();
        while (m.Model is not PriorityPrompt || !(m.View.Phase ?? "").Contains("Main", StringComparison.Ordinal))
        {
            await game.SubmitAsync(game.Passive(m));
            m = game.Next();
        }
        return m;
    }
}
