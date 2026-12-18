/*
 * Imlight
 * Copyright (C) 2025 Revive101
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
 *
 * ========================================================================
 * INSTANCE CONTAINER MANAGEMENT SYSTEM
 * ========================================================================
 * 
 * PURPOSE:
 * Manages zone instances for a specific player using Akka.NET actor system,
 * handling zone loading, transfer, and dynamic zone creation.
 * 
 * USAGE EXAMPLE:
 * Create InstanceContainer using InstanceContainer.Props(ownerId)
 * Handle zone transfers and dynamic zone loading for a specific player
 * 
 * NOTE:
 * Utilizes Akka.NET actor system for per-player zone instancing.
 * 
 * TODO:
 * 
 * Created by: Jooty
 * Version: KALI 1.0
 * Last Updated: 10/14/2026
 */

using Akka.Actor;
using Imlight.Common;
using Imlight.CoreLib.Shared.Networking;
using Imlight.CoreLib.Shared.Packets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Imlight.CoreLib.Game.World;

/// <summary>
/// Manages zone instances for a specific player using Akka.NET actor system.
/// </summary>
internal sealed class InstanceContainer(ulong instanceOwnerId, bool removeWhenEmpty) : ReceiveProtocolDispatcher, IWithTimers {

    public ITimerScheduler Timers { get; set; }

    private readonly ulong _instanceOwnerId = instanceOwnerId;
    private readonly List<uint> _dynamicZoneIds = [];
    private readonly Dictionary<string, IActorRef> _zones = [];
    private readonly Zone.Core.InstanceQuestProgress _questProgress = new();

    public static Props Props(ulong instanceOwnerId, bool removeWhenEmpty)
        => Akka.Actor.Props.Create(() => new InstanceContainer(instanceOwnerId, removeWhenEmpty));

    [MessageHandler(typeof(ZONE_102_PROTOCOL.MSG_ZONETRANSFER))]
    public void ReceiveZoneTransfer(ZONE_102_PROTOCOL.MSG_ZONETRANSFER message) {
        Logger.Debug("Container (owned by: {0}) received zone transfer request for zone: {1}",
            Logger.Args(_instanceOwnerId, message.DestinationZone));

        // Throw an exception if we don't have this zone.
        if (!_zones.ContainsKey(message.DestinationZone)) {
            throw new Exception($"Zone {message.DestinationZone} not found in instance container {_instanceOwnerId}");
        }

        // Otherwise, forward this transfer message to the zone.
        _zones[message.DestinationZone].Forward(message);
    }

    [MessageHandler(typeof(ZONE_102_PROTOCOL.MSG_ZONELOADRESULTS))]
    public void ReceiveZoneLoadResults(ZONE_102_PROTOCOL.MSG_ZONELOADRESULTS message) {
        var zoneName = message.ZoneData.m_zoneName;
        var zoneActor = CreateZone(zoneName);
        zoneActor.Tell(message);

        _zones[zoneName] = zoneActor;
        _questProgress.AddZone(zoneName);
    }

    // Only the game world waits on this (zone preloads); an instance has nothing to do with it.
    [MessageHandler(typeof(GameWorld.ZoneReady))]
    private void ReceiveZoneReady() { }

    [MessageHandler(typeof(ZONE_102_PROTOCOL.MSG_INSTANCECONTAINERHASZONE))]
    public void ReceiveInstanceContainerHasZone(ZONE_102_PROTOCOL.MSG_INSTANCECONTAINERHASZONE message) 
        => Sender.Tell(new ZONE_102_PROTOCOL.MSG_INSTANCECONTAINERHASZONERSP {
            HasZone = _zones.ContainsKey(message.ZoneName)
        });

    [MessageHandler(typeof(ZONE_102_PROTOCOL.MSG_MODIFYTRIGGEROBJECT))]
    public void ReceiveModifyTriggerObject(ZONE_102_PROTOCOL.MSG_MODIFYTRIGGEROBJECT message) {
        foreach (var zoneActor in _zones.Values) {
            if (zoneActor.Equals(Sender)) {
                continue;
            }

            zoneActor.Tell(new ZONE_102_PROTOCOL.MSG_MODIFYTRIGGEROBJECT {
                ObjectName = message.ObjectName,
                StateName = message.StateName,
                PlayerActor = message.PlayerActor,
                PlayerGameObject = message.PlayerGameObject,
                PlayerSpawned = message.PlayerSpawned,
                Relayed = true,
            }, Self);
        }
    }

