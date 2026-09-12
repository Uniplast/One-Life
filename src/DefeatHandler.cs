using NuclearOption.Networking;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace OneLife
{
    /* This checks if all the connected players in a given player's faction are on cooldown.
       If they are, then this forcibly fails the mission for the player's faction. This check
       is performed for every time a player dies or ejects, which are the only ways that a player
       can be put on cooldown.
    */
    internal static class DefeatHandler
    {
        internal static async Task CheckIfMissionFailed(FactionHQ hq, string message = "")
        {
            if (!Plugin.Failstate.Value) return; //Don't do this at all if the option isn't enabled.
            if (hq == null) return;

            // Get list of all players within the supplied faction. The false argument is for sorting, but 
            // we don't care about that here.
            List<Player> players = hq.GetPlayers(false);

            if (players.Count == 0) return; //If this is zero, that means nobody is connected to the faction, so don't fail if nobody is even there yet.

            foreach (Player player in players)
            {
                if (!RescueState.DeathCooldown.ContainsKey(player))
                {
                    return; //If there's at least one player that isn't on cooldown, then return so the mission doesn't fail.
                }
            }

            /* Prevents the broadcast message and the DeclareEndGame from firing more than once in case
               two players within the same faction eject very close to each other, and potentially cause
               all of this to run more than once.
            */
            if (!RescueState.FailingFactions.Add(hq)) return;

            string defeatMessage = message.Length > 0 ? message : "Everybody on your team is on cooldown! Your team has failed the mission!";
            MessageHandler.BroadcastToFaction(defeatMessage, hq, MessageHandler.Color.RED);

            await Task.Delay(5000);

            Plugin.Log.LogInfo($"Every player in {hq.name} is on cooldown. Mission failed the for the {hq.name} faction");
            hq.DeclareEndGame(NuclearOption.SavedMission.Outcomes.EndType.Defeat);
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

    /* This version checks whether every connected player in the faction has hit 0 lives, and if toggled on,
       causes the faction to fail the mission.
    */
    internal static class LivesDefeatHandler
    {
        internal static async Task CheckIfMissionFailed(FactionHQ hq, string message = "")
        {
            if (!Plugin.Failstate.Value) return;
            if (hq == null) return;

            List<Player> players = hq.GetPlayers(false);
            if (players.Count == 0) return; // nobody connected to this faction yet, so don't fail.

            foreach (Player player in players)
            {
                // Can't identify this player, so stay safe and don't fail the mission.
                if (!PlayerIdentityHelper.TryGetSteamId(player, out ulong steamId)) return;

                if (!RescueState.PlayerLives.TryGetValue(steamId, out int lives) || lives > 0)
                {
                    return; // at least one connected player still has lives left
                }
            }

            if (!RescueState.FailingFactions.Add(hq)) return;

            string defeatMessage = message.Length > 0 ? message : "Everybody on your team is out of lives! Your team has failed the mission!";
            MessageHandler.BroadcastToFaction(defeatMessage, hq, MessageHandler.Color.RED);

            await Task.Delay(5000);

            Plugin.Log.LogInfo($"Every player in {hq.name} is out of lives. Mission failed for the {hq.name} faction.");
            hq.DeclareEndGame(NuclearOption.SavedMission.Outcomes.EndType.Defeat);
        }
    }
}