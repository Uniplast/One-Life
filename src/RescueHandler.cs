using HarmonyLib;
using NuclearOption.Networking;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace OneLife
{
    /* This runs whenever somebody gets rescued by a friendly unit (AI or player)
       But NOT when they get captured by enemy or if they get "rescued" by a friendly airbase.
       This is used to detect when a player does a successful sortie after rescuing somebody and
       also detects if a rescuer's plane died after they rescued somebody.
    */
    [HarmonyPatch(typeof(FactionHQ), "ReportRescuePilotsAction")]
    public static class RescueHandler
    {
        public static void Postfix(FactionHQ __instance, Player player, PilotDismounted pilotDismounted)
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.CooldownSystem.Value) return;

            Player rescuedPlayer = pilotDismounted.Networkplayer;

            /* If a player disconnects after they eject, their Player object will be null, even when they
               reconnect. This just reestablishes that connection (assuming the player reconnected at this point),
               so this function doesn't exit prematurely because of a null reference. 
            */
            if (RescueState.EjectedPilotSteamIds.TryGetValue(pilotDismounted, out ulong ejectedSteamId) &&
                RescueState.ConnectedPlayers.TryGetValue(ejectedSteamId, out Player reconnectedPlayer))
            {
                rescuedPlayer = reconnectedPlayer;
            }

            if (rescuedPlayer == null) return; //AI pilot got rescued, so who cares?

            string rescuedName = PlayerIdentityHelper.GetPlayerDisplayName(rescuedPlayer);
            string rescuerName = player != null ? PlayerIdentityHelper.GetPlayerDisplayName(player) : "somebody";

            // Checks if there's a steam ID associated with the rescued player and saves their steam ID
            // into rescuedSteamId if they exist.
            bool grabbedRescuedSteamId = PlayerIdentityHelper.TryGetSteamId(rescuedPlayer, out ulong rescuedSteamId);

            Plugin.Log.LogInfo($"{rescuedName} was rescued by {rescuerName}.");

            if (Plugin.FastMode.Value)
            {
                /* Skip the entire RTB requirement for rescues. Players get rescued immediately when a 
                   player picks them up. Rescuer's aircraft also can be null because the bug fix for detecting
                   that never needs to be executed. Also, no need to check ConnectedPlayers because that's
                   required in case a player disconnects after they've been rescued and waiting for their
                   rescuer to RTB, but that's no longer needed in Fast Mode.
                */
                Unblock(rescuedPlayer, rescuedName);
                NotifyRescuerToRTB(player, rescuedPlayer, __instance);
                Plugin.Log.LogInfo($"Fast Mode is enabled - {rescuedName} was unblocked immediately upon rescue, no sortie required.");
                return;
            }

            Aircraft rescuerAircraft = player?.Aircraft;
            if (rescuerAircraft == null)
            {
                /* Apparently the rescuer's aircraft will become null if the pilot ejects,
                   so if that happens during a rescue, I need to handle that.
                */
                Plugin.Log.LogWarning($"It appears {rescuerName} ejected or something during a rescue. {rescuedName} remains on cooldown.");
                return;
            }

            RescueState.AwaitingSortie.Add(rescuedPlayer);

            //Tell rescuer to return to base in order to rescue player.
            NotifyRescuerToRTB(player, rescuedPlayer, __instance);

            Plugin.Log.LogInfo($"Waiting for {rescuerName}'s aircraft to complete a successful sortie before unblocking {rescuedName}'s airframe selection.");

            // Event listener bound to the rescuer's aircraft that detects successful sorties.
            void OnSortieSuccessful(float bonus)
            {
                rescuerAircraft.onSortieSuccessful -= OnSortieSuccessful;
                rescuerAircraft.onDisableUnit -= OnRescuerAircraftDisabled;
                RescueState.AwaitingSortie.Remove(rescuedPlayer);

                /* At this point, rescuedPlayer might be null because the player disconnected and then
                   reconnected while being rescued. So, we now grab their new 'Player' object reference
                   in ConnectedPlayers structure that's associated with their Steam ID so we can reassociate
                   their new 'Player' object throughout the rest of the mod.
                */
                Player currentPlayer = rescuedPlayer;
                if (grabbedRescuedSteamId && RescueState.ConnectedPlayers.TryGetValue(rescuedSteamId, out Player livePlayer))
                {
                    currentPlayer = livePlayer;
                }

                if (currentPlayer != null)
                {
                    Unblock(currentPlayer, rescuedName);
                }
                else if (grabbedRescuedSteamId)
                {
                    /* The player is currently disconnected, but go ahead and remove them from the cooldown, now that
                       they've been rescued while disconnected.
                    */
                    RescueState.CooldownRemaining.Remove(rescuedSteamId);
                    RescueState.EjectedCooldownRemaining.Remove(rescuedSteamId);
                    Plugin.Log.LogInfo($"{rescuedName} is currently disconnected - cancelled their persisted cooldown instead.");
                }

                NotifyPlayerRescued(rescuerName, rescuedName, __instance);
            }

            // Event listener bound to rescuer's aircraft that detects if aircraft got shot down before completing the rescue.
            void OnRescuerAircraftDisabled(Unit disabledUnit)
            {
                rescuerAircraft.onSortieSuccessful -= OnSortieSuccessful;
                rescuerAircraft.onDisableUnit -= OnRescuerAircraftDisabled;
                RescueState.AwaitingSortie.Remove(rescuedPlayer);

                Plugin.Log.LogInfo($"{rescuerName}'s aircraft was destroyed before completing a sortie. {rescuedName} remains on cooldown.");
            }

            rescuerAircraft.onSortieSuccessful += OnSortieSuccessful;
            rescuerAircraft.onDisableUnit += OnRescuerAircraftDisabled;
        }

        //Tell player they need to return to a friendly airbase and do a sortie to rescue player.
        private static async Task NotifyRescuerToRTB(Player rescuer, Player rescuedPlayer, FactionHQ hq)
        {
            if (rescuer == null) return;

            string rescuerName = PlayerIdentityHelper.GetPlayerDisplayName(rescuer);
            string rescuedName = PlayerIdentityHelper.GetPlayerDisplayName(rescuedPlayer);

            if (Plugin.FastMode.Value)
            {
                MessageHandler.MessagePlayer(rescuer,
                    ("You've rescued", MessageHandler.Color.ORANGE),
                    ($" {rescuedName}.", MessageHandler.Color.WHITE));
            }
            else
            {
                MessageHandler.MessagePlayer(rescuer,
                    ("Ok, you need to RTB, land, come to a stop, and exit your aircraft to successfully", MessageHandler.Color.ORANGE),
                    ($" rescue {rescuedName}.", MessageHandler.Color.WHITE));
            }

            if (Plugin.FastMode.Value)
            {
                MessageHandler.MessagePlayer(rescuedPlayer,
                    ("You've been rescued by", MessageHandler.Color.ORANGE),
                    ($" {rescuerName}!", MessageHandler.Color.GREEN),
                    (" You can now respawn!", MessageHandler.Color.ORANGE));

                NotifyPlayerRescued(rescuerName, rescuedName, hq);
                return; //Don't broadcast anything else after this if fast mode is enabled.
            }

            MessageHandler.MessagePlayer(rescuedPlayer,
                ("You've been picked up by", MessageHandler.Color.ORANGE),
                ($" {rescuerName}!", MessageHandler.Color.GREEN),
                (" They must now land at a controlled airfield, come to a full stop, and exit their aircraft to rescue you!", MessageHandler.Color.ORANGE));

            await Task.Delay(15000);

            /* The rescued player could disconnect before this fires, and when that happens,
               their player object could be null, so the broadcast message could throw an error or show
               nothing if it tries to access the player's faction after their player object dies. So, I'm
               using the passed in __instance for the faction information instead of trying to access that
               info on a potentially dead player reference.
            */
            MessageHandler.BroadcastToFaction(hq,
                (rescuedName, MessageHandler.Color.GREEN),
                (" has been picked up by ", MessageHandler.Color.ORANGE),
                (rescuerName, MessageHandler.Color.GREEN),
                ("! Go protect them so they can RTB and respawn!", MessageHandler.Color.ORANGE));
        }

        //Tell the rescued player's faction that they were rescued.
        private static void NotifyPlayerRescued(string rescuerName, string rescuedName, FactionHQ hq)
        {
            MessageHandler.BroadcastToFaction(hq,
                (rescuedName, MessageHandler.Color.GREEN),
                (" has been ", MessageHandler.Color.ORANGE),
                ("rescued", MessageHandler.Color.GREEN),
                (" by", MessageHandler.Color.ORANGE),
                ($" {rescuerName}!", MessageHandler.Color.WHITE));
        }

        private static void Unblock(Player player, string name)
        {
            if (RescueState.Blocked.Remove(player))
            {
                RescueState.DeathCooldown.Remove(player);
                RescueState.StillFalling.Remove(player);

                Plugin.Log.LogInfo($"{name} has been rescued and their rescuer completed a successful sortie! Player can now respawn!");
            }
        }
    }

    /*=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=
      LIVES SYSTEM DOWN HERE
      =-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=-=
    */
    /* For now I'm duplicating all the necessary patches in the cooldown system and modifying them
       for the lives system. I want to keep them separated for now because that just makes working
       on the two separate systems easier. I may end up combining all of them into single patches later
       but I probably won't because having them separated makes it easier to work on.
    */

    /* In the lives system (for now) tehre's no RTB requirements or cooldowns, so this becomes
       much simpler. Just remove the pilot object from being tracked, and give the player another life.
    */
    [HarmonyPatch(typeof(FactionHQ), "ReportRescuePilotsAction")]
    public static class LivesRescueHandler
    {
        public static void Postfix(FactionHQ __instance, Player player, PilotDismounted pilotDismounted)
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.LivesSystem.Value) return;

            if (!RescueState.EjectedPilotSteamIds.TryGetValue(pilotDismounted, out ulong rescuedSteamId)) return; // Probably an AI pilot, which we're killing, but I'll do this anyways.

            /* Remove from tracking ourselves before Capture() runs and destroys this
               PilotDismounted instance. This happens whether fast mode is enabled or not.
               The life granting only happens upon a successful sortie/RTB.
            */
            RescueState.EjectedPilotSteamIds.Remove(pilotDismounted);
            if (RescueState.PilotsInField.TryGetValue(rescuedSteamId, out List<PilotDismounted> fieldPilots))
            {
                fieldPilots.Remove(pilotDismounted);
            }

            /* Grab the rescued player's current player object first so that they can still be rescued
               even if they disconnect before being picked up. 
            */
            string rescuerName = player != null ? PlayerIdentityHelper.GetPlayerDisplayName(player) : "Unknown";
            string rescuedPlayerName = PlayerIdentityHelper.GetPlayerDisplayName(pilotDismounted.Networkplayer);

            if (Plugin.FastMode.Value)
            {
                Plugin.Log.LogInfo($"Fast Mode is enabled. Giving a life back immediately. Pilot was rescued by {rescuerName}. No sortie required.");
                GiveLifeBack(rescuedSteamId, rescuerName, __instance);
                return;
            }

            Aircraft rescuerAircraft = player?.Aircraft;
            if (rescuerAircraft == null)
            {
                /* Apparently the rescuer's aircraft can become null if they ejected or
                   something during the rescue - same edge case the cooldown system
                   handles. No sortie is possible, so no life gets granted.
                */
                Plugin.Log.LogWarning($"It appears {rescuerName} ejected or something during a rescue. The rescued player does not get their life back.");
                return;
            }

            MessageHandler.MessagePlayer($"You've been picked up by {rescuerName}! They must now land at a controlled airfield, come to a full stop, and exit their aircraft to give you a life back!", rescuedSteamId, MessageHandler.Color.ORANGE);
            MessageHandler.MessagePlayer(player,
                ("Ok, you need to RTB, land, come to a stop, and exit your aircraft to give", MessageHandler.Color.ORANGE),
                ($" {rescuedPlayerName}", MessageHandler.Color.WHITE),
                (" their life back.", MessageHandler.Color.ORANGE));

            Plugin.Log.LogInfo($"Waiting for {rescuerName}'s aircraft to complete a successful sortie before granting a life back.");

            void OnSortieSuccessful(float bonus)
            {
                rescuerAircraft.onSortieSuccessful -= OnSortieSuccessful;
                rescuerAircraft.onDisableUnit -= OnRescuerAircraftDisabled;

                GiveLifeBack(rescuedSteamId, rescuerName, __instance);
            }

            void OnRescuerAircraftDisabled(Unit disabledUnit)
            {
                rescuerAircraft.onSortieSuccessful -= OnSortieSuccessful;
                rescuerAircraft.onDisableUnit -= OnRescuerAircraftDisabled;

                Plugin.Log.LogInfo($"{rescuerName}'s aircraft was destroyed before completing a sortie. The rescued player does not get their life back.");
            }

            rescuerAircraft.onSortieSuccessful += OnSortieSuccessful;
            rescuerAircraft.onDisableUnit += OnRescuerAircraftDisabled;
        }

        private static void GiveLifeBack(ulong rescuedSteamId, string rescuerName, FactionHQ hq)
        {
            if (!RescueState.PlayerLives.TryGetValue(rescuedSteamId, out int currentLives))
            {
                currentLives = 0; // shouldn't normally happen
            }

            int newLives = Math.Min(currentLives + 1, Plugin.PlayerLives.Value);
            RescueState.PlayerLives[rescuedSteamId] = newLives;

            /* Stops and resets the player's Lige Giver timer if this particular rescue caused them to 
               reach the max number of lives.
            */
            LifeGiverHandler.StopTimerIfAtMax(rescuedSteamId);

            /* Grab the rescued player's current player object here when the life gets granted
               since this can run after the original rescue moment with the RTB requirement and
               the player may disconnect before their rescuer can RTB.
            */
            bool isConnected = RescueState.ConnectedPlayers.TryGetValue(rescuedSteamId, out Player rescuedPlayer) && rescuedPlayer != null;

            // If grabbing player name doesn't work, then used the one we stored earlier that's known to be good
            // so we don't have messages saying "One of Unknown's pilots was rescued" and such...
            string rescuedName;

            if (isConnected)
            {
                //Get their name
                rescuedName = PlayerIdentityHelper.GetPlayerDisplayName(rescuedPlayer);
            }
            else
            {
                //Get their stored name if they're not connected anymore
                rescuedName = RescueState.PlayerNames.TryGetValue(rescuedSteamId, out string storedName) ? storedName : "Unknown";
            }

            MessageHandler.MessagePlayer($"You were rescued by {rescuerName}! You got a life back. You have {newLives} now!", rescuedSteamId, MessageHandler.Color.GREEN);
            MessageHandler.BroadcastToFaction($"One of {rescuedName}'s pilots was rescued by {rescuerName}!", hq);

            if (isConnected)
            {
                Plugin.Log.LogInfo($"{rescuedName} was rescued by {rescuerName} and got a life back ({newLives}/{Plugin.PlayerLives.Value}).");
            }
            else
            {
                Plugin.Log.LogInfo($"A disconnected player was rescued by {rescuerName} and got a life back ({newLives}/{Plugin.PlayerLives.Value}).");
            }
        }
    }
}