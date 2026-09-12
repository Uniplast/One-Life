using NuclearOption.Networking;
using System;
using System.Collections.Generic;
using System.Linq;

namespace OneLife
{
    /* Periodically broadcasts remaining cooldown times to all players
       via the game's own faction message system, so players can see
       who's still waiting for their cooldown to expire.
    */
    internal static class BroadcastHandler
    {
        public static void BroadcastIfAnyOnCooldown()
        {
            // Don't run on a client, otherwise clients will get duplicate messages.
            if (!ServerDetection.IsServer) return;

            DateTime now = DateTime.UtcNow;

            // Don't broadcast anything if nobody is on cooldown.
            if (RescueState.DeathCooldown.Count == 0) return;

            // Group players by their factions so only players in any given faction get a broadcasted message
            // for players on cooldown in THEIR OWN faction, not the entire lobby.
            var groupedPlayers = RescueState.DeathCooldown
                .Where(kvp => !RescueState.StillFalling.Contains(kvp.Key))
                .GroupBy(kvp => kvp.Key.HQ);

            foreach (var factionGroup in groupedPlayers)
            {
                FactionHQ hq = factionGroup.Key;
                if (hq == null) continue;

                List<string> entries = factionGroup
                    .Select(kvp => $"{PlayerIdentityHelper.GetPlayerDisplayName(kvp.Key)} " +
                                    $"({(kvp.Value - now).TotalMinutes:0.0} min.)")
                    .ToList();

                if (entries.Count == 0) continue;

                string message = $"Respawn cooldowns: {string.Join(", ", entries)}";

                // Broadcast message to entire faction.
                MessageHandler.BroadcastToFaction(message, hq, MessageHandler.Color.ORANGE);
            }
        }
    }

    //Broadcasts message to player's entire faction that they're no longer on a cooldown.
    internal class FinishedCooldownBroadcaster
    {
        public static void BroadcastFinishedCooldowns()
        {
            if (!ServerDetection.IsServer) return;

            DateTime now = DateTime.UtcNow;

            // Checks for all expired cooldowns
            List<Player> expired = RescueState.DeathCooldown
                .Where(kvp => kvp.Value <= now)
                .Select(kvp => kvp.Key)
                .ToList();

            // Removes player from being blocked in case it wasn't done elsewhere
            foreach (Player player in expired)
            {
                bool wasEjected = RescueState.Blocked.Remove(player);
                RescueState.AwaitingSortie.Remove(player);
                RescueState.StillFalling.Remove(player);

                /* If they were still ejected and awaiting rescue when their cooldown expired,
                   their old pilot body would otherwise just sit abandoned in the world
                   forever once they respawn a fresh one. We get rid of their body here.
                */
                if (wasEjected)
                {
                    EjectionHandler.RemoveLeftoverPilots(player);
                }

                //Broadcasts message
                string msg = $"{PlayerIdentityHelper.GetPlayerDisplayName(player)}'s cooldown expired! They can now respawn!";

                MessageHandler.BroadcastToFaction(msg, player.HQ, MessageHandler.Color.GREEN);
                RescueState.DeathCooldown.Remove(player);
            }
        }
    }

    internal static class OutOfLivesBroadcaster
    {
        public static void BroadcastIfAnyOutOfLives()
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.LivesSystem.Value) return;

            if (RescueState.PlayerLives.Count == 0) return;

            DateTime now = DateTime.UtcNow;

            /* Grouping players that're out of lives by their faction and keeping them all
               keyed by their steam id instead of their Player object. Will do the same
               kind of keying with the cooldown system eventually.
            */
            var groupedPlayers = RescueState.PlayerLives
                .Where(kvp => kvp.Value <= 0)
                .Select(kvp => (SteamId: kvp.Key, Player: RescueState.ConnectedPlayers.TryGetValue(kvp.Key, out Player player) ? player : null))
                .Where(entry => entry.Player != null)
                .GroupBy(entry => entry.Player.HQ);

            foreach (var factionGroup in groupedPlayers)
            {
                FactionHQ hq = factionGroup.Key;
                if (hq == null) continue;

                List<string> entries = factionGroup
                    .Select(entry =>
                    {
                        string name = PlayerIdentityHelper.GetPlayerDisplayName(entry.Player);

                        if (RescueState.NextLifeGrantTime.TryGetValue(entry.SteamId, out DateTime nextGrant))
                        {
                            double minutesRemaining = Math.Max(0, (nextGrant - now).TotalMinutes);
                            return $"{name} ({minutesRemaining:0.0} min.)";
                        }

                        return name;
                    })
                    .ToList();

                if (entries.Count == 0) continue;

                string message = $"Players out of lives and their Life Giver timers: {string.Join(", ", entries)}";

                // Broadcast message to entire faction.
                MessageHandler.BroadcastToFaction(message, hq, MessageHandler.Color.ORANGE);
            }
        }
    }
}