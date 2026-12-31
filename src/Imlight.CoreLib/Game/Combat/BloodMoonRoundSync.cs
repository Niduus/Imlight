using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;

namespace Imlight.CoreLib.Game.Combat;

/// <summary>Versioned, exact private messages over the existing authenticated game command transport.
/// A fresh server nonce distinguishes different executions, even when a sigil reuses its duel ID.</summary>
internal static class BloodMoonRoundSyncWire {
    internal const string Prefix = "bm-round-sync-v1";
    internal const string Ready = Prefix + " ready";
    internal enum Kind { Hello, Off, Complete }
    internal readonly record struct Request(Kind Kind, ulong Duel=0, int Round=0, string Nonce=null);

    internal static bool Reserved(string text) => text==Prefix || text?.StartsWith(Prefix+" ",StringComparison.Ordinal)==true;
    internal static bool ValidNonce(string value) => value is {Length:16} && value!="0000000000000000" &&
        value.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    internal static bool TryParse(string text,out Request request) {
        request=default;
        if(text==Prefix+" hello"){request=new(Kind.Hello);return true;}
        if(text==Prefix+" off"){request=new(Kind.Off);return true;}
        if(text is null || text.Length>96)return false;
        var words=text.Split(' ');
        if(words.Length!=5||words[0]!=Prefix||words[1]!="complete"||
           !ulong.TryParse(words[2],NumberStyles.None,CultureInfo.InvariantCulture,out var duel)||duel==0||
           !int.TryParse(words[3],NumberStyles.None,CultureInfo.InvariantCulture,out var round)||round<=0||
           words[2]!=duel.ToString(CultureInfo.InvariantCulture)||words[3]!=round.ToString(CultureInfo.InvariantCulture)||!ValidNonce(words[4]))return false;
        request=new(Kind.Complete,duel,round,words[4]);return true;
    }
    // Server transport controls are not announcement text: only the exact ready/challenge grammar qualifies.
    internal static bool IsServerControl(string text) => text==Ready ||
        (text?.StartsWith(Prefix+" round ",StringComparison.Ordinal)==true &&
         TryParse(Prefix+" complete "+text[(Prefix.Length+7)..],out var request) && request.Kind==Kind.Complete);
    internal static string Challenge(ulong duel,int round,string nonce)=>
        string.Create(CultureInfo.InvariantCulture,$"{Prefix} round {duel} {round} {nonce}");
    internal static string NewNonce() {
        string nonce;
        do {nonce=Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();} while(!ValidNonce(nonce));
        return nonce;
    }
}

/// <summary>Duel-actor-local unanimous acceptance. A missing, departing, late, disabled or legacy
/// session invalidates the entire round, rather than silently shrinking its required roster.</summary>
internal sealed class BloodMoonRoundReady<T> where T:notnull {
    private readonly HashSet<T> _capable=[];
    private HashSet<T> _required;
    private readonly HashSet<T> _ready=[];
    private ulong _duel;
    private int _round;
    private string _nonce;
    private bool _completed;

    internal void Capability(T actor,bool supported) {
        if(supported)_capable.Add(actor);
        else { _capable.Remove(actor); if(_required?.Contains(actor)==true)Invalidate(); }
    }
    internal void Invalidate() {_required=null;_ready.Clear();_completed=false;_nonce=null;}
    internal void Reset() {_capable.Clear();Invalidate();}
    private bool Matches(IReadOnlyCollection<T> roster,bool eligible)=>eligible&&_required is not null&&roster.Count==_required.Count&&
        _required.SetEquals(roster)&&_required.All(_capable.Contains);

    internal bool Begin(ulong duel,int round,string nonce,IReadOnlyCollection<T> roster,bool eligible) {
        Invalidate();
        if(!eligible||duel==0||round<=0||!BloodMoonRoundSyncWire.ValidNonce(nonce)||roster.Count==0||roster.Distinct().Count()!=roster.Count||!roster.All(_capable.Contains))return false;
        _duel=duel;_round=round;_nonce=nonce;_required=new(roster);return true;
    }
    internal bool Ack(T session,ulong duel,int round,string nonce,IReadOnlyCollection<T> roster,bool eligible) {
        if(_required is null||_completed)return false;
        if(!Matches(roster,eligible)){Invalidate();return false;}
        if(duel!=_duel||round!=_round||nonce!=_nonce||!_required.Contains(session)||!_ready.Add(session))return false;
        if(_ready.Count!=_required.Count)return false;
        _completed=true;return true;
    }
    internal void EndExecution(){if(!_completed)Invalidate();}
    internal bool CanShortenPlanning(ulong duel,int previousRound,IReadOnlyCollection<T> roster,bool eligible) {
        // The first round has no preceding animation to acknowledge. The ordinary join grace
        // period has already finished before this check. Only a fully negotiated, eligible
        // roster can skip the additional fixed planning pause, and the caller checks again
        // immediately before opening the actual planning phase.
        if(previousRound==0)return duel!=0&&eligible&&roster.Count>0&&
            roster.Distinct().Count()==roster.Count&&roster.All(_capable.Contains);
        return _completed&&duel==_duel&&previousRound==_round&&Matches(roster,eligible);
    }
}
