/*
 * Imlight
 * Copyright (C) 2026 Niduus
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with this program. If not, see <http://www.gnu.org/licenses/>.
 */

using System;
using System.Threading;
using Akka.Actor;
using Imlight.Common;
using Imlight.CoreLib.Shared.Networking;
using Imlight.CoreLib.Shared.Packets;
using Imlight.CoreLib.Shared.Resources;

namespace Imlight.CoreLib.Game.Zone.Core;

/// <summary>
/// Shared places (not dungeon copies, which already close once everyone has left) used to stay loaded for good once anyone
/// had been in them. Niduus's server held about 240 of them by night (log of 2026-11-30), each about 9 MB, so its memory
/// climbed from 1.7 GB after the start to 4.3 GB, and every walking monster in each kept moving with nobody there. A
/// shared place nobody has
/// been in for [Memory] CloseEmptyPlacesMinutes (20 unless set; 0 keeps them all, as before) now closes, and the next
/// wizard to go there loads it again, fresh, as after a restart (a few hundredths of a second for most places).
/// The game world decides (GameWorld.ReceiveEmptyPlace), so no wizard is ever sent into a place that is closing: the place
/// closes only if still nobody is in it or on the way in when the game world asks.
/// Kept loaded: places the server loads at the start for logins, raids and battleground arenas.
/// </summary>
public partial class Zone {

    private const string EMPTY_PLACE_TIMER = "empty-place-check";
    private static readonly TimeSpan s_emptyPlaceCheck = TimeSpan.FromMinutes(1);
    // A wizard sent in this recently may still be loading in, though not counted yet.
    private static readonly TimeSpan s_onTheWayIn = TimeSpan.FromSeconds(60);

    private DateTime _emptySince = DateTime.UtcNow;
    private DateTime _lastSentIn = DateTime.MinValue;
    // When this place last asked its game world to close it; it asks again after a while if the game world kept it.
    private DateTime _askedToClose = DateTime.MinValue;
    private static readonly TimeSpan s_askAgain = TimeSpan.FromMinutes(10);

    private static int s_loadedPlaces;

    /// <summary>How many places (shared ones and dungeon copies) are loaded now, for the memory line (ServerHealth).</summary>
    internal static int LoadedPlaces => Volatile.Read(ref s_loadedPlaces);

    /// <summary>Asked by a shared place of its game world when nobody has been in it for a while.</summary>
    internal sealed class EmptyPlace {

        public string ZonePath { get; init; }

    }

    /// <summary>The game world's answer: it no longer sends wizards here, so close if still nobody is in or on the way.</summary>
    internal sealed class CloseIfStillEmpty;

    /// <summary>The place's answer when someone came after all: the game world keeps sending wizards here.</summary>
    internal sealed class KeepPlace {

        public string ZonePath { get; init; }

    }

    private sealed class EmptyPlaceCheck;

    private void NotePlaceOpened() => Interlocked.Increment(ref s_loadedPlaces);

    private void NotePlaceClosed() => Interlocked.Decrement(ref s_loadedPlaces);

    private void NoteSentIn() {
        _lastSentIn = DateTime.UtcNow;
        _askedToClose = DateTime.MinValue;
    }

    /// <summary>Starts looking each minute whether this shared place has been empty long enough (once it has loaded).</summary>
    private void StartEmptyPlaceChecks() {
        if (IsInstance) {
            return;
        }

        _emptySince = DateTime.UtcNow;
        Timers.StartPeriodicTimer(EMPTY_PLACE_TIMER, new EmptyPlaceCheck(), s_emptyPlaceCheck, s_emptyPlaceCheck);
    }

    private bool InUse => _isLoading || _players.Count > 0 || _pendingPlayerEvents.Count > 0
                          || DateTime.UtcNow - _lastSentIn < s_onTheWayIn;

    [MessageHandler(typeof(EmptyPlaceCheck))]
    private void ReceiveEmptyPlaceCheck(EmptyPlaceCheck _) {
        if (InUse) {
            _emptySince = DateTime.UtcNow;
            _askedToClose = DateTime.MinValue;

            return;
        }

        var minutes = ServerMemory.CloseEmptyPlacesMinutes;
        if (minutes <= 0 || DateTime.UtcNow - _askedToClose < s_askAgain || IsRaid || IsBattlegroundArena || DateTime.UtcNow - _emptySince < TimeSpan.FromMinutes(minutes)) {
            return;
        }

        _askedToClose = DateTime.UtcNow;
        Context.Parent.Tell(new EmptyPlace { ZonePath = ZonePath });
    }

    [MessageHandler(typeof(CloseIfStillEmpty))]
    private void ReceiveCloseIfStillEmpty(CloseIfStillEmpty _) {
        if (InUse) {
            _askedToClose = DateTime.MinValue;
            _emptySince = DateTime.UtcNow;
            Context.Parent.Tell(new KeepPlace { ZonePath = ZonePath });

            return;
        }

        Logger.Information("Place {0} closes to save memory: nobody has been in it for {1} minute(s). The next wizard there loads it again.",
            Logger.Args(ZonePath, (int) (DateTime.UtcNow - _emptySince).TotalMinutes));
        // Its number goes back to the game world for later places.
        Context.Parent.Tell(new ZONE_102_PROTOCOL.MSG_ZONECLOSED { DynamicZoneId = _dynamicZoneId });
        Context.Stop(Self);
    }

}
