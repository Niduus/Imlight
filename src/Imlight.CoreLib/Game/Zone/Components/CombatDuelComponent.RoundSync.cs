using System;
using System.Linq;
using Akka.Actor;
using Imcodec.MessageLayer.Generated;
using Imcodec.ObjectProperty;
using Imcodec.ObjectProperty.TypeCache;
using Imcodec.Types;
using Imcodec.MessageLayer;
using Imlight.Common;
using Imlight.CoreLib.Game.Combat;
using Imlight.CoreLib.Shared.Behaviors;
using Imlight.CoreLib.Shared.Networking;
using Imlight.CoreLib.Shared.Packets;

namespace Imlight.CoreLib.Game.Zone.Components;

internal sealed partial class CombatDuelComponent {
    private readonly BloodMoonRoundReady<IActorRef> _roundReady = new();
    private long _roundResolutionGeneration;
    private bool _deferredSummonThisRound, _endedWithRoundSync;
    private DateTime? _roundFastPlanningStartedUtc;
    private static bool RoundSyncEnabled => ConfigurationManager.GetValue("Battle.BloodMoonRoundSync", false);

    private IActorRef[] RoundSyncRoster(out bool eligible) {
        var humans=SubCircles.Where(c=>c is {Occupied:true,IsHumanPlayer:true}).ToArray();
        var roster=humans.Select(c=>c.ParticipantActor).ToArray();
        // A legacy observer in the zone sees the same combat broadcast. Until the zone can prove its
        // capability, conservatively keep original timing. Instances/special encounters are not accelerated.
        eligible=RoundSyncEnabled&&!IsPvPDuel&&!IsTutorialDuel&&!IsDuelCircle&&!NoTransfer&&
            !_deferredSummonThisRound&&_encounter is null&&!_encounterBattleCounted&&
            Entity.Zone is {IsInstance:false} zone&&!Events.Deckathalon.IsFloorZone(zone.ZonePath)&&
            zone.ScriptState.MatchesRoundSyncPlayers(roster)&&humans.Length>0&&
            humans.All(c=>c.AddedToDuel&&c.ParticipantActor is not null&&c.ParticipantActor is not IInternalActorRef {IsTerminated:true});
        return roster;
    }

    private COMBAT_106_PROTOCOL.MSG_ROUNDRESOLUTION RoundResolutionMessage()=>new(){DuelId=SigilId,Round=Duel.m_roundNum,Generation=_roundResolutionGeneration};

    private void SendRoundActions(DOODLEDOUG_MESSAGES_51_PROTOCOL.MSG_COMBATACTIONS msg,bool hasActions) {
        if(!RoundSyncEnabled||!hasActions) { _roundReady.Invalidate(); ZoneBroadcast(msg); return; }
        var roster=RoundSyncRoster(out var eligible);
        if(!eligible) { _roundReady.Invalidate(); ZoneBroadcast(msg); return; }
        var nonce=BloodMoonRoundSyncWire.NewNonce();
        if(!_roundReady.Begin(SigilId,Duel.m_roundNum,nonce,roster,eligible&&hasActions)) {
            ZoneBroadcast(msg);return;
        }
        // Both messages use the same sender and recipient, preserving actor mailbox order before socket output.
        foreach(var actor in roster) {
            actor.Tell(msg,Self);
            actor.Tell(new EXTENDEDBASE_2_PROTOCOL.MSG_SERVERMESSAGE {
                Message=BloodMoonRoundSyncWire.Challenge(SigilId,Duel.m_roundNum,nonce),Modal=0
            },Self);
        }
        Entity.ZoneRef.Tell(new ZONE_102_PROTOCOL.MSG_ZONEBROADCAST {Selfless=false,Sender=Self,Message=msg,Except=roster});
    }

    [MessageHandler(typeof(COMBAT_106_PROTOCOL.MSG_DUELROUNDSYNC))]
    private void ReceiveDuelRoundSync(COMBAT_106_PROTOCOL.MSG_DUELROUNDSYNC message) {
        if(!_isActive||message.Actor is null||!Equals(Sender,message.Actor)||
           !SubCircles.Any(c=>c is {Occupied:true,IsHumanPlayer:true}&&Equals(c.ParticipantActor,message.Actor)))return;
        if(message.Request.Kind==BloodMoonRoundSyncWire.Kind.Off||!message.Capability||!RoundSyncEnabled) {
            _roundReady.Capability(message.Actor,false);return;
        }
        if(message.Request.Kind==BloodMoonRoundSyncWire.Kind.Hello) {
            _roundReady.Capability(message.Actor,true);return;
        }
        if(Duel.m_duelPhase!=kDuelPhase.kPhase_Execution)return;
        var roster=RoundSyncRoster(out var eligible);
        var request=message.Request;
        if(!_roundReady.Ack(message.Actor,request.Duel,request.Round,request.Nonce,roster,eligible))return;
        Timers.Cancel(RESOUTION_TIME_KEY);
        _gameLogWatch=null;
        _endedWithRoundSync=true;
        SendHealthGlobesNow();
        ReceiveRoundResolution(RoundResolutionMessage());
    }

    private TimeSpan RoundSyncPlanningDelay() {
        if(!RoundSyncEnabled) { _roundFastPlanningStartedUtc=null; return TimeSpan.FromSeconds(DUEL_NEW_ROUND_DELAY); }
        var roster=RoundSyncRoster(out var eligible);
        _roundFastPlanningStartedUtc=_roundReady.CanShortenPlanning(SigilId,Duel.m_roundNum-1,roster,eligible)?DateTime.UtcNow:null;
        return TimeSpan.FromSeconds(_roundFastPlanningStartedUtc.HasValue?0.15:DUEL_NEW_ROUND_DELAY);
    }
    private bool DelayPlanningForLegacyFallback() {
        if(_roundFastPlanningStartedUtc is not { } started)return false;
        _roundFastPlanningStartedUtc=null;
        var roster=RoundSyncRoster(out var eligible);
        if(_roundReady.CanShortenPlanning(SigilId,Duel.m_roundNum-1,roster,eligible))return false;
        var remaining=TimeSpan.FromSeconds(DUEL_NEW_ROUND_DELAY)-(DateTime.UtcNow-started);
        if(remaining<=TimeSpan.Zero)return false;
        Timers.StartSingleTimer(PREPLANNING_TIME_KEY,new COMBAT_106_PROTOCOL.MSG_PLANNINGPHASEBEGIN(),remaining);
        return true;
    }
}
