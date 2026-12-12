using Majik.Core.Api;
using Majik.Core.Combat;
using Majik.Core.Players.Agents;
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

    internal static SessionTestHooks Hooks(int attackerSeat) =>
        PlaceCombat(attackerSeat, ["Juggernaut", "Wastes", "Wastes"], ["Propaganda", "Jace Beleren"]);

    /// <summary>Breaker of Armies requires the free block. A fixture tax on Centaur Courser
    /// reaches the block review without changing either card's implementation (CR 509.1c–f).</summary>
    public static (LocalGameSession Session, LocalGameOptions Options) StartBlocks(int seed)
    {
        var options = new LocalGameOptions("You", "Burn", "Burn", seed, AutoPass: false, MaxTurns: 2, FirstSeat: 1);
        var hooks = PlaceCombat(1, ["Breaker of Armies", "Runeclaw Bear"], ["Memnite", "Centaur Courser", "Wastes"],
            facade =>
            {
                var defender = facade.SeatsAsSetUp[0];
                var attacker = facade.SeatsAsSetUp[1];
                var attackingAgent = new ScriptedAgent { PlainAnswers = true };
                attackingAgent.QueueAttackers(eligible =>
                {
                    AttackRestrictionRegistryProvider.Current.Register(BlockCost.PerBlocker(b => b.Name == "Centaur Courser" ? 1 : 0));
                    return new CombatPlan(eligible.Select(c => new AttackerDeclaration(c, defender)).ToArray());
                });
                facade.ReplaceAgent(attacker.Id, attackingAgent);
            });
        return (LocalGameSession.Start(options, hooks), options);
    }

    private static SessionTestHooks PlaceCombat(int attackerSeat, string[] attackers, string[] defenders,
        Action<GameFacade>? configure = null)
    {
        var defenderSeat = 1 - attackerSeat;
        return new SessionTestHooks(
            DeckCards: new Dictionary<int, IReadOnlyList<string>>
            {
                [attackerSeat] = [.. attackers, .. Enumerable.Repeat("Wastes", 60 - attackers.Length)],
                [defenderSeat] = [.. defenders, .. Enumerable.Repeat("Wastes", 60 - defenders.Length)],
            },
            ConfigureFacade: facade =>
            {
                Place(attackerSeat, attackers);
                Place(defenderSeat, defenders);
                configure?.Invoke(facade);

                void Place(int seat, string[] cards)
                {
                    var player = facade.SeatsAsSetUp[seat];
                    foreach (var name in cards)
                        facade.Place(player, player.Zones.Library.GetCards().First(c => c.Name == name), ZoneType.Battlefield);
                }
            });
    }
}
