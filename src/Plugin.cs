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
        internal static ConfigEntry<bool> LivesSystem;
        internal static ConfigEntry<bool> CooldownSystem;
        //internal static ConfigEntry<bool> PreventEnemyCapture;
        internal static ConfigEntry<bool> FastMode;
        internal static ConfigEntry<bool> Failstate;
        internal static ConfigEntry<bool> ForceEjectOnLethalHit;
        internal static ConfigEntry<int> CooldownBroadcastIntervalMinutes;
        internal static ConfigEntry<int> PlayerLives;
        internal static ConfigEntry<int> LifeGiverTimer;
        internal static ConfigEntry<bool> ScaledCooldown;
        //internal static ConfigEntry<bool> PreventPlayerPilotDeath;
        internal static readonly int DeathCooldownMinutes = 20;
        internal static readonly int FastModeCooldownMinutes = 10;
        internal static readonly float StationarySpeedThreshold = 15.0f;
        internal static readonly float RescueRadiusBonus = 0f;
        internal static readonly float CooldownScale = 0.92f;
        internal static readonly int MaxPlayerLives = 15;
        //internal static readonly float FastModeCooldownScale = 0.4f;
        internal static readonly int DistanceCalculationExample = 5;
        //internal static readonly float CooldownCap = 0.75f;
        private Harmony harmony;

        private void Awake()
        {
            Log = Logger;
            Log.LogInfo("One Life Mod loading...");

            CooldownSystem = Config.Bind(
                "General",
                "Cooldown System",
                false,
                new ConfigDescription(
                    "Uses the standard cooldown mode where people who die or eject will be put on a cooldown before they can respawn.",
                    null, new ConfigurationManagerAttributes { Order = 90 }));

            LivesSystem = Config.Bind(
                "General",
                "Lives System",
                true,
                new ConfigDescription(
                    "Uses a \"Lives\" system, which gives players a certain number of lives they can use to skip cooldowns until they run out of lives.\nDoes NOT work with scaled cooldowns option.",
                    null, new ConfigurationManagerAttributes { Order = 80 }));

            Failstate = Config.Bind(
                "General",
                "Failstate",
                true,
                new ConfigDescription(
                    "Fails the mission if all players in your faction are on cooldown from ejections/deaths or if all players in your faction have no more lives.",
                    null, new ConfigurationManagerAttributes { Order = 70 }));

            CooldownBroadcastIntervalMinutes = Config.Bind(
                "General",
                "Broadcast Interval (Minutes)",
                1,
                new ConfigDescription(
                    "How often to broadcast a chat message listing players and their death cooldowns or players that have no lives. Nothing is sent if no one is on cooldown or if everybody has at least one life. You might need to restart the server if you change this.",
                    new AcceptableValueRange<int>(1, 10),
                    new ConfigurationManagerAttributes { Order = 60 }));

            ForceEjectOnLethalHit = Config.Bind(
                  "General",
                  "Force Eject on Lethal Hit",
                  false,
                  new ConfigDescription(
                      "If enabled, a hit that would otherwise kill a player instead forces them to eject from their aircraft.",
                      null, new ConfigurationManagerAttributes { Order = 50 }));

            FastMode = Config.Bind(
                "General",
                "Fast Mode",
                false,
                new ConfigDescription(
                    $"Removes requirement for rescuers to RTB after rescuing a player. Also cuts cooldown time to {FastModeCooldownMinutes} minutes. This option does NOT work with Friendly AI scaled cooldowns.",
                    null, new ConfigurationManagerAttributes { Order = 40 }));

            ScaledCooldown = Config.Bind(
                "General",
                "Friendly AI Rescues with Scaled Cooldowns",
                false,
                new ConfigDescription(
                    $"Allows friendly AI rescues, but gives the player a {CooldownScale} scaled cooldown. For example, if a player gets rescued {DistanceCalculationExample} kilometer(s) away from the nearest airbase, player will receive a {DistanceCalculationExample * CooldownScale:0.0} minute cooldown. The scaled cooldowns ONLY apply to friendly AI rescues, not player rescues. This option does NOT work with fast mode OR the lives system.",
                    null, new ConfigurationManagerAttributes { Order = 30 }));

            PlayerLives = Config.Bind(
                "General",
                "Max Player Lives",
                1,
                new ConfigDescription("Maximum number of lives each player can have when the lives system is being used.",
                new AcceptableValueRange<int>(1, MaxPlayerLives),
                new ConfigurationManagerAttributes { Order = 20 }));

            LifeGiverTimer = Config.Bind(
                "General",
                "Life Giver Time Interval",
                15,
                new ConfigDescription("How often the Life Giver gives a life back to players once they drop below the maximum number of lives.",
                new AcceptableValueRange<int>(15, 60),
                new ConfigurationManagerAttributes { Order = 10 }));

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

                if (LivesSystem.Value)
                {
                    ScaledCooldown.Value = false;
                }
            };

            CooldownSystem.SettingChanged += (sender, args) =>
            {
                if (CooldownSystem.Value && LivesSystem.Value)
                {
                    LivesSystem.Value = false;
                }

                if (!CooldownSystem.Value && !LivesSystem.Value)
                {
                    CooldownSystem.Value = true;
                }
            };

            LivesSystem.SettingChanged += (sender, args) =>
            {
                if (LivesSystem.Value && CooldownSystem.Value)
                {
                    CooldownSystem.Value = false;
                }

                if (!LivesSystem.Value && !CooldownSystem.Value)
                {
                    LivesSystem.Value = true;
                }

                if (ScaledCooldown.Value)
                {
                    ScaledCooldown.Value = false;
                }
            };

            harmony = new Harmony(PluginInfo.PLUGIN_GUID);
            harmony.PatchAll();

            //Broadcast handler functions that need to fire repeatedly.
            float intervalSeconds = CooldownBroadcastIntervalMinutes.Value * 60;
            InvokeRepeating(nameof(BroadcastCooldowns), intervalSeconds, intervalSeconds);
            InvokeRepeating(nameof(BroadcastFinishedCooldowns), 2, 2);
            InvokeRepeating(nameof(BroadcastOutOfLivesPlayer), intervalSeconds, intervalSeconds);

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

        private void BroadcastOutOfLivesPlayer()
        {
            OutOfLivesBroadcaster.BroadcastIfAnyOutOfLives();
        }
        private void OnDestroy()
        {
            CancelInvoke(nameof(BroadcastCooldowns));
            CancelInvoke(nameof(BroadcastFinishedCooldowns));
            CancelInvoke(nameof(BroadcastOutOfLivesPlayer));
            harmony?.UnpatchSelf();
        }
        internal class ConfigurationManagerAttributes
        {
            public int? Order;
        }
    }
}