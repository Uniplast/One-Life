using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.Networking.Authentication;
using Steamworks;
using System;
using Mirage;

namespace OneLife
{
    /* Player objects get created in the "SpawnCharacter" function. This is used to restore cooldown
       of players who disconnected with a cooldown and then reconnected.
    */
    [HarmonyPatch(typeof(NetworkManagerNuclearOption), "SpawnCharacter")]
    public static class ConnectionHandler
    {
        public static void Postfix(INetworkPlayer __0)
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.CooldownSystem.Value) return;

            if (__0 == null) return;
            if (!PlayerHelper.TryGetPlayer<Player>(__0, out Player player) || player == null) return;

            if (!PlayerIdentityHelper.TryGetSteamId(player, out ulong steamId)) return;

            /* Registers every player that connects and keeps track of them by their Steam ID. This is
               to prevent players from being able to be rescued if they disconnect while being rescued
               and then reconnecting to the server. Before, if they disconnected and reconnected, the player
               who rescued them could do a sortie, but the player would remain on cooldown. This is because
               when a player gets disconnected, their 'Player' object gets deallocated and becomes a null reference
               when the OnSortieSuccessful function fires. So, I'm using another structure to map 'Player' objects
               to a player's Steam ID, so the mod can still allow players to get rescued even if they disconnect
               in the middle of it.
            */
            RescueState.ConnectedPlayers[steamId] = player;

            if (!RescueState.CooldownRemaining.TryGetValue(steamId, out DateTime until)) return;

            RescueState.CooldownRemaining.Remove(steamId);
            bool wasEjected = RescueState.EjectedCooldownRemaining.Remove(steamId);

            if (until <= DateTime.UtcNow) return; // Already expired while they were disconnected so there's nothing to do.

            if (wasEjected)
            {
                // Readd them to blocked if their cooldown wasn't expired when they disconnected.
                RescueState.Blocked.Add(player);
            }