    // A zone's news for the players of the instance's other zones (dungeon quests moving on).
    [MessageHandler(typeof(ZONE_102_PROTOCOL.MSG_ZONEBROADCAST))]
    public void ReceiveZoneBroadcast(ZONE_102_PROTOCOL.MSG_ZONEBROADCAST message) {
        foreach (var zoneActor in _zones.Values) {
            if (zoneActor.Equals(Sender)) {
                continue;
            }

            zoneActor.Tell(message, Self);
        }
    }

    [MessageHandler(typeof(ZONE_102_PROTOCOL.MSG_DROPINSTANCEZONE))]
    public void ReceiveDropInstanceZone(ZONE_102_PROTOCOL.MSG_DROPINSTANCEZONE message) {
        // A fresh run: the other rooms of the last run that nobody is in go as well (each checks it is empty).
        if (message.FreshRun) {
            foreach (var (name, room) in _zones) {
                if (!string.Equals(name, message.ZoneName, StringComparison.OrdinalIgnoreCase)) {
                    room.Tell(new ZONE_102_PROTOCOL.MSG_INSTANCEIDLEEXPIRE { Force = true }, Self);
                }
            }

            // The dungeon's own quests start over with the fresh rooms. Before, the last run's steps stayed with this
            // container (it lives as long as its owner), so a fresh copy handed them straight back while its doors were
            // shut again: Cyndr's fresh Shirataki Temple at 5:43 AM on 2026-11-21 gave him River Temple's gate key step
            // as done, and the lever that needs that step done in this copy never offered itself (stuck 30+ minutes).
            // Also when the room was already closed for being empty, as it was then.
            var quests = WizardData.Collections.DungeonQuestIndex.GetQuestsForZones([message.ZoneName])
                .Select(q => (string) q.m_questName).ToList();
            if (quests.Count > 0 && _questProgress.ForgetQuests(quests) > 0) {
                Logger.Information("Fresh run of {0} (owner {1}): its quests start over ({2}).",
                    Logger.Args(message.ZoneName, _instanceOwnerId, string.Join(", ", quests)));
            }

            // Its encounters run again too (Castle Darkmoor's fights, issue #1793).
            _questProgress.ForgetEncounterRuns();
        }

        if (!_zones.Remove(message.ZoneName, out var zoneActor)) {
            return;
        }

        // A room nobody is in is closed to save memory, but it is still a room of this dungeon run: its quests stay the
        // instance's quests, so a step done in another room is still told to the instance (his log, 2026-11-15: Katzenstein's
        // Lab's first room closed while Ultimus beat Clanker in the next one; the win was never told to the instance, and
        // walking back in replaced his quest with the instance's copy, Clanker undone). Only when the last room goes.
        if (_zones.Count == 0) {
            _questProgress.KeepOnly([]);
            _questProgress.ForgetEncounterRuns();
        }

        Logger.Information("Dropping instance zone {ZoneName} (owner {OwnerId})",
            Logger.Args(message.ZoneName, _instanceOwnerId));

        Context.Stop(zoneActor);

        // A match container serves one match only, so nothing will ever transfer into it again.
        if (_zones.Count == 0 && removeWhenEmpty) {
            Context.Parent.Tell(new ZONE_102_PROTOCOL.MSG_INSTANCECONTAINEREMPTY { OwnerId = _instanceOwnerId });
        }
    }

    private IActorRef CreateZone(string zoneName) {
        var zoneActorName = SanitizeZoneName(zoneName);
        var zoneId = GetNextDynamicZoneId();

        // Every zone created under an instance container is, by definition, instanced.
        var zone = Context.ActorOf(Zone.Core.Zone.Props(zoneName, zoneId, true, _questProgress, _instanceOwnerId), zoneActorName);

        // Log the new zone creation.
        Logger.Information("Game world created new zone: {ZoneName}",
            Logger.Args(zoneName));

        return zone;
    }

    private static string SanitizeZoneName(string zoneName)
        => zoneName.Replace('/', '-');

    private uint GetNextDynamicZoneId() {
        uint id;
        var random = new Random();
        do {
            id = (uint) random.Next(1, int.MaxValue);
        } while (_dynamicZoneIds.Contains(id));

        _dynamicZoneIds.Add(id);

        return id;
    }

}