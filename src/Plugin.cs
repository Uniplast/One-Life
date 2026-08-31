using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace OneLife
{
    [BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
    public class Plugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;

        //internal static ConfigEntry<bool> PreventEnemyCapture;
        //internal static ConfigEntry<bool> DisableFriendlyAIRescue;
        internal static ConfigEntry<bool> FastMode;
        internal static ConfigEntry<bool> FailIfAllOnCooldown;
        //internal static ConfigEntry<bool> ForceEjectOnLethalHit;
        internal static ConfigEntry<float> CooldownBroadcastIntervalMinutes;
        internal static ConfigEntry<bool> ScaledCooldown;
        //internal static ConfigEntry<bool> PreventPlayerPilotDeath;

        internal static readonly int DeathCooldownMinutes = 20;
        internal static readonly int FastModeCooldownMinutes = 10;
        internal static readonly float StationarySpeedThreshold = 15.0f;
        internal static readonly float RescueRadiusBonus = 0f;
        internal static readonly float CooldownScale = 0.92f;
        //internal static readonly float FastModeCooldownScale = 0.4f;
        internal static readonly int DistanceCalculationExample = 5;
        //internal static readonly float CooldownCap = 0.75f;
        private Harmony harmony;

        private void Awake()
        {
            Log = Logger;
            Log.LogInfo("One Life Mod loading...");

            CooldownBroadcastIntervalMinutes = Config.Bind(
                "General",
                "Cooldown Broadcast Interval (Minutes)",
                1f,
                new ConfigDescription(
                    "How often to broadcast a chat message listing players and their death cooldowns. Nothing is sent if no one is on cooldown. You might need to restart the server if you change this.",
                    new AcceptableValueRange<float>(1f, 10f)));

            FastMode = Config.Bind(
                "General",
                "Fast Mode",
                false,
                new ConfigDescription(
                    $"Removes requirement for rescuers to RTB after rescuing a player. Also cuts cooldown time to {FastModeCooldownMinutes} minutes. This option does NOT work with Friendly AI scaled cooldowns."));

            FailIfAllOnCooldown = Config.Bind(
                "General",
                "Failstate when all are on cooldown.",
                true,
                new ConfigDescription(
                    "Fails the mission if all players in your faction are on cooldown from ejections/deaths."));

            ScaledCooldown = Config.Bind(
                "General",
                "Friendly AI Rescues with Scaled Cooldowns",
                false,
                new ConfigDescription(
                    $"Allows friendly AI rescues, but gives the player a {CooldownScale} scaled cooldown. For example, if a player gets rescued {DistanceCalculationExample} kilometer(s) away from the nearest airbase, player will receive a {DistanceCalculationExample * CooldownScale:0.0} minute cooldown. The scaled cooldowns ONLY apply to friendly AI rescues, not player rescues. This option does NOT work with fast mode."));



            /*ForceEjectOnLethalHit = Config.Bind(
                "General",
                "Force Eject On Lethal Hit",
                false,
                new ConfigDescription(
                    "If enabled, a hit that would otherwise kill a player in the cockpit instead forces them " +
                    "to eject. Combined with the mod's invincibility-while-ejected behavior, this means a " +
                    "player can only be taken out of action by capture, an eject-timeout expiring, or being " +
                    "killed after already ejecting - never by a single lethal hit while still in the cockpit."));
            */


            /*PreventPlayerPilotDeath = Config.Bind(
                  "General", "Prevent Player Pilot Death",
                  true,
                  new ConfigDescription(
                      "Prevents players who've ejected from being able to be killed while they're waiting for rescue",
                      null));
            */

            /*PreventEnemyCapture = Config.Bind(
                  "General", "Prevent Enemy Capture",
                  true,
                  new ConfigDescription(
                      "Prevents players from getting captured by enemy AI.",
                      null));
            */

            /*DisableFriendlyAIRescue = Config.Bind(
                  "General", "Disable Friendly AI Rescue",
                  true,
                  new ConfigDescription(
                      "Prevents players from getting rescued by friendly AI units.",
                      null));
            */

            FastMode.SettingChanged += (sender, args) =>
            {
                if (FastMode.Value && ScaledCooldown.Value)
                {
                    ScaledCooldown.Value = false;
                }
            };

            ScaledCooldown.SettingChanged += (sender, args) =>
            {
                if (ScaledCooldown.Value && FastMode.Value)
                {
                    FastMode.Value = false;
                }
            };

            harmony = new Harmony(PluginInfo.PLUGIN_GUID);
            harmony.PatchAll();

            //Broadcast handler functions that need to fire repeatedly.
            float intervalSeconds = CooldownBroadcastIntervalMinutes.Value * 60f;
            InvokeRepeating(nameof(BroadcastCooldowns), intervalSeconds, intervalSeconds);
            InvokeRepeating(nameof(BroadcastFinishedCooldowns), 2, 2);

            Log.LogInfo("One Life loaded.");
        }

        private void BroadcastCooldowns()
        {
            BroadcastHandler.BroadcastIfAnyOnCooldown();
        }

        private void BroadcastFinishedCooldowns()
        {
            FinishedCooldownBroadcaster.BroadcastFinishedCooldowns();
        }
        private void OnDestroy()
        {
            CancelInvoke(nameof(BroadcastCooldowns));
            CancelInvoke(nameof(BroadcastFinishedCooldowns));
            harmony?.UnpatchSelf();
        }
    }
}