            RescueState.DeathCooldown[player] = until;

            Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(player)} reconnected with {(until - DateTime.UtcNow).TotalMinutes:0.0} minute(s) remaining on their cooldown.");
        }
    }

    /* Used to get unique steam ID of players, so tracking cooldowns is much more reliable than just
       using a player-defined username.
    */
    internal static class PlayerIdentityHelper
    {
        internal static bool TryGetSteamId(Player player, out ulong steamId)
        {
            steamId = 0;

            if (player == null) return false;

            if (player.Owner != null)
            {
                NetworkAuthenticatorNuclearOption.AuthData authData = PlayerHelper.GetAuthData(player.Owner);
                if (authData != null)
                {
                    steamId = authData.SteamID.m_SteamID;
                    if (steamId != 0) return true;
                }
            }

            /* Discovered that in single player, the player's steamId may not actually get captured.
               Apparently this is because in single player, no multiplayer authenticatino ever happens,
               so the player's steam id is blank using the abover method.
               So, I need to do this to detect that the game is running in single player mode and
               use a different method of getting the player's steam ID. Getting the player's steam ID
               is crucial to a lot of things working correctly in this mod.
            */
            if (player.IsHostPlayer && SteamUser.BLoggedOn())
            {
                steamId = SteamUser.GetSteamID().m_SteamID;
                return steamId != 0;
            }

            return false;
        }

        /* This was another bitch to diagnose. Apparently, some mods (I'm looking at you GrayWar)
           do some kind of fuckery with the player names, so getting individual player names using
           the standard Nuclear Option way just gives you "Player" instead of the player's actual
           steam name. Don't know what the hell they're doing to fuck that up, but ok. So, I'm now
           using a fallback method here to help grab a player's name from SOMEWHERE in case there
           are other mods that fuck with this. Didn't think I'd have to do this, but here we are lol.
           May still not work in single player if GrayWar (or other mod that does weird shenanigans with names)
           is being used, but you can't win em all.
        */
        internal static string GetPlayerDisplayName(Player player)
        {
            if (player == null) return "Unknown";

            string clientReported = player.GetPlayerName().ClientReportedSteamName;
            if (!string.IsNullOrEmpty(clientReported)) return clientReported;

            return player.GetDisplayName(PlayerNameContext.Other);
        }
    }

    // Used for telling players what this mod does when they connect to the server.
    [HarmonyPatch(typeof(NetworkManagerNuclearOption), "SpawnCharacter")]
    public static class ConnectMessageBroadcast
    {
        public static void Postfix(INetworkPlayer networkPlayer)
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.CooldownSystem.Value) return;

            if (networkPlayer == null) return;
            if (!PlayerHelper.TryGetPlayer<Player>(networkPlayer, out Player player) || player == null) return;

            MessageHandler.MessagePlayer(Welcome(), player);
        }

        private static string Welcome()
        {
            string fastMode = Plugin.FastMode.Value ? "FAST MODE" : "SLOW MODE";
            string rtbMsg = !Plugin.FastMode.Value ? "\n• Next, the friendly heli pilot needs to return to base with you safely to drop you off (successful sortie)." : "";

            var segments = new (string text, MessageHandler.Color color)[]
            {
                ($"This is One Life Only: (Cooldown System + {fastMode}) Your pilot needs to survive for you to take off in a new aircraft. If you eject, you can be rescued by helis.", MessageHandler.Color.ORANGE),
                (Plugin.FastMode.Value ? "\n• A friendly heli pilot needs to pick you up to rescue you." : "\n• First, they need to pick you up, like you would a normal rescue.", MessageHandler.Color.ORANGE),
                (rtbMsg, MessageHandler.Color.ORANGE),
                ("\n• And then you should be able to spawn again.", MessageHandler.Color.ORANGE)
            };

            string message = MessageHandler.BuildMessage(segments);

            return message;
        }
    }

    // Checks if player has any cooldowns when they disconnect, and puts those cooldowns
    // into a separate persistent cooldown data structure to be restored if they reconnect.
    [HarmonyPatch(typeof(NetworkManagerNuclearOption), "OnServerDisconnect")]
    public static class PlayerDisconnectedPatch
    {
        public static void Prefix(INetworkPlayer __0, out FactionHQ __state)
        {
            __state = null;
            if (!ServerDetection.IsServer) return;
            if (!Plugin.CooldownSystem.Value) return;

            if (__0 == null) return;
            if (!PlayerHelper.TryGetPlayer<Player>(__0, out Player player) || player == null) return;

            // Capturing the disconnecting player's faction here, so the mod can check
            // if the player's faction is now in failstate.
            __state = player.HQ;

            if (RescueState.DeathCooldown.TryGetValue(player, out DateTime until))
            {
                if (until > DateTime.UtcNow && PlayerIdentityHelper.TryGetSteamId(player, out ulong steamId))
                {
                    bool wasEjected = RescueState.Blocked.Contains(player);

                    /* Saving the actual deadline for when the cooldown will be over
                       instead of a time remaining so that a player's cooldown can actually
                       expire while they're disconnected now. We felt pausing cooldowns if a 
                       player disconnects felt a bit too punishing.
                    */
                    RescueState.CooldownRemaining[steamId] = until;
                    if (wasEjected)
                    {
                        RescueState.EjectedCooldownRemaining.Add(steamId);
                    }
                    else
                    {
                        RescueState.EjectedCooldownRemaining.Remove(steamId);
                    }

                    Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(player)} disconnected with {(until - DateTime.UtcNow).TotalMinutes:0.0} minute(s) remaining on their cooldown. Their cooldown will keep counting down while they're disconnected.");
                }
            }

            //Remove disconnected player from being blocked from spawn just to keep all the data organized.
            //All of the relevant blockings/cooldowns will be restored if they reconnect later.
            bool wasStillBlocked = RescueState.Blocked.Remove(player);
            RescueState.AwaitingSortie.Remove(player);
            RescueState.DeathCooldown.Remove(player);
            RescueState.StillFalling.Remove(player);

            /* If they were still ejected and awaiting rescue at the moment they disconnected,
               their old pilot body would otherwise just sit abandoned in the world forever
               once they eventually reconnect and spawn a fresh one. So, I'm destroying it from the 
               world here when they disconnect.
            */
            /*            if (wasStillBlocked)
                        {
                            EjectionHandler.RemoveLeftoverPilots(player);
                        }*/

            /* Remove player from ConnectedPlayers map because they disconnected, so there isn't any
               'Player' object for them until they reconnect. The SpawnCharacter harmony patch
                handles reassociating a player's steam id with their 'Player' object.
            */
            if (PlayerIdentityHelper.TryGetSteamId(player, out ulong disconnectedSteamId))
            {
                RescueState.ConnectedPlayers.Remove(disconnectedSteamId);
            }
        }

        public static void Postfix(FactionHQ __state)
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.CooldownSystem.Value) return;
            if (__state == null) return;

            string defeatMessage = "The last person on your team that wasn't on cooldown has abandoned all of you! There's nobody left that's not on cooldown! Mission failed!";
            DefeatHandler.CheckIfMissionFailed(__state, defeatMessage);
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

    /* In the lives system, this patch needs to grant newly-connected players all their lives.
       This does basically the same thing as the cooldown system patch, but it grants lives to 
       new players. Don't need to give players their lives back if they disconnect because that's
       already automatically tracked and keyed with their steam id. I need to do the same shit
       with the cooldown system because that'll simplify things a good amount.
    */
    [HarmonyPatch(typeof(NetworkManagerNuclearOption), "SpawnCharacter")]
    public static class LivesConnectionHandler
    {
        public static void Postfix(INetworkPlayer __0)
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.LivesSystem.Value) return;

            if (__0 == null) return;
            if (!PlayerHelper.TryGetPlayer<Player>(__0, out Player player) || player == null) return;

            if (!PlayerIdentityHelper.TryGetSteamId(player, out ulong steamId)) return;

            RescueState.ConnectedPlayers[steamId] = player;

            RescueState.PlayerNames[steamId] = PlayerIdentityHelper.GetPlayerDisplayName(player);

            if (!RescueState.PlayerLives.ContainsKey(steamId))
            {
                RescueState.PlayerLives[steamId] = Plugin.PlayerLives.Value;
                Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(player)} connected for the first time and was granted {Plugin.PlayerLives.Value} life/lives.");
            }

            MessageHandler.MessagePlayer(Welcome(), player);
        }

        private static string Welcome()
        {
            string fastMode = Plugin.FastMode.Value ? "FAST MODE" : "SLOW MODE";
            string rtbMsg = Plugin.FastMode.Value ? "\n• In this mode, you do NOT need to RTB to rescue a player. Just pick them up and they'll get their life back immediately!" :
                                                    "\n• In this mode, you MUST RTB after picking up an ejected pilot to rescue them and give them a life back!";

            var segments = new (string text, MessageHandler.Color color)[]
            {
                ("This is One Life Only: (Lives System + " + fastMode + ")", MessageHandler.Color.ORANGE),
                ("\n• You lose a life every time your pilot dies or ejects.", MessageHandler.Color.ORANGE),
                ("\n• If you eject, you can get a life back if one of your pilots in the field gets rescued.", MessageHandler.Color.ORANGE),
                (rtbMsg, MessageHandler.Color.ORANGE),
                ("\n• And if that doesn't happen, you have to wait for the life giver to grace you with a new life, which will happen every", MessageHandler.Color.ORANGE),
                ($" {Plugin.LifeGiverTimer.Value} minutes", MessageHandler.Color.WHITE),
                (" in this mission.", MessageHandler.Color.ORANGE),
                ("\n• For this mission, your max lives are set to", MessageHandler.Color.ORANGE),
                ($" {Plugin.PlayerLives.Value} lives.", MessageHandler.Color.WHITE)
            };

            string message = MessageHandler.BuildMessage(segments);
            
            return message;
        }
    }

    // Keeps ConnectedPlayers accurate.
    [HarmonyPatch(typeof(NetworkManagerNuclearOption), "OnServerDisconnect")]
    public static class LivesPlayerDisconnectedPatch
    {
        public static void Prefix(INetworkPlayer __0, out FactionHQ __state)
        {
            __state = null;

            if (!ServerDetection.IsServer) return;
            if (!Plugin.LivesSystem.Value) return;

            if (__0 == null) return;
            if (!PlayerHelper.TryGetPlayer<Player>(__0, out Player player) || player == null) return;

            // Capturing the disconnecting player's faction here, so the mod can check
            // if the player's faction is now in failstate.
            __state = player.HQ;

            if (PlayerIdentityHelper.TryGetSteamId(player, out ulong steamId))
            {
                RescueState.ConnectedPlayers.Remove(steamId);
            }
        }

        public static void Postfix(FactionHQ __state)
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.LivesSystem.Value) return;
            if (__state == null) return;

            string defeatMessage = "The last teammate with any lives on your team has abandoned you! Nobody left has any lives! Mission failed!";
            LivesDefeatHandler.CheckIfMissionFailed(__state, defeatMessage);
        }
    }
}