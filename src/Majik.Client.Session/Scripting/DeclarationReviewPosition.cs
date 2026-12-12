using Majik.Core.Zones;

namespace Majik.Client.Session.Scripting;

/// <summary>A placed combat for review scenarios. Juggernaut must attack (CR 508.1d).
/// Propaganda taxes an attack on the defending player (CR 508.1h), and Jace is a free defender.</summary>
public static class DeclarationReviewPosition
{
    public static (LocalGameSession Session, LocalGameOptions Options) Start(int seed)
    {
        var options = new LocalGameOptions("You", "Burn", "Burn", seed, AutoPass: false, MaxTurns: 2, FirstSeat: 0);
        return (LocalGameSession.Start(options, Hooks(0)), options);
    }

    internal static SessionTestHooks Hooks(int attackerSeat)
    {
        string[][] battlefields = [["Juggernaut", "Wastes", "Wastes"], ["Propaganda", "Jace Beleren"]];
        var defenderSeat = 1 - attackerSeat;
        return new SessionTestHooks(
            DeckCards: new Dictionary<int, IReadOnlyList<string>>
            {
                [attackerSeat] = [.. battlefields[0], .. Enumerable.Repeat("Wastes", 57)],
                [defenderSeat] = [.. battlefields[1], .. Enumerable.Repeat("Wastes", 58)],
            },
            ConfigureFacade: facade =>
            {
                Place(attackerSeat, battlefields[0]);
                Place(defenderSeat, battlefields[1]);

                void Place(int seat, string[] cards)
                {
                    var player = facade.SeatsAsSetUp[seat];
                    foreach (var name in cards)
                        facade.Place(player, player.Zones.Library.GetCards().First(c => c.Name == name), ZoneType.Battlefield);
                }
            });
    }
}
