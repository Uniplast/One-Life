using NuclearOption.Chat;
using NuclearOption.Networking;
using System;
using System.ComponentModel;
using System.Reflection;

namespace OneLife
{
    internal static class EnumExtensions
    {
        internal static string ToDescription(this Enum value)
        {
            FieldInfo field = value.GetType().GetField(value.ToString());
            var attribute = field?.GetCustomAttribute<DescriptionAttribute>();
            return attribute != null ? attribute.Description : value.ToString();
        }
    }

    // Message handling class I made so sending messages to factions and individual players is easier
    // and more sanitary.
    public class MessageHandler
    {
        public enum Color
        {
            [Description("<color=#FF9822>")] ORANGE,
            [Description("<color=#21FF68>")] GREEN,
            [Description("<color=#FF0000>")] RED,
            [Description("<color=#0000FF>")] BLUE,
            [Description("<color=#FF00FF>")] PURPLE,
            [Description("<color=#FFFF00>")] YELLOW,
            [Description("<color=#FFFFFF>")] WHITE,
            [Description("<color=#000000>")] BLACK,
            [Description("")] DEFAULT
        };
        public static void BroadcastToFaction(string message, FactionHQ hq, Color color = Color.DEFAULT)
        {
            message = color != Color.DEFAULT ? color.ToDescription() + message + "</color>" : message;

            MissionMessages.ShowMessage(message, true, hq, true);
        }

        public static void BroadcastToFaction(string message, ulong steamId, Color color = Color.DEFAULT)
        {
            if (!RescueState.ConnectedPlayers.TryGetValue(steamId, out Player player) || player == null) return;

            MessageHandler.BroadcastToFaction(message, player.HQ, color);
        }

        public static void BroadcastToFaction(FactionHQ hq, params (string text, Color color)[] segments)
        {
            MissionMessages.ShowMessage(BuildMessage(segments), true, hq, true);
        }

        public static void MessagePlayer(string message, Player player, Color color = Color.DEFAULT)
        {
            ChatManager chatManager = NetworkSceneSingleton<ChatManager>.i;
            if (chatManager == null || player == null || player.Owner == null) return;

            message = color != Color.DEFAULT ? color.ToDescription() + message + "</color>" : message;

            chatManager.RpcTargetServerMessage(player.Owner, message, true);
        }

        public static void MessagePlayer(string message, ulong steamId, Color color = Color.DEFAULT)
        {
            if (!RescueState.ConnectedPlayers.TryGetValue(steamId, out Player player) || player == null) return;
            MessageHandler.MessagePlayer(message, player, color);
        }

        public static void MessagePlayer(Player player, params (string text, Color color)[] segments)
        {
            ChatManager chatManager = NetworkSceneSingleton<ChatManager>.i;
            if (chatManager == null || player == null || player.Owner == null) return;

            chatManager.RpcTargetServerMessage(player.Owner, BuildMessage(segments), true);
        }

        //Constructs messages with color tags in them. Automatically puts <color=#xxxxxx> and </color>
        //tags on messages, while also only changing color tags when there's a color change in the
        //message. Will hopefully cut down on the number of color tags the game's TTS system has to read
        //out to players who have that feature turned on.
        public static string BuildMessage(params (string text, Color color)[] segments)
        {
            string message = "";
            Color previousColor = Color.DEFAULT;
            foreach (var (text, color) in segments)
            {
                if (color != previousColor)
                {
                    if (previousColor != Color.DEFAULT) {
                        message += "</color>";
                    }
                    if (color != Color.DEFAULT)
                    {
                        message += color.ToDescription();
                    }
                }

                message += text;
                previousColor = color;
            }

            if (previousColor != Color.DEFAULT)
            {
                message += "</color>";
            }

            return message;
        }
    }
}