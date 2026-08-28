using System.Collections.Generic;
using NuclearOption.Networking;

namespace OneLife
{
    /* This checks if all the connected players in a given player's faction are on cooldown.
       If they are, then this forcibly fails the mission for the player's faction. This check
       is performed for every time a player dies or ejects, which are the only ways that a player
       can be put on cooldown.
    */
    internal static class DefeatHandler
    {
        internal static void CheckIfMissionFailed(FactionHQ hq)
        {
            if (!Plugin.FailIfAllOnCooldown.Value) return; //Don't do this at all if the option isn't enabled.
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

            Plugin.Log.LogInfo($"Every player in {hq.name} is on cooldown. Mission failed the for the {hq.name} faction");
            hq.DeclareEndGame(NuclearOption.SavedMission.Outcomes.EndType.Defeat);
        }
    }
}