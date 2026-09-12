using HarmonyLib;
using NuclearOption.Networking;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace OneLife
{
    /* Detecting ejections was weird and I still don't think I have it quite right, but this is working for now.
       Uses the OnStartServer() function because this function still runs the PilotDismounted.Setup() function handling
       all of the pilot ejection physics. It also seems to be the only function that runs immediately upon ejection
       and is also a Mirage function, so it's basically guaranteed to be more stable. Plus, it's less likely to get renamed
       in a future game update. So using this function will help prevent the mod from breaking in a future game update.
       It'll probably still break, though, TBH lol.
    */
    [HarmonyPatch(typeof(PilotDismounted), "OnStartServer")]

    /* This handler needs to check for multiple types of ejections:
     * While flying (wether you got shot down or not is irrelevant)
     * While stationary on the ground in or near a friendly airbase
     * While doing a sortie
       
       They all have their own detection logic.
    */
    public static class EjectionHandler
    {
        public static void Postfix(PilotDismounted __instance)
        {
            //If this code isn't running on the server-side, then don't run.
            if (!ServerDetection.IsServer) return;
            if (!Plugin.CooldownSystem.Value) return;

            Player player = __instance.Networkplayer;
            if (player == null)
            {
                /* This removes the AI pilot(s) from your plane when you eject. Had an issue where a player ejected (with their AI co-pilot),
                   and somebody rescued their AI pilot and not them by accident lol.
                   Considering this mod REQUIRES you to rescue players to get them back (unless their cooldown times out),
                   and since there is no visual difference between AI pilots and player pilots, I just decided to derezz
                   the AI pilot when they all eject from the aircraft.

                   Apparently, this was also causing an issue where ANY AI pilots that were intentionally placed on the ground
                   in the mission editor would also get nuked. So, the fix here was to just check if the AI pilot has an aircraft
                   associated with it. If so, we kill it because it was an AI that ejected from an aircraft with the player. Manually
                   placed pilots from the mission editor don't have an aircraft associated with them, so I can just check that to
                   differentiate between AI ejected pilots and ones intentionally placed on the ground in the mission editor.
                */

                if (!__instance.parentUnit.IsValid)
                {
                    Plugin.Log.LogInfo("This AI pilot isn't attached to any particular aircraft, so we leave it alone in case the pilot was placed there intentionally in the mission editor.");
                    return;
                }
                UnityEngine.Object.Destroy(__instance.gameObject); //DIE YOU FUCKING AI PILOT!!
                return;
            }

            /* Check if player landed under safe conditions (basically same as a sortie)
             * Plane is on the ground
             * Plane isn't moving (or at least less than the threshold defined above)
             * Player ejected in or near a friendly airbase
               In this instance, we don't want to punish them. This is so that players who spawned and haven't taken off yet
               can eject to change their loadout if they need or forgot to before they spawned.
            */
            if (IsSafeLandedDismount(__instance, player))
            {
                Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(player)} dismounted under safe conditions. YIPPEE!!");
                return;
            }

            /* Otherwise, they ejected in midair for whatever reason:
             * To save themselves after getting shot
             * To spite the person they rescued
             * For shits and giggles
            */
            RescueState.Blocked.Add(player);
            RescueState.StillFalling.Add(player);
            RescueState.EjectedPilots[player] = __instance;

            /* Save the steam ID of the player that ejected right here while the reference is still valid
               to fix a bug that prevented players being able to be rescued if they ejected, disconnected,
               reconnected, and then got picked up by a player. This fixes it.
            */
            if (PlayerIdentityHelper.TryGetSteamId(player, out ulong ejectedSteamId))
            {
                RescueState.EjectedPilotSteamIds[__instance] = ejectedSteamId;
            }

            DateTime timeoutUntil = Plugin.FastMode.Value ? DateTime.UtcNow.AddMinutes(Plugin.FastModeCooldownMinutes) : DateTime.UtcNow.AddMinutes(Plugin.DeathCooldownMinutes); ;
            if (!RescueState.DeathCooldown.ContainsKey(player))
            {
                RescueState.DeathCooldown[player] = timeoutUntil;
            }

            int cooldown = Plugin.FastMode.Value ? Plugin.FastModeCooldownMinutes : Plugin.DeathCooldownMinutes;
            Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(player)} ejected. Blocked from selecting a new airframe until rescued, or for up to {cooldown} minute(s) if no one gets to them first.");

            DefeatHandler.CheckIfMissionFailed(player.HQ);
        }

        //Checks if player is still on the ground, not moving, within or near a friendly airbase.
        internal static bool IsSafeLandedDismount(PilotDismounted pilotDismounted, Player player)
        {
            if (player.HQ == null) return false;

            if (!UnitRegistry.TryGetUnit<Aircraft>(pilotDismounted.parentUnit, out Aircraft aircraft) || aircraft == null)
            {
                return false; // Can't get an aircraft for whatever reason, so just block the execution.
            }

            if (!aircraft.IsLanded()) return false;
            if (aircraft.speed > Plugin.StationarySpeedThreshold) return false;
            if (!player.HQ.AnyNearAirbase(aircraft.transform.position, out _)) return false;

            return true;
        }

        /* This function removes all player pilots scattered all over the map once their player's cooldown expires.
           Hopefully this will help keep the map clean and devoid of tons of soulless pilots.
        */
        internal static void RemoveLeftoverPilots(Player player)
        {
            if (RescueState.EjectedPilots.TryGetValue(player, out PilotDismounted pilotDismounted))
            {
                if (pilotDismounted != null)
                {
                    UnityEngine.Object.Destroy(pilotDismounted.gameObject);
                }
                RescueState.EjectedPilots.Remove(player);
            }
        }
    }

    /* The Alkyon uses a different method for ejections. It uses an EscapeCapsule object that detaches from
        the plane when you eject, and thus, uses a different ejection method from all other aircraft. So, this
        is just the patch that handles ejections purely for the Alkyon for now until another aircraft comes out
        that may use this same ejection function.

        Had to change this to RpcEscapeCapsule instead of the old EscapeCapsule.StartEjection function
        because apparently the latter one only runs client-side. If the function never runs server-side
        then players wouldn't lose a life or go on cooldown if they ejected while playing on a dedicated
        server. I've noticed a pattern where functions that start with 'Rpc' are generally only run
        client-side and ones that start with 'Cmd' are ones that run server-side, and EscapeCapsule.StartEjection
        is one of those that gets called by a method that starts with 'Rpc', and that's true all the way
        up the call chain. Now, this method starts with 'Rpc', but further up the call chain, it gets called
        by a 'Cmd' function, so I know this function still runs server-side even though it's prefixed 'Rpc'.
     */
    [HarmonyPatch(typeof(Aircraft), "RpcEscapeCapsule")]
    public static class AlkyonEjectionHandler
    {
        public static void Postfix(Aircraft __instance)
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.CooldownSystem.Value) return;

            Player player = __instance.Player;
            if (player == null) return; //AI copilot

            RescueState.Blocked.Add(player);
            RescueState.StillFalling.Add(player);

            if (!RescueState.DeathCooldown.ContainsKey(player))
            {
                DateTime timeUntil = Plugin.FastMode.Value ? DateTime.UtcNow.AddMinutes(Plugin.FastModeCooldownMinutes) : DateTime.UtcNow.AddMinutes(Plugin.DeathCooldownMinutes);
                RescueState.DeathCooldown[player] = timeUntil;
            }

            int cooldown = Plugin.FastMode.Value ? Plugin.FastModeCooldownMinutes : Plugin.DeathCooldownMinutes;
            Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(player)} ejected via escape capsule (Alkyon AB-4). Blocked from selecting a new airframe until rescued, or for up to {cooldown} minute(s) if no one gets to them first.");

            DefeatHandler.CheckIfMissionFailed(player.HQ);
        }
    }

    // This hopefully makes players invincible after they eject and are waiting for rescue.
    [HarmonyPatch(typeof(PilotDismounted), "TakeDamage")]
    public static class EjectedInvincibilityTakeDamagePatch
    {
        public static bool Prefix(PilotDismounted __instance)
        {
            if (!ServerDetection.IsServer) return true;
            if (!Plugin.CooldownSystem.Value) return true;

            Player player = __instance.Networkplayer;

            //Don't make AI ejected pilots invincible. There shouldn't be any anyways because I'm derezzing them upon ejecting, but I'll do this just in case.
            if (player == null) return true;

            //If player is in the "Blocked" dictionary, that means they're ejected and waiting for rescue,
            //so checking for this and returning false SHOULD hopefully avoid damage to a player after they eject.
            //Might cause some weird crap, but that's what testing is for lmao.
            if (RescueState.Blocked.Contains(player)) return false;

            return true;
        }
    }

    // This hopefully makes players invincible after they eject and are waiting for rescue.
    [HarmonyPatch(typeof(PilotDismounted), "ApplyDamage")]
    public static class EjectedInvincibilityApplyDamagePatch
    {
        public static bool Prefix(PilotDismounted __instance)
        {
            if (!ServerDetection.IsServer) return true;
            if (!Plugin.CooldownSystem.Value) return true;

            Player player = __instance.Networkplayer;

            //Don't make AI ejected pilots invincible. There shouldn't be any anyways because I'm derezzing them upon ejecting, but I'll do this just in case.
            if (player == null) return true;

            //If player is in the "Blocked" dictionary, that means they're ejected and waiting for rescue,
            //so checking for this and returning false SHOULD hopefully avoid damage to a player after they eject.
            //Might cause some weird crap, but that's what testing is for lmao.
            if (RescueState.Blocked.Contains(player)) return false;

            return true;
        }
    }

    /* Need to do this instead of directly patching the CheckLanded() function because its
       data members are private... So this little workaround works because the CheckLanded()
       function fires off CheckForCapture() immediately after a pilot lands after ejecting and parachuting down.
       I hope this will continue to work well lol.
    */
    [HarmonyPatch(typeof(PilotDismounted), "CheckForCapture")]
    public static class LandingDetectionPatch
    {
        public static void Prefix(PilotDismounted __instance)
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.CooldownSystem.Value) return;

            Player player = __instance.Networkplayer;
            if (player == null) return;

            RescueState.StillFalling.Remove(player);
        }
    }

    /* OnDestroy() runs every time a unit gets destroyed and despawned for any reason:
     * Captured by enemy
     * Rescued by friendly AI
     * Killed after ejecting
     * Rescued by a friendly airbase
     * Maybe more I'm not aware of
       
       This is basically being used to detect and implement player-rescuing-player mechanics.
    */
    [HarmonyPatch(typeof(Unit), "OnDestroy")]
    public static class EjectionBlockEndPatch
    {
        public static void Postfix(Unit __instance)
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.CooldownSystem.Value) return;
            if (!(__instance is PilotDismounted pilotDismounted)) return; //Make sure object is a pilot

            RescueState.EjectedPilotSteamIds.Remove(pilotDismounted);

            Player player = pilotDismounted.Networkplayer;
            if (player == null) return; //No AI pilots here

            RescueState.EjectedPilots.Remove(player);

            if (RescueState.AwaitingSortie.Contains(player))
            {
                // An actual player-rescuing-player stuff and the rescued pilot is now waiting 
                // for their rescuer to do a successful sortie.
                return;
            }

            if (RescueState.Blocked.Remove(player))
            {
                /* This needs to be cleared here otherwise a player who is rescued by friendly airbase
                   would get put on cooldown, and we don't want that.
                */
                RescueState.DeathCooldown.Remove(player);
                RescueState.StillFalling.Remove(player);

                Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(player)} walked back to airbase. Not blocking");
            }
        }
    }

    /* Basically prevents players from respawning if they have a cooldown
       from dying or from waiting for rescue. 
    */
    [HarmonyPatch(typeof(Spawner), "AllowedToSpawn")]
    public static class SpawnBlockPatch
    {
        public static bool Prefix(Player __3, ref bool __result)
        {
            if (!ServerDetection.IsServer) return true;
            if (!Plugin.CooldownSystem.Value) return true;
            if (__3 == null) return true;

            if (RescueState.Blocked.Contains(__3))
            {
                // Check if they are ejected and still waiting to be rescued.
                if (RescueState.DeathCooldown.TryGetValue(__3, out DateTime timeoutUntil) &&
                    DateTime.UtcNow < timeoutUntil)
                {
                    NotifyStillWaiting(__3, timeoutUntil, stillEjected: true);
                    __result = false;
                    return false;
                }

                //Otherwise, let them spawn YIPPEE
                RescueState.Blocked.Remove(__3);
                RescueState.AwaitingSortie.Remove(__3);
                RescueState.DeathCooldown.Remove(__3);
                RescueState.StillFalling.Remove(__3);
                EjectionHandler.RemoveLeftoverPilots(__3);

                Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(__3)}'s eject timeout expired before anyone rescued them. Unblocking...");

                return true;
            }

            //Check if they're on a death cooldown.
            if (RescueState.DeathCooldown.TryGetValue(__3, out DateTime cooldownUntil))
            {
                if (DateTime.UtcNow < cooldownUntil)
                {
                    NotifyStillWaiting(__3, cooldownUntil, stillEjected: false);
                    __result = false;
                    return false;
                }

                // Cooldown expired.
                RescueState.DeathCooldown.Remove(__3);
            }

            return true;
        }

        private static void NotifyStillWaiting(Player player, DateTime until, bool stillEjected)
        {
            double minutesLeft = (until - DateTime.UtcNow).TotalMinutes;
            string message = stillEjected ? $"You're still waiting to be rescued! You'll be able to respawn in {minutesLeft:0} minute(s) if no one rescues you first." : $"You're still on cooldown! {minutesLeft:0} minute(s) remaining before you can respawn.";

            MessageHandler.MessagePlayer(message, player, MessageHandler.Color.ORANGE);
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
    /* Every ejection costs the player a life. Every time they eject, they leave an invincible
       pilot out in the field that can be rescued to give a life back to that player. Also uses
       the IsSafeLandedDismount logic so players ejecting safely at an airbase don't lose a life.
    */
    [HarmonyPatch(typeof(PilotDismounted), "OnStartServer")]
    public static class LivesEjectionHandler
    {
        public static void Postfix(PilotDismounted __instance)
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.LivesSystem.Value) return;

            Player player = __instance.Networkplayer;
            if (player == null)
            {
                // Same as the cooldown logic above that prevents manually-placed AI pilots from
                // getting deleted.
                if (!__instance.parentUnit.IsValid) return;
                UnityEngine.Object.Destroy(__instance.gameObject);
                return;
            }

            if (EjectionHandler.IsSafeLandedDismount(__instance, player))
            {
                Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(player)} dismounted under safe conditions. YIPPEE!!");
                return;
            }

            if (!PlayerIdentityHelper.TryGetSteamId(player, out ulong steamId)) return;
            
            // Refresh their cached display name right before creating a trackable field
            // pilot - see RescueState.LastKnownPlayerName for the full reasoning.
            RescueState.PlayerNames[steamId] = PlayerIdentityHelper.GetPlayerDisplayName(player);

            //Protect against the disconnect/reconnect bug before rescue.
            RescueState.EjectedPilotSteamIds[__instance] = steamId;

            /* Skip removing a life if they already lost a life from when they ejected from the
               Alkyon. Since the Alkyon uses a different type of ejection, a life is deducted
               the instant they eject, but this function will run when the escape pod lands
               on the ground and they'll lose a SECOND life when that happens unless I do this
               check here.
            */
            bool alreadyChargedByAlkyon = RescueState.AlkyonAwaitingLanding.Remove(steamId);

            if (!alreadyChargedByAlkyon)
            {
                if (!RescueState.PlayerLives.TryGetValue(steamId, out int currentLives))
                {
                    currentLives = Plugin.PlayerLives.Value; // shouldn't normally happen - ConnectionHandler grants their starting lives on connect
                }

                int remainingLives = Math.Max(0, currentLives - 1);
                RescueState.PlayerLives[steamId] = remainingLives;

                string playerName = PlayerIdentityHelper.GetPlayerDisplayName(player);

                var segments = new (string text, MessageHandler.Color color)[]
                {
                    ($"{playerName}", MessageHandler.Color.ORANGE),
                    (" lost a life", MessageHandler.Color.RED),
                    ($" and has {remainingLives} left!", MessageHandler.Color.ORANGE)
                };

                string message = MessageHandler.BuildMessage(segments);

                MessageHandler.BroadcastToFaction(message, steamId, MessageHandler.Color.ORANGE);

                if (remainingLives == 0) BroadcastPlayerZeroLives(player);

                Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(player)} lost a life ({remainingLives}/{Plugin.PlayerLives.Value} remaining).");
            }

            if (!RescueState.PilotsInField.TryGetValue(steamId, out List<PilotDismounted> fieldPilots))
            {
                fieldPilots = new List<PilotDismounted>();
                RescueState.PilotsInField[steamId] = fieldPilots;
            }
            fieldPilots.Add(__instance);

            LifeGiverHandler.EnsureTimerRunning(steamId);

            LivesDefeatHandler.CheckIfMissionFailed(player.HQ);
        }

        public static async Task BroadcastPlayerZeroLives(Player player)
        {
            await Task.Delay(3000);

            string playerName = PlayerIdentityHelper.GetPlayerDisplayName(player);
            string message = $"{playerName} has lost all of their lives! Go rescue their pilots out in the field if there are any!";
            MessageHandler.BroadcastToFaction(message, player.HQ, MessageHandler.Color.RED);
        }
    }

    /* The Lives system counterpart to cooldown's Alkyon ejection stuffs. This removes a life
       from the player as soon as the escape pod detaches from the Alkyon, since that's the 
       moment the player initiated an ejection. Needs to add an entry to AlkyonAwaitingLanding
       so that the player doesn't lose a SECOND life when the escape pod lands on the ground.
        
       Had to change this to RpcEscapeCapsule instead of the old EscapeCapsule.StartEjection function
       because apparently the latter one only runs client-side. If the function never runs server-side
       then players wouldn't lose a life or go on cooldown if they ejected while playing on a dedicated
       server. I've noticed a pattern where functions that start with 'Rpc' are generally only run
       client-side and ones that start with 'Cmd' are ones that run server-side, and EscapeCapsule.StartEjection
       is one of those that gets called by a method that starts with 'Rpc', and that's true all the way
       up the call chain. Now, this method starts with 'Rpc', but further up the call chain, it gets called
       by a 'Cmd' function, so I know this function still runs server-side even though it's prefixed 'Rpc'.
       
       This fix was needed so that the Alkyon will immediately deduct a life upon ejection. With the bug,
       players were only getting their life deducted when the escape capsule landed on the ground, and set off
       the OnStartServer function afterwards.
    */
    [HarmonyPatch(typeof(Aircraft), "RpcEscapeCapsule")]
    public static class LivesAlkyonEjectionHandler
    {
        public static void Postfix(Aircraft __instance)
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.LivesSystem.Value) return;

            Player player = __instance.Player;
            if (player == null) return; //AI copilot

            if (!PlayerIdentityHelper.TryGetSteamId(player, out ulong steamId)) return;

            // Refresh their cached display name right before creating a trackable field
            // pilot - see RescueState.LastKnownPlayerName for the full reasoning.
            RescueState.PlayerNames[steamId] = PlayerIdentityHelper.GetPlayerDisplayName(player);

            if (!RescueState.PlayerLives.TryGetValue(steamId, out int currentLives))
            {
                currentLives = Plugin.PlayerLives.Value; // shouldn't normally happen - ConnectionHandler grants their starting lives on connect
            }

            int remainingLives = Math.Max(0, currentLives - 1);
            RescueState.PlayerLives[steamId] = remainingLives;

            RescueState.AlkyonAwaitingLanding.Add(steamId);

            string playerName = PlayerIdentityHelper.GetPlayerDisplayName(player);

            var segments = new (string text, MessageHandler.Color color)[]
                {
                    ($"{playerName}", MessageHandler.Color.ORANGE),
                    (" lost a life", MessageHandler.Color.RED),
                    ($" and has {remainingLives} left!", MessageHandler.Color.ORANGE)
                };
            string message = MessageHandler.BuildMessage(segments);

            MessageHandler.BroadcastToFaction(message, steamId, MessageHandler.Color.ORANGE);


            if (remainingLives == 0) BroadcastPlayerZeroLives(player);

            Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(player)} ejected via escape capsule from Alkyon and lost a life ({remainingLives}/{Plugin.PlayerLives.Value} remaining).");

            LifeGiverHandler.EnsureTimerRunning(steamId);

            LivesDefeatHandler.CheckIfMissionFailed(player.HQ);
        }

        public static async Task BroadcastPlayerZeroLives(Player player)
        {
            await Task.Delay(3000);

            string playerName = PlayerIdentityHelper.GetPlayerDisplayName(player);
            string message = $"{playerName} has lost all of their lives! Go rescue their pilots out in the field if there are any!";
            MessageHandler.BroadcastToFaction(message, player.HQ, MessageHandler.Color.RED);
        }
    }

    // Makes a tracked field pilot invincible while it's out waiting to be rescued.
    [HarmonyPatch(typeof(PilotDismounted), "TakeDamage")]
    public static class LivesInvincibilityTakeDamagePatch
    {
        public static bool Prefix(PilotDismounted __instance)
        {
            if (!ServerDetection.IsServer) return true;
            if (!Plugin.LivesSystem.Value) return true;

            if (RescueState.EjectedPilotSteamIds.ContainsKey(__instance)) return false;

            return true;
        }
    }

    // Same as above, for the other damage path.
    [HarmonyPatch(typeof(PilotDismounted), "ApplyDamage")]
    public static class LivesInvincibilityApplyDamagePatch
    {
        public static bool Prefix(PilotDismounted __instance)
        {
            if (!ServerDetection.IsServer) return true;
            if (!Plugin.LivesSystem.Value) return true;

            if (RescueState.EjectedPilotSteamIds.ContainsKey(__instance)) return false;

            return true;
        }
    }

    /* Whenever a player's pilot out in the field gets destroyed for any reason, this makes
       sure that pilot isn't left orphaned in either of the tracking data structures.
    */
    [HarmonyPatch(typeof(Unit), "OnDestroy")]
    public static class LivesFieldPilotCleanup
    {
        public static void Postfix(Unit __instance)
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.LivesSystem.Value) return;
            if (!(__instance is PilotDismounted pilotDismounted)) return;

            if (RescueState.EjectedPilotSteamIds.TryGetValue(pilotDismounted, out ulong steamId))
            {
                RescueState.EjectedPilotSteamIds.Remove(pilotDismounted);

                if (RescueState.PilotsInField.TryGetValue(steamId, out List<PilotDismounted> fieldPilots))
                {
                    fieldPilots.Remove(pilotDismounted);
                }

                /* If execution reaches this point, then that means the pilot object was destroyed for
                   some other reason. In this case, it's because a friendly airbase rescued the pilot,
                   so we need to give the player a life back for being rescued.
                */

                GiveLifeBackForAirbaseRescue(steamId);
            }
        }

        private static void GiveLifeBackForAirbaseRescue(ulong steamId)
        {
            if (!RescueState.PlayerLives.TryGetValue(steamId, out int currentLives)) return;

            int newLives = Math.Min(currentLives + 1, Plugin.PlayerLives.Value);
            RescueState.PlayerLives[steamId] = newLives;

            LifeGiverHandler.StopTimerIfAtMax(steamId);

            bool isConnected = RescueState.ConnectedPlayers.TryGetValue(steamId, out Player player) && player != null;
            string playerName = isConnected ? PlayerIdentityHelper.GetPlayerDisplayName(player) : "Unknown";

            MessageHandler.MessagePlayer($"You were rescued by a friendly airbase! You got a life back. You have {newLives} now!", steamId, MessageHandler.Color.GREEN);
            MessageHandler.BroadcastToFaction($"One of {playerName}'s pilots was rescued by a friendly airbase!", steamId);

            if (isConnected)
            {
                Plugin.Log.LogInfo($"{playerName} was rescued by a friendly airbase and got a life back ({newLives}/{Plugin.PlayerLives.Value}).");
            }
            else
            {
                Plugin.Log.LogInfo($"A disconnected player was rescued by a friendly airbase and got a life back ({newLives}/{Plugin.PlayerLives.Value}).");
            }
        }
    }

    // Blocks respawning while a player is out of lives.
    [HarmonyPatch(typeof(Spawner), "AllowedToSpawn")]
    public static class LivesSpawnBlockPatch
    {
        public static bool Prefix(Player __3, ref bool __result)
        {
            if (!ServerDetection.IsServer) return true;
            if (!Plugin.LivesSystem.Value) return true;
            if (__3 == null) return true;

            if (!PlayerIdentityHelper.TryGetSteamId(__3, out ulong steamId)) return true;

            if (RescueState.PlayerLives.TryGetValue(steamId, out int lives) && lives <= 0)
            {
                NotifyOutOfLives(__3, steamId);
                __result = false;
                return false;
            }

            return true;
        }

        private static void NotifyOutOfLives(Player player, ulong steamId)
        {
            // Include how long until the Life Giver gives the player a new life.
            string message;
            if (RescueState.NextLifeGrantTime.TryGetValue(steamId, out DateTime nextGrant))
            {
                double minutesRemaining = Math.Max(0, (nextGrant - DateTime.UtcNow).TotalMinutes);
                message = $"You're out of lives! The Life Giver will grant you one in {minutesRemaining:0.0} minute(s), or just wait for one of your pilots to be rescued.";
            }
            else
            {
                // In case the player's timer info can't be found for some reason.
                message = "You're out of lives! Wait to be rescued, or for the Life Giver to grant you one back.";
            }

            MessageHandler.MessagePlayer(message, player, MessageHandler.Color.ORANGE);
        }
    }

    /* Gets called whenever an aircrafct spawns. This just sends a message to players telling them
       how many lives they have left when they do spawn. Also, coincidentally, this also works for
       carrier hangar spawns, and only shows the message once the animation finishes and the player's
       camera perspective returns to inside the cockpit. I LOVE IT!!
    */
    [HarmonyPatch(typeof(Spawner), "SpawnAircraft")]
    public static class LivesSpawnNotification
    {
        public static void Postfix(Player player)
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.LivesSystem.Value) return;

            if (!PlayerIdentityHelper.TryGetSteamId(player, out ulong steamId)) return;

            if (!RescueState.PlayerLives.TryGetValue(steamId, out int lives)) return;

            MessageHandler.MessagePlayer(player, ("You currently have", MessageHandler.Color.ORANGE),
                                                 ($" {lives} life/lives", MessageHandler.Color.WHITE),
                                                 (" remaining. Good luck out there, pilot! o7", MessageHandler.Color.ORANGE));
        }
    }

    /*[HarmonyPatch(typeof(Spawner), "TrySpawnAircraft", new Type[] { typeof(Airbase), typeof(AircraftDefinition), typeof(LiveryKey), typeof(NuclearOption.SavedMission.Loadout), typeof(float), typeof(Mirage.INetworkPlayer) })]
    public static class LivesSpawnNotificationPatch
    {
        public static void Postfix(Mirage.INetworkPlayer __5, Airbase.TrySpawnResult __result)
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.LivesSystem.Value) return;
            if (!__result.Allowed) return;

            if (!PlayerHelper.TryGetPlayer<Player>(__5, out Player player) || player == null) return;
            if (!PlayerIdentityHelper.TryGetSteamId(player, out ulong steamId)) return;

            if (!RescueState.PlayerLives.TryGetValue(steamId, out int lives)) return;

            MessageHandler.MessagePlayer($"You currently have {lives} life/lives remaining.", player, MessageHandler.Color.ORANGE);
        }
    }*/
    /* The "Life Giver" grants individual players new lives when ever the player has fewer than the max
       number of lives (host-configurable) AND will do so every X number of minutes (also host-configurable).
       The timer stops and resets as soon as a player has the max number of lives, and also removes the oldest
       player's pilot out in the field when it grants the player a new life. The timer is per-player.
    */
    internal static class LifeGiverHandler
    {
        private static readonly HashSet<ulong> activeTimers = new HashSet<ulong>();
        private static readonly Dictionary<ulong, CancellationTokenSource> cancellationSources = new Dictionary<ulong, CancellationTokenSource>();

        internal static void EnsureTimerRunning(ulong steamId)
        {
            if (activeTimers.Contains(steamId)) return;
            if (!RescueState.PlayerLives.TryGetValue(steamId, out int lives) || lives >= Plugin.PlayerLives.Value) return;

            activeTimers.Add(steamId);

            CancellationTokenSource cts = new CancellationTokenSource();
            cancellationSources[steamId] = cts;
            RunTimer(steamId, cts.Token);
        }

        private static async Task RunTimer(ulong steamId, CancellationToken token)
        {
            try
            {
                while (true)
                {
                    RescueState.NextLifeGrantTime[steamId] = DateTime.UtcNow.AddMinutes(Plugin.LifeGiverTimer.Value);

                    await Task.Delay(Plugin.LifeGiverTimer.Value * 60000, token);

                    if (!RescueState.PlayerLives.TryGetValue(steamId, out int currentLives))
                    {
                        StopTimer(steamId);
                        return; // no longer tracked at all because of mission restart.
                    }

                    if (currentLives >= Plugin.PlayerLives.Value)
                    {
                        StopTimer(steamId);
                        return; // already at max, so stop the timer.
                    }

                    int newLives = Math.Min(currentLives + 1, Plugin.PlayerLives.Value);
                    RescueState.PlayerLives[steamId] = newLives;

                    if (RescueState.PilotsInField.TryGetValue(steamId, out List<PilotDismounted> fieldPilots) && fieldPilots.Count > 0)
                    {
                        PilotDismounted oldest = fieldPilots[0];
                        fieldPilots.RemoveAt(0);
                        RescueState.EjectedPilotSteamIds.Remove(oldest);

                        if (oldest != null)
                        {
                            UnityEngine.Object.Destroy(oldest.gameObject);
                        }
                    }

                    string message = $"The Life Giver has granted you a life back! You have {newLives} now!";
                    MessageHandler.MessagePlayer(message, steamId, MessageHandler.Color.GREEN);

                    if (RescueState.ConnectedPlayers.TryGetValue(steamId, out Player player) && player != null)
                    {
                        Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(player)} was granted a life back by the Life Giver ({newLives}/{Plugin.PlayerLives.Value}).");
                    }

                    if (newLives >= Plugin.PlayerLives.Value)
                    {
                        StopTimer(steamId);
                        return; // reached max - stop
                    }

                    // Still below max so loop and count down again.
                }
            }
            catch (TaskCanceledException e)
            {
                Plugin.Log.LogInfo($"{e.Message}");
            }
        }

        // Stops and removes a player's timer.
        internal static void StopTimer(ulong steamId)
        {
            if (cancellationSources.TryGetValue(steamId, out CancellationTokenSource cts))
            {
                cts.Cancel();
                cts.Dispose();
                cancellationSources.Remove(steamId);
            }

            activeTimers.Remove(steamId);
            RescueState.NextLifeGrantTime.Remove(steamId);
        }

        // Called when a player receives a life after one of their pilots was rescued.
        internal static void StopTimerIfAtMax(ulong steamId)
        {
            if (!RescueState.PlayerLives.TryGetValue(steamId, out int lives) || lives < Plugin.PlayerLives.Value) return;

            StopTimer(steamId);
        }

        // Cancels and deletes ALL life giver timers, which is called on mission start.
        internal static void ResetAllTimers()
        {
            foreach (CancellationTokenSource cts in cancellationSources.Values)
            {
                cts.Cancel();
                cts.Dispose();
            }

            cancellationSources.Clear();
            activeTimers.Clear();
            RescueState.NextLifeGrantTime.Clear();
        }
    }
}