using HarmonyLib;
using NuclearOption.Networking;
using System.Reflection;
using UnityEngine;

namespace OneLife
{
    /* Detects when a player gets captured or rescued by an AI.
       Apparently, the game doesn't use different functions for that. It runs the same "Capture" function,
       and uses other information like the capturing unit's and captured unit's faction to determine
       if it was a capture or a rescue.
    */
    [HarmonyPatch(typeof(PilotDismounted), "Capture")]
    public static class CaptureHandler
    {
        // Had to do reflection here to force the game to rescan for eligible rescue candidates.
        private static readonly FieldInfo CheckForCapture = AccessTools.Field(typeof(PilotDismounted), "checkingForCapture");
        private static readonly MethodInfo CheckLanded = AccessTools.Method(typeof(PilotDismounted), "CheckLanded");

        public static bool Prefix(PilotDismounted __instance, ref Unit capturingUnit)
        {
            //Needs to not run on the client, so returns if this instance isn't a server.
            if (!ServerDetection.IsServer) return true;

            if (capturingUnit == null) return true;

            //Enemy capture attempt
            if (capturingUnit.NetworkHQ != __instance.NetworkHQ)
            {
                Plugin.Log.LogInfo("Blocked an enemy capture attempt.");
                CheckCaptureAgain(__instance);
                return false; //Return to block the capture.
            }

            //Friendly AI rescue attempt.
            Aircraft rescuerAircraft = capturingUnit as Aircraft;
            if (rescuerAircraft == null || rescuerAircraft.Player == null)
            {
                Aircraft playerRescuer = FindNearbyPlayerRescuer(__instance);
                if (playerRescuer != null)
                {
                    Plugin.Log.LogInfo($"A friendly AI rescue attempt was redirected to {playerRescuer.Player.GetDisplayName(PlayerNameContext.Other)}!");
                    capturingUnit = playerRescuer;
                    return true; // let Capture() proceed normally with the player substituted in
                }

                Plugin.Log.LogInfo("Blocked a friendly AI rescue attempt.");
                CheckCaptureAgain(__instance);
                return false;
            }

            //Otherwise, this is a rescue by ONLY a friendly player.
            return true;
        }

        /* Ok so this is weird. The game periodically causes pilots on the ground that're rescuable
           to scan around for anything nearby that can rescue or capture them. If it finds something,
           it'll let that unit either rescue or capture them (depending on the player's and unit's faction).
           The game doesn't use different functions for this. The single Capture function handles it
           and just differentiates whether ir was a rescue or a capture based on both of thier factions.
           Furthermore, the function also has no clue if the rescuing or capturing failed or not. There
           are no flags that the function can use to determine if it executed successfully, so it just
           runs once, and will never run again if it finds an eligible rescue candidate and does the whole
           rescue/capture thing. This is an issue because if a friendly AI tries to rescue a player,
           but is unable to because this mod blocks AI rescues, the game has no clue that it was blocked,
           and the "scanning for eligible rescue units" never ever fires again! This means that if an AI
           tried to rescue you, and of course failed because this mod blocks that, then that player is
           usually forever unrescueable. The game also doesn't prioritize players over AI. It just picks
           the first candidate it finds with the scan and goes with that. Fixing this basically required
           me to rewrite the CheckForCapture function below to redirect the game's scan for eligible
           rescue candidates to a nearby player candidate. I also had to use reflection to force the game
           to rerun the scanning functionality if it blocked a friendly AI rescue attempt.
           This was kind of a bitch to diagnose and fix lol.
       
           Ok, so here are the criteria for an aircraft to be eligible for rescuing another player.
             * not disabled
             * has an actual faction (NetworkHQ)
             * radarAlt <= 3.0
             * definition.captureCapacity != 0
             * isn't the pilot's own (now crashed/dead) aircraft
             * mostly stationary with a speed <= 1.0
             * low enough relative to its own spawn height: radarAlt <= definition.spawnOffset.y + 1.0
             * within 500 units of the pilot
           
           Once all of those conditions have been met, then the mod redirects the rescue attempt to the
           eligible player's aircraft.
        */
        private static Aircraft FindNearbyPlayerRescuer(PilotDismounted pilotDismounted)
        {
            FactionHQ hq = pilotDismounted.NetworkHQ;
            if (hq == null) return null;

            Vector3 pilotPosition = pilotDismounted.transform.position;
            UnitRegistry.TryGetUnit<Aircraft>(pilotDismounted.parentUnit, out Aircraft parentAircraft);

            foreach (Player player in hq.GetPlayers(false))
            {
                Aircraft aircraft = player.Aircraft;
                
                if (aircraft == null) continue;
                if (aircraft == parentAircraft) continue; // can't be rescued by your own downed aircraft
                if (aircraft.disabled) continue;
                if (aircraft.NetworkHQ == null) continue;
                if (aircraft.radarAlt > 3.0f) continue;
                if (aircraft.definition.captureCapacity == 0) continue;
                if (aircraft.speed > 1.0f) continue;
                if (aircraft.radarAlt > aircraft.definition.spawnOffset.y + 1.0f) continue;
                if (FastMath.OutOfRange(pilotPosition, aircraft.transform.position, 500f)) continue;
                
                return aircraft; // Player aircraft that matches all qualifications for a rescue candidate.
            }
            return null;
        }
        private static void CheckCaptureAgain(PilotDismounted pilotDismounted)
        {
            if (pilotDismounted == null) return;

            if (CheckForCapture == null)
            {
                Plugin.Log.LogWarning("CheckCaptureAgain couldn't find checkingForCapture. Rescue detection may have been changed with a game update!");
                return;
            }
            if (CheckLanded == null)
            {
                Plugin.Log.LogWarning("CheckCaptureAgain couldn't find CheckLanded(). Rescue detection may have been changed with a game update!");
                return;
            }

            CheckForCapture.SetValue(pilotDismounted, false);
            CheckLanded.Invoke(pilotDismounted, null);
        }
    }
}
