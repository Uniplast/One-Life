using System;
using System.Collections.Generic;
using NuclearOption.Networking;

namespace OneLife
{
    /*RescueState keeps track of all the players who are blocked from spawning for all the different reasone:
      *Waiting for rescuer to RTB and successful sortie
      *Waiting for cooldown to expire
      *Ejecting and waiting for rescue
      *Dying
      *Also leaving the server while on cooldown
    */
    internal static class RescueState
    {
        /* Players blocked from spawning */
        internal static readonly HashSet<Player> Blocked = new HashSet<Player>();

        /* Players waiting for their rescuer to do a sortie */
        internal static readonly HashSet<Player> AwaitingSortie = new HashSet<Player>();

        /* Players who are on cooldown after dying or after ejecting and waiting for rescue
           It used to be that this only kept track of player cooldown for players who died, but
           we decided to also make a cooldown for players ejecting and waiting to be rescued,
           so the name of this variable still says "Death" instead of something more generic.
        */
        internal static readonly Dictionary<Player, DateTime> DeathCooldown = new Dictionary<Player, DateTime>();

        /* Keeps track of the ABSOLUTE cooldown deadline for players while they're
           disconnected, keyed by SteamID since their 'Player' object gets destroyed on
           disconnect. Storing the same fixed deadline (rather than a remaining duration
           recomputed against the reconnect time) is what makes the cooldown keep ticking
           in real time through a disconnect, instead of pausing and resuming later - a
           player who disconnects with 10 minutes left and reconnects an hour later should
           already be free, not still have 10 minutes remaining.
        */
        internal static readonly Dictionary<ulong, DateTime> CooldownRemaining = new Dictionary<ulong, DateTime>();

        /* Also using this until I figure out a better way to do this. This keeps track of which players
           are on a cooldown specifically for ejections instead of death cooldowns. Only the ejection cooldown
           needs to put a player in the Blocked dictionary when they reconnect, since that's the only cooldown
           that can end early from a rescue.
        */
        internal static readonly HashSet<ulong> EjectedCooldownRemaining = new HashSet<ulong>();

        /* Players that ejected and are still falling to the ground. Basically only used for the broadcasthandler
           so it doesn't broadcast cooldown messages and include a player who is still falling to the ground and
           who's fate is still undetermined. Only when they land on the ground will it be more clear what their
           fate entails. In this case, it just prevents the broadcaster from saying they're on cooldown in case
           they land near enough to a friendly airbase to get rescued immediately from them. We don't want a cooldown
           if that happens, so broadcasting that they're on cooldown while they're still falling can be really misleading.
        */
        internal static readonly HashSet<Player> StillFalling = new HashSet<Player>();

        /* Maps a SteamID to a 'Player' object. Used for keeping track of each player's
           'Player' object when they connect or disconnect, so the cooldown system can still function
            correctly when players disconnect or reconnects.
        */
        internal static readonly Dictionary<ulong, Player> ConnectedPlayers = new Dictionary<ulong, Player>();

        /* Keeps track of which faction(s) is(are) currently within the DefeatHandler's 5-second
           delay between brodacasting the message and declaring the defeat. If the last players
           on a faction eject (or get put on cooldown) at the same time, that could potentially
           trigger the brodacast message to happen more than once. It's probably not an issue, honestly,
           but I'm a perfectionist and I wanted to deal with it anyways.
        */
        internal static readonly HashSet<FactionHQ> FailingFactions = new HashSet<FactionHQ>();

        /* Keeps track of players' coordinates when they eject and then disconnect from the game.
           This allows us to remove their pilot from the game while also being able to respawn a pilot
           back to where they were when they disconnected. Will be used in a future update.
        */
        internal static readonly Dictionary<Player, GlobalPosition> EjectedPlayerCoords = new Dictionary<Player,
            GlobalPosition>();

        /* Associates a Player object with their PlayerDismounted object when they eject from their aircraft.
           This enables the removal of their pilot on the ground if they disconnect or if their cooldown expires
           before they can be rescued.
        */
        internal static readonly Dictionary<Player, PilotDismounted> EjectedPilots = new Dictionary<Player, PilotDismounted>();

        /* Associates a PilotDismounted object with the Steam ID of the player who owns the PilotDismounted object.
           This is captured at the time they eject from their aircraft so if they disconnect from the server when
           they eject, and then reconnect before they get picked up by a player, the player can still be rescued.
        */
        internal static readonly Dictionary<PilotDismounted, ulong> EjectedPilotSteamIds = new Dictionary<PilotDismounted, ulong>();
    }
}
