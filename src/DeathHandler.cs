using HarmonyLib;
using NuclearOption.Networking;
using System;
using System.Reflection;
using System.Threading.Tasks;

namespace OneLife
{
    /* Need to check if a pilot died in the cockpit in a sorta strange way, unless I find a better way later.
       This runs every time a pilot gets damaged while in the cockpit for any reason. So, when a pilot does get damaged while flying,
       I check to see if it was a lethal hit, and then put the player on death cooldown if it was.
       This basically checks for a player death BEFORE they had a chance to eject from the plane.
    */
    [HarmonyPatch(typeof(Pilot), "ApplyDamage")]
    public static class CockpitDeathHandler
    {
        /* hitPoints is private on Pilot - needed via reflection to calculate whether an
           incoming hit would be lethal, for the Force Eject On Lethal Hit feature below.
        */
        private static readonly FieldInfo HitPointsField = AccessTools.Field(typeof(Pilot), "hitPoints");

        /* This is a bit strange. Needing the prefix here allows the postfix function
           to know that they were already dead if they kept getting shot after they died.
           This ALSO prevents dublicate firings of the function when/if thier AI copilot(s)
           take damage and/or die after the player dies. There's some strange crap that
           happens if they keep getting shot after they die, and when the game registers
           their copilot(s) died after the player died, so I can prevent that fuckery
           from happening by also using the prefix.
           
           Also doing the force eject on lethal hit feature here. Any way a player can die
           has to go through this method, so I can intercept it here, prevent the player from
           dying, and then forcible ejecting them from the plane. This is the no-permadeath
           feature.
        */
        public static bool Prefix(Pilot __instance, float __0, float __1, float __2, float __3, out bool __state)
        {
            __state = __instance.dead;
            if (!Plugin.CooldownSystem.Value) return true;

            if (!Plugin.ForceEjectOnLethalHit.Value) return true;
            if (!ServerDetection.IsServer) return true;
            if (__instance.ejected || __instance.dead) return true;
            if (__instance.aircraft == null) return true;

            Pilot[] pilots = __instance.aircraft.pilots;
            Pilot playerPilot = (pilots?.Length > 0) ? pilots[0] : null;
            if (playerPilot != __instance) return true; // AI copilot - not this feature's concern

            Player player = __instance.aircraft.Player;
            if (player == null) return true;

            if (HitPointsField == null)
            {
                Plugin.Log.LogWarning("Couldn't find hitPoints via reflection. A game update may have broken it.");
                return true;
            }

            float currentHitPoints = (float)HitPointsField.GetValue(__instance);
            float totalDamage = __0 + __1 + __2 + __3;

            if (currentHitPoints - totalDamage >= 0) return true; // not lethal - normal processing

            Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(player)} took a lethal hit. Forcing an ejection instead of letting them die.");
            __instance.aircraft.StartEjectionSequence();

            return false; // skip ApplyDamage entirely - hitPoints never reduces, dead never gets set

            // return true;
        }

