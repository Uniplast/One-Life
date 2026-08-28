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
        internal static async Task CheckIfMissionFailed(FactionHQ hq)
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

            /* Prevents the broadcast message and the DeclareEndGame from firing more than once in case
               two players within the same faction eject very close to each other, and potentially cause
               all of this to run more than once.
            */
            if (!RescueState.FailingFactions.Add(hq)) return;

            string rescueServerMessage = $"<color=#FF0000FF>Everybody on your team is on cooldown! Your team has failed the mission!</color>";
            MissionMessages.ShowMessage(rescueServerMessage, true, hq, true);

            await Task.Delay(5000);

            Plugin.Log.LogInfo($"Every player in {hq.name} is on cooldown. Mission failed the for the {hq.name} faction");
            hq.DeclareEndGame(NuclearOption.SavedMission.Outcomes.EndType.Defeat);
        }
    }
}