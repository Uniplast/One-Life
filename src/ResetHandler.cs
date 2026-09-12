using HarmonyLib;
using NuclearOption.Networking;

namespace OneLife
{
    /* I was under the mistaken impression that the game would reinitialize the mod
       when the mission ends and/or when a new mission begins. Apparently NOT!! So,
       I had to create this little extra handler to do the resetting for me when a
       new mission starts. Otherwise, players that had cooldowns in the previous mission
       would still have a cooldown in the next mission, too, and that's not good, obviously.
       So, upon the start of ANY mission, I'm just resetting all the data structures that
       are listed in RescueState.
    */
    [HarmonyPatch(typeof(NetworkManagerNuclearOption), "ServerMissionStart")]
    public static class ResetHandler
    {
        public static void Postfix()
        {
            if (!ServerDetection.IsServer) return;

            int blockedCount = RescueState.Blocked.Count;
            int cooldownCount = RescueState.DeathCooldown.Count;

            RescueState.Blocked.Clear();
            RescueState.AwaitingSortie.Clear();
            RescueState.DeathCooldown.Clear();
            RescueState.CooldownRemaining.Clear();
            RescueState.EjectedCooldownRemaining.Clear();
            RescueState.StillFalling.Clear();
            RescueState.FailingFactions.Clear();
            RescueState.EjectedPlayerCoords.Clear();
            RescueState.EjectedPilots.Clear();
            RescueState.EjectedPilotSteamIds.Clear();
            RescueState.PlayerLives.Clear();
            RescueState.PilotsInField.Clear();
            RescueState.NextLifeGrantTime.Clear();

            /* This fixes a bug that was causing players to not receive messages when they spawn
               saying how many lives they had left. Apparently, the entire "mission start" logic
               could run AFTER everything in here gets cleared and AFTER people connect to the server,
               which is problematic because then some players may not have any lives tracked
               when they connect and nothing will work for them. This only seems to be an issue
               on user-hosted lobbies. Might also be an issue on single player, as well, but probably
               works just fine on dedicated. Anyways, this is the fix for that.
            */

            if (Plugin.LivesSystem.Value)
            {
                foreach (ulong steamId in RescueState.ConnectedPlayers.Keys)
                {
                    RescueState.PlayerLives[steamId] = Plugin.PlayerLives.Value;
                }
            }

            /* Stops and destroys all current life giver timers at the start of the mission.
               We don't want timers persisting between missions. That could also potentially
               grant a player duplicate lives if that happened.
            */
            LifeGiverHandler.ResetAllTimers();

            /* Cannot reset ConnectedPlayers here because it caused a bug. In my testing, I found
               that if a player connects right at a mission start, the player could connect BEFORE
               the mod cleared the ConnectedPlayers dictionary, causing that player to be invisible
               to the mod, essentially. Lots of things would break for that particular player unless
               they disconnected and reconnected. So, I'm not clearing it anymore here. Besides, the
               mod's connect and disconnect patches handle it just fine and make sure that there aren't
               any players in it there shouldn't be ie duplicate player entries.
            */

            //RestartVoteHandler.Reset();

            RescueState.AlkyonAwaitingLanding.Clear();

            Plugin.Log.LogInfo($"New mission started. RescueState reset. {blockedCount} blocs and {cooldownCount} cooldowns cleared.");
        }
    }
}