        public static void Postfix(Pilot __instance, bool __state)
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.CooldownSystem.Value) return;

            if (__state) return; // Already dead before this call. This was not the lethal hit.
            if (!__instance.dead) return; // This hit wasn't lethal
            if (__instance.aircraft == null) return;

            /* Needing to grab all pilots in the damaged player's aircraft and use that to figure out
               WHICH pilot died (player vs AI copilot). We don't want the AI copilot's death to cause
               the player to go onto cooldown.
            */
            Player player = __instance.aircraft.Player;

            Pilot[] pilots = __instance.aircraft.pilots;
            Pilot playerPilot = (pilots?.Length > 0) ? pilots[0] : null;

            if (playerPilot != __instance) return; // AI copilot in a player-controlled aircraft.

            if (player == null) return; // Stupid AI pilot, so who cares if they got shot??

            if (RescueState.DeathCooldown.ContainsKey(player)) return;

            RescueState.Blocked.Remove(player);
            RescueState.AwaitingSortie.Remove(player);

            DateTime cooldownUntil = Plugin.FastMode.Value ? DateTime.UtcNow.AddMinutes(Plugin.FastModeCooldownMinutes) : DateTime.UtcNow.AddMinutes(Plugin.DeathCooldownMinutes);
            RescueState.DeathCooldown[player] = cooldownUntil;

            string msg = $"{PlayerIdentityHelper.GetPlayerDisplayName(player)} was killed and is on cooldown!";
            MessageHandler.BroadcastToFaction(msg, player.HQ, MessageHandler.Color.ORANGE);

            int cooldown = Plugin.FastMode.Value ? Plugin.FastModeCooldownMinutes : Plugin.DeathCooldownMinutes;
            Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(player)} was killed in the cockpit and is blocked from selecting a new airframe for {cooldown} minute(s).");

            DefeatHandler.CheckIfMissionFailed(player.HQ);
        }
    }

    // This fires when a pilot dies AFTER ejecting and BEFORE they could be rescued.
    [HarmonyPatch(typeof(PilotDismounted), "KillPilot")]
    public static class KillPatch
    {
        public static bool Prefix(PilotDismounted __instance, out bool __state)
        {
            __state = true; //Assume a real kill and let the Postfix handle all the exceptions below.

            if (!ServerDetection.IsServer) return true;
            if (!Plugin.CooldownSystem.Value) return true;

            Player player = __instance.Networkplayer;
            if (player && RescueState.Blocked.Contains(player))
            {
                __state = false;
                return false; //Return false to make pilot invincible when they eject.
            }

            return true;
        }

        public static void Postfix(PilotDismounted __instance, bool __state)
        {
            if (!__state) return; //Return here to make pilot invincible. The Prefix should've already handled that.

            if (!ServerDetection.IsServer) return;
            if (!Plugin.CooldownSystem.Value) return;

            Player player = __instance.Networkplayer;
            if (player == null) return; // AI pilot so do nothing.

            string msg = $"{PlayerIdentityHelper.GetPlayerDisplayName(player)} was killed after ejecting and is on cooldown!";
            MessageHandler.BroadcastToFaction(msg, player.HQ, MessageHandler.Color.ORANGE);

            RescueState.Blocked.Remove(player);
            RescueState.AwaitingSortie.Remove(player);
            RescueState.StillFalling.Remove(player);

            /* Check to see if the player already has a cooldown so we don't reset it. Players
               were getting their cooldowns reset back to 20 minutes when they died waiting for rescue.
               We only want the players to suffer through a cooldown for a MAXIMUM of what the cooldown
               is set to. Some players were dying after ejecting close to when their cooldown was
               going to expire, only to have their cooldown reset when they died lol. This check here fixes it.
            */

            if (!RescueState.DeathCooldown.ContainsKey(player))
            {
                DateTime cooldownUntil = Plugin.FastMode.Value ? DateTime.UtcNow.AddMinutes(Plugin.FastModeCooldownMinutes) : DateTime.UtcNow.AddMinutes(Plugin.DeathCooldownMinutes);
                RescueState.DeathCooldown[player] = cooldownUntil;
            }

            int cooldown = Plugin.FastMode.Value ? Plugin.FastModeCooldownMinutes : Plugin.DeathCooldownMinutes;
            Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(player)} was killed while ejected and is blocked from selecting a new airframe for {cooldown} minute(s).");

            DefeatHandler.CheckIfMissionFailed(player.HQ);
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

    /* Dying and ejecting both cost a life. No need to track any pilots here because when you die,
       there's no PilotDismounted to track. Only ejections produce a PilotDismounted.
    */
    [HarmonyPatch(typeof(Pilot), "ApplyDamage")]
    public static class LivesCockpitDeathHandler
    {
        private static readonly FieldInfo HitPointsField = AccessTools.Field(typeof(Pilot), "hitPoints");
        public static bool Prefix(Pilot __instance, float __0, float __1, float __2, float __3, out bool __state)
        {
            __state = __instance.dead;

            if (!Plugin.LivesSystem.Value) return true;

            if (!Plugin.ForceEjectOnLethalHit.Value) return true;
            if (!ServerDetection.IsServer) return true;
            if (__instance.ejected || __instance.dead) return true;
            if (__instance.aircraft == null) return true;

            Pilot[] pilots = __instance.aircraft.pilots;
            Pilot playerPilot = (pilots?.Length > 0) ? pilots[0] : null;
            if (playerPilot != __instance) return true; // AI copilot. Not this feature's concern

            Player player = __instance.aircraft.Player;
            if (player == null) return true;

            if (HitPointsField == null)
            {
                Plugin.Log.LogWarning("Couldn't find hitPoints via reflection. A game update may have broken it.");
                return true;
            }

            float currentHitPoints = (float)HitPointsField.GetValue(__instance);
            float totalDamage = __0 + __1 + __2 + __3;

            if (currentHitPoints - totalDamage >= 0) return true; // not lethal

            Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(player)} took a lethal hit - forcing an ejection instead of letting them die.");
            __instance.aircraft.StartEjectionSequence();

            return false; // skip ApplyDamage entirely - hitPoints never reduces, dead never gets set

            //return true;
        }

        public static void Postfix(Pilot __instance, bool __state)
        {
            if (!ServerDetection.IsServer) return;
            if (!Plugin.LivesSystem.Value) return;

            if (__state) return; // Already dead before this call. This was not the lethal hit.
            if (!__instance.dead) return; // This hit wasn't lethal
            if (__instance.aircraft == null) return;

            Player player = __instance.aircraft.Player;

            Pilot[] pilots = __instance.aircraft.pilots;
            Pilot playerPilot = (pilots?.Length > 0) ? pilots[0] : null;

            if (playerPilot != __instance) return; // AI copilot in a player-controlled aircraft.

            if (player == null) return; // AI pilot, so who cares.

            if (!PlayerIdentityHelper.TryGetSteamId(player, out ulong steamId)) return;

            if (!RescueState.PlayerLives.TryGetValue(steamId, out int currentLives))
            {
                currentLives = Plugin.PlayerLives.Value; // In case finding them in the playerlives tracker doesn't work, fallback to getting max lives.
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

            Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(player)} was killed in the cockpit and lost a life ({remainingLives}/{Plugin.PlayerLives.Value} remaining).");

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

    /* Lives system counterpart. Blocks impact damage to an player's ejected pilot and all
       of their tracked pilots out in the field. The postfix is kind of a safety net that
       captures some potential edge cases like in case somebody ejects and somehow takes 
       fall damage and dies right before they can respawn, or a player's pilot that never got tracked 
       because getting a player's steam id failed for some reason. This postfix basically assures
       a player will still lose a life if that happens. Should never happen, but you know.....things happen.
    */
    [HarmonyPatch(typeof(PilotDismounted), "KillPilot")]
    public static class LivesKillPatch
    {
        public static bool Prefix(PilotDismounted __instance, out bool __state)
        {
            __state = true; // Assume a real kill and let the Postfix handle the exception below.

            if (!ServerDetection.IsServer) return true;
            if (!Plugin.LivesSystem.Value) return true;

            if (RescueState.EjectedPilotSteamIds.ContainsKey(__instance))
            {
                __state = false;
                return false; // invincible tracked field pilot
            }

            return true;
        }

        public static void Postfix(PilotDismounted __instance, bool __state)
        {
            //Execution shouldn't ever reach this point, but I'm going to do this anyways
            //to help try to prevent edge cases.
            if (!__state) return; //Was blocked by the prefix, so just return here to make pilto invincible.

            if (!ServerDetection.IsServer) return;
            if (!Plugin.LivesSystem.Value) return;

            Player player = __instance.Networkplayer;
            if (player == null) return; // AI pilot, so who cares.

            if (!PlayerIdentityHelper.TryGetSteamId(player, out ulong steamId)) return; // can't identify who to take lives from.

            if (!RescueState.PlayerLives.TryGetValue(steamId, out int currentLives))
            {
                currentLives = Plugin.PlayerLives.Value; // In case finding them in the playerlives tracker doesn't work, fallback to getting max lives.
            }

            //If by some godly miracle execution ever gets here, then I guess the player got lucky enough
            //to be cursed, so you're losing a life.
            int remainingLives = Math.Max(0, currentLives - 1);
            RescueState.PlayerLives[steamId] = remainingLives;

            MessageHandler.MessagePlayer($"You lost a life in some weird way! You have {remainingLives} remaining", steamId, MessageHandler.Color.RED);

            Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(player)} died from fall/impact damage while untracked and lost a life ({remainingLives}/{Plugin.PlayerLives.Value} remaining).");

            LifeGiverHandler.EnsureTimerRunning(steamId);

            LivesDefeatHandler.CheckIfMissionFailed(player.HQ);
        }
    }
}