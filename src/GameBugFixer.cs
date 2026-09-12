using HarmonyLib;
using NuclearOption.Networking;
using System.Collections.Generic;
using System.Reflection;

namespace OneLife
{
    /* This is needed to get player names to show up on the map when the mod is running on a dedicated
       server instance. Apparently the dedicated server will always return false on SteamManager.ClientInitialized,
       so the dedicated will never actually sync up with the Steam system and get player names from Steam.
       This patch fixes that by manually causing the logic that grabs player names to run so the server can
       grab actual steam names from player IDs.
    */
    [HarmonyPatch(typeof(Player), "GetPlayerName")]
    public static class MapNameFixer
    {
        // _onNameResolved is private on Player. Grabbing with reflection.
        private static readonly FieldInfo OnNameResolvedField = AccessTools.Field(typeof(Player), "_onNameResolved");

        private static MethodInfo invokeMethod;

        /* Tracking which players we've already gotten a name for so we don't run this every time
           we call GetPlayerName().
        */
        private static readonly HashSet<Player> alreadyNotified = new HashSet<Player>();

        public static void Postfix(Player __instance, PlayerName __result)
        {
            if (!ServerDetection.IsServer) return;

            // Only needed on a dedicated server
            if (SteamManager.ClientInitialized) return;

            if (__instance == null || __result == null) return;

            if (!alreadyNotified.Add(__instance)) return; // already fired for this player

            if (OnNameResolvedField == null)
            {
                Plugin.Log.LogWarning("DedicatedServerNameResolutionFix couldn't find Player._onNameResolved via reflection. A game update may have changed it.");
                return;
            }

            object onNameResolvedInstance = OnNameResolvedField.GetValue(__instance);
            if (onNameResolvedInstance == null) return;

            if (invokeMethod == null)
            {
                invokeMethod = AccessTools.Method(onNameResolvedInstance.GetType(), "Invoke");
                if (invokeMethod == null)
                {
                    Plugin.Log.LogWarning("DedicatedServerNameResolutionFix couldn't find Invoke() on the OnNameResolved event. A game update may have changed it.");
                    return;
                }
            }

            invokeMethod.Invoke(onNameResolvedInstance, new object[] { __result });

            Plugin.Log.LogInfo($"{PlayerIdentityHelper.GetPlayerDisplayName(__instance)}'s name was manually resolved.");
        }
    }
}
