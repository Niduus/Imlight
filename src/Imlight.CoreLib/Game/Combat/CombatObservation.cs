/*
 * Optional local Blood Moon combat observation receipt for Imlight/Ahziael.
 * No gameplay mutations and no protocol changes. AGPL-3.0-or-later.
 */
using Imcodec.ObjectProperty.TypeCache;
using Imlight.Common;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace Imlight.CoreLib.Game.Combat;

/// <summary>Bounded observation of actual recursive resolver leaves. Unprovable wrappers/identity fail closed.
/// Local opt-in only, no network message or gameplay state assignment.</summary>
internal sealed class CombatObservation {
    private static readonly bool Enabled = Environment.GetEnvironmentVariable("IMLIGHT_BMOBS1") == "1";
    private static readonly Guid Session = Guid.NewGuid();
    private sealed record ProcessIdentity(int Id,long StartUtcTicks);
    private static readonly ProcessIdentity ProcessBinding=ReadProcessIdentity();
    private static bool ValidProcessIdentity(int id,long start,long now)=>id>0&&start>0&&start<=now;
    private static ProcessIdentity ReadProcessIdentity() {
        try {
            using var process=Process.GetCurrentProcess();
            var id=process.Id;var started=process.StartTime.ToUniversalTime().Ticks;
            return ValidProcessIdentity(id,started,DateTime.UtcNow.Ticks)?new(id,started):null;
        }catch(Exception){return null;}
    }
    private const int MaxBytes = 64*1024;
    private static long s_nextInstance;
    private sealed record InstanceId(ulong Value);
    private static readonly ConditionalWeakTable<SpellEffect,InstanceId> s_instances = new();
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly HashSet<kSpellEffects> Supported = [
        kSpellEffects.kDamage, kSpellEffects.kDamageNoCrit, kSpellEffects.kHeal,
        kSpellEffects.kModifyPips, kSpellEffects.kModifyPowerPips, kSpellEffects.kModifyShadowPips, kSpellEffects.kModifySchoolPips,
        kSpellEffects.kModifyIncomingDamage, kSpellEffects.kModifyOutgoingDamage, kSpellEffects.kModifyIncomingDamageType,
        kSpellEffects.kModifyIncomingHeal, kSpellEffects.kModifyOutgoingHeal, kSpellEffects.kAbsorbDamage,
    ];

    private sealed record Hanging(ulong Instance,uint Spell,uint Enchantment,int Source,string Kind,string School,string Disposition,
        int Param,int Rounds,[property:JsonIgnore] int ParamPerRound);
    private sealed record Participant(int[] Pips,Hanging[] Hanging);
    private sealed record Delta(int Slot,Participant Before,Participant After);
    private sealed record Frame(int Sequence,string Phase,int[] Path,int Act,string Kind,Delta[] Participants);
    private sealed record Envelope(int Version,Guid Session,int ProcessId,long ProcessStartUtcTicks,ulong Duel,int Round,int Ordinal,int Caster,uint Spell,bool Complete,Frame[] Effects);

    // Optional v2 extension: preserve all existing v1 record/method signatures.
    // Health events are scoped to the same real leaf, with requested overkill
    // amount and actual clamped before/after state kept separately.
    private sealed record HealthEvent(int Slot,string Kind,int Amount,int Before,int After);
    private sealed record StoredHealth(int Sequence,HealthEvent Event);
    private static class HealthStore {
        internal static readonly bool Enabled=Environment.GetEnvironmentVariable("IMLIGHT_BMOBS2")=="1";
        internal static readonly ConditionalWeakTable<CombatObservation,List<StoredHealth>> Events=new();
    }
    internal static bool HealthActive=>HealthStore.Enabled&&Active;
    internal static void RecordHealth(int slot,string kind,int amount,int before,int after){
        var owner=s_active;if(!HealthStore.Enabled||owner is not {_valid:true})return;
        try{
            Require(owner._path is not null&&owner._slots.ContainsKey(slot)&&kind is "damage" or "heal"&&
                amount>=0&&before>=0&&after>=0&&Math.Abs((long)after-before)<=amount&&
                (kind=="damage"?after<=before:after>=before));
            var list=HealthStore.Events.GetValue(owner,_=>[]);
            var prior=list.LastOrDefault(e=>e.Event.Slot==slot);
            Require(list.Count<128&&list.Count(e=>e.Sequence==owner._frames.Count)<64&&
                (prior is null||prior.Event.After==before));
            list.Add(new(owner._frames.Count,new(slot,kind,amount,before,after)));
        }catch(Exception){owner.Invalidate();}
    }
    // Independent opt-in own-turn observations. The duration can tick on a pass, fizzle or
    // unsupported spell, before the spell's recursive observer exists. Keep the existing
    // BMOBS1/v2 envelope and activation signatures untouched.
    internal sealed record PeriodicEvent(int Sequence,ulong Instance,uint Spell,uint Enchantment,int Source,
        string Kind,string School,string Disposition,int RoundsBefore,int RoundsAfter,bool Removed,
        int RawAmount,int Amount,int Before,int After);
    internal sealed record PeriodicPending(SpellEffect Effect,ulong Instance,int Rounds,int RawAmount,int Before) {
        internal int? Requested,After;
    }
    internal sealed class PeriodicBatch(CombatDuelSubCircle holder,ulong duel,int round) {
        internal readonly CombatDuelSubCircle Holder=holder;
        internal readonly ulong Duel=duel;
        internal readonly int Round=round;
        internal readonly List<PeriodicEvent> Events=[];
        internal PeriodicPending Pending;
        internal bool Valid=true;
    }
    private sealed record PeriodicBinding(PeriodicBatch Batch,CombatAction Action);
    private static class PeriodicStore {
        [ThreadStatic] internal static PeriodicBatch Active;
        internal static readonly ConditionalWeakTable<CombatActionListObj,List<PeriodicBinding>> Bound=new();
    }
    private sealed class PeriodicActivation : IDisposable {
        private readonly PeriodicBatch _old;
        internal PeriodicActivation(PeriodicBatch batch){_old=PeriodicStore.Active;PeriodicStore.Active=batch;}
        public void Dispose()=>PeriodicStore.Active=_old;
    }
    internal static PeriodicBatch TryBeginPeriodic(CombatDuelSubCircle holder,ulong duel,int round) {
        if(!Enabled||!HealthStore.Enabled||ProcessBinding is null)return null;
        try {
            if(holder is null||holder.SlotIndex is <0 or >=32||duel==0||round<0)return null;
            return new(holder,duel,round);
        }catch(Exception){return null;}
    }
    internal static IDisposable ActivatePeriodic(PeriodicBatch batch)=>batch is null&&PeriodicStore.Active is null?null:new PeriodicActivation(batch);
    internal static void AbortPeriodic()=>InvalidatePeriodic(PeriodicStore.Active);
    private static void InvalidatePeriodic(PeriodicBatch batch){if(batch is not null){batch.Valid=false;batch.Pending=null;}}
    internal static void BeginPeriodicTick(CombatDuelSubCircle holder,SpellEffect effect){
        var batch=PeriodicStore.Active;if(batch is not {Valid:true})return;
        try{
            Require(ReferenceEquals(holder,batch.Holder)&&effect is not null&&batch.Pending is null);
            var kind=effect.m_effectType;
            // No activation for a deferred countdown or the existing post-death HOT removal.
            if(kind==kSpellEffects.kDeferredDamage&&effect.m_numRounds>1||kind==kSpellEffects.kHealOverTime&&!holder.IsAlive)return;
            if(kind is not (kSpellEffects.kDamageOverTime or kSpellEffects.kDeferredDamage or kSpellEffects.kHealOverTime))return;
            Require(effect.m_numRounds>0&&effect.m_paramPerRound>=0&&effect.m_spellTemplateID>0&&
                holder._hangingEffects.Any(e=>ReferenceEquals(e,effect))&&batch.Events.Count<64);
            var before=holder.ParticipantGameStats?.m_currentHitpoints??-1;
            Require(before>=0&&(batch.Events.Count==0||batch.Events[^1].After==before));
            var id=s_instances.GetValue(effect,_=>new InstanceId((ulong)Interlocked.Increment(ref s_nextInstance))).Value;
            Require(id>0&&batch.Events.All(e=>e.Instance!=id));
            batch.Pending=new(effect,id,effect.m_numRounds,effect.m_paramPerRound,before);
        }catch(Exception){InvalidatePeriodic(batch);}
    }
    internal static bool PeriodicHealthActive(CombatDuelSubCircle holder,SpellEffect effect){
        var b=PeriodicStore.Active;
        return b is {Valid:true,Pending:{ } tick}&&ReferenceEquals(b.Holder,holder)&&ReferenceEquals(tick.Effect,effect);
    }
    internal static void RecordPeriodicHealth(CombatDuelSubCircle holder,SpellEffect effect,int requested,int before,int after){
        var batch=PeriodicStore.Active;if(batch is not {Valid:true})return;
        try{
            Require(PeriodicHealthActive(holder,effect));var tick=batch.Pending;
            Require(tick.Requested is null&&before==tick.Before&&requested>=0&&after>=0&&
                Math.Abs((long)after-before)<=requested&&
                (effect.m_effectType==kSpellEffects.kHealOverTime?after>=before:after<=before));
            tick.Requested=requested;tick.After=after;
        }catch(Exception){InvalidatePeriodic(batch);}
    }
    internal static void FinishPeriodicTick(CombatDuelSubCircle holder,SpellEffect effect){
        var batch=PeriodicStore.Active;if(batch is not {Valid:true,Pending:{ } tick})return;
        try{
            Require(ReferenceEquals(holder,batch.Holder)&&ReferenceEquals(effect,tick.Effect)&&tick.Requested.HasValue&&tick.After.HasValue&&
                holder.ParticipantGameStats?.m_currentHitpoints==tick.After.Value&&effect.m_numRounds==tick.Rounds-1);
            var removed=!holder._hangingEffects.Any(e=>ReferenceEquals(e,effect));
            Require(removed==(effect.m_numRounds==0));
            var school=(string)effect.m_sDamageType??"";var disposition=effect.m_disposition.ToString();var source=CombatCharms.SourceOf(effect);
            Require(school.Length<=80&&school.All(c=>c is >= ' ' and <= '~')&&source is >=0 and <=2&&
                disposition is "kBoth" or "kBeneficial" or "kHarmful");
            batch.Events.Add(new(batch.Events.Count,tick.Instance,effect.m_spellTemplateID,effect.m_enchantmentSpellTemplateID,source,
                effect.m_effectType.ToString(),school,disposition,tick.Rounds,effect.m_numRounds,removed,tick.RawAmount,tick.Requested.Value,tick.Before,tick.After.Value));
            batch.Pending=null;
        }catch(Exception){InvalidatePeriodic(batch);}
    }
    // The direct own-turn action is appended only AFTER tick-triggered cheats. Its object
    // identity survives later announcement insertions. Bind exact final wire ordinal at publish.
    private sealed class PeriodicActionBind(PeriodicBatch batch,CombatActionListObj list,int index):IDisposable {
        public void Dispose(){
            try{
                if(batch is not {Valid:true,Pending:null}||batch.Events.Count==0)return;
                Require(index>=0&&list.m_actionList.Count==index+1);
                var action=list.m_actionList[index];
                Require(action is not null&&action.m_spellCaster==batch.Holder.SlotIndex&&
                    list.m_actionList.Count(a=>ReferenceEquals(a,action))==1);
                var bound=PeriodicStore.Bound.GetValue(list,_=>[]);
                Require(bound.Count<1024&&bound.All(b=>!ReferenceEquals(b.Action,action)));
                bound.Add(new(batch,action));
            }catch(Exception){InvalidatePeriodic(batch);}
        }
    }
    internal static IDisposable BindPeriodicAction(PeriodicBatch batch,CombatActionListObj list){
        try {
            return batch is {Valid:true,Pending:null}&&batch.Events.Count>0?new PeriodicActionBind(batch,list,list.m_actionList.Count):null;
        }catch(Exception){InvalidatePeriodic(batch);return null;}
    }
    // A distinct marker, so old consumers continue to parse BMOBS1(v1/v2) unchanged.
    // No original casting slot is invented: SpellEffect retains the card and source type,
    // not the ordinary caster; holder is the exact participant whose own turn ticked.
    internal static string[] BuildPeriodicReceipts(CombatActionListObj list){
        if(!PeriodicStore.Bound.TryGetValue(list,out var bindings))return [];
        PeriodicStore.Bound.Remove(list);
        try{
            Require(list.m_actionList.Count<1024&&bindings.Count<1024&&ProcessBinding is not null);
            var receipts=new List<(int Ordinal,string Json)>();
            foreach(var binding in bindings){
                var batch=binding.Batch;
                if(!batch.Valid)continue;
                var indexes=Enumerable.Range(0,list.m_actionList.Count).Where(i=>ReferenceEquals(list.m_actionList[i],binding.Action)).ToArray();
                Require(indexes.Length==1&&binding.Action.m_spellCaster==batch.Holder.SlotIndex&&receipts.All(x=>x.Ordinal!=indexes[0]));
                var json=JsonSerializer.Serialize(new {Version=1,Session,ProcessId=ProcessBinding.Id,ProcessStartUtcTicks=ProcessBinding.StartUtcTicks,
                    batch.Duel,batch.Round,Ordinal=indexes[0],Holder=batch.Holder.SlotIndex,Spell=binding.Action.m_spell?.m_templateID??0,
                    Complete=true,Ticks=batch.Events.ToArray()},JsonOptions);
                Require(Encoding.UTF8.GetByteCount(json)<MaxBytes-200);
                receipts.Add((indexes[0],json));
            }
            return receipts.OrderBy(x=>x.Ordinal).Select(x=>x.Json).ToArray();
        }catch(Exception){return [];}
    }
    internal static void PublishPeriodic(CombatActionListObj list){
        try{foreach(var json in BuildPeriodicReceipts(list))Logger.Debug("BMOBST1 {0}",Logger.Args(json));}catch(Exception){}
    }

    private string SerializeReceipt(Envelope envelope){
        if(!HealthStore.Enabled)return JsonSerializer.Serialize(envelope,JsonOptions);
        var events=HealthStore.Events.TryGetValue(this,out var list)?list:[];
        return JsonSerializer.Serialize(new {
            Version=2,envelope.Session,envelope.ProcessId,envelope.ProcessStartUtcTicks,envelope.Duel,
            envelope.Round,envelope.Ordinal,envelope.Caster,envelope.Spell,envelope.Complete,
            Effects=envelope.Effects.Select(frame=>new{frame.Sequence,frame.Phase,frame.Path,frame.Act,frame.Kind,
                frame.Participants,HealthEvents=events.Where(e=>e.Sequence==frame.Sequence).Select(e=>e.Event).ToArray()}).ToArray()
        },JsonOptions);
    }

    private readonly QueuedCombatAction _action;
    private readonly ulong _duel;
    private readonly int _round,_ordinal;
    private readonly int _expectedEffects;
    private readonly Dictionary<int,CombatDuelSubCircle> _slots;
    private Dictionary<int,Participant> _latest;
    private readonly List<Frame> _frames=[];
    private bool _valid=true;
    private int[] _path;
    private int _act;
    private string _kind;

    // The existing live classes retain their original fields and all method signatures.
    // The cast runs synchronously on its duel actor thread; nested casts explicitly suspend/restore
    // the outer observer, including unsupported/default-disabled nested casts.
    [ThreadStatic] private static CombatObservation s_active;
    private int[] _traversal;
    private int _chosenIndex=-1;
    internal static bool Active=>s_active is {_valid:true};
    private sealed class Activation : IDisposable {
        private readonly CombatObservation _previous;
        internal Activation(CombatObservation observation) { _previous=s_active;s_active=observation; }
        public void Dispose()=>s_active=_previous;
    }
    internal static IDisposable Activate(CombatObservation observation) =>
        observation is null&&s_active is null?null:new Activation(observation);
    private sealed class Traversal : IDisposable {
        private readonly CombatObservation _owner;
        private readonly int[] _prior;
        private readonly int _priorChoice;
        internal Traversal(CombatObservation owner,int[] path) {
            _owner=owner;_prior=owner._traversal;_priorChoice=owner._chosenIndex;
            owner._traversal=path;owner._chosenIndex=-1;
        }
        public void Dispose() {
            if(_owner._chosenIndex!=-1)_owner.Invalidate();
            _owner._traversal=_prior;_owner._chosenIndex=_priorChoice;
        }
    }
    internal static IDisposable EnterRoot(int index) {
        var o=s_active;if(o is not {_valid:true})return null;
        try {
            Require(o._traversal is null&&o._chosenIndex==-1&&index>=0&&index<o._expectedEffects);
            return new Traversal(o,[index]);
        }catch(Exception){o.Invalidate();return null;}
    }
    internal static IDisposable EnterChild(int index) {
        var o=s_active;if(o is not {_valid:true})return null;
        try {
            Require(o._traversal is {Length:>0 and <16}&&index is >=0 and <=1024&&o._chosenIndex==-1);
            return new Traversal(o,ChildPath(o._traversal,index));
        }catch(Exception){o.Invalidate();return null;}
    }
    internal static void ChosenIndex(int index) {
        var o=s_active;if(o is not {_valid:true})return;
        if(o._traversal is null||o._chosenIndex!=-1||index<0||index>1024){o.Invalidate();return;}
        o._chosenIndex=index;
    }
    internal static IDisposable EnterChosenChild() {
        var o=s_active;if(o is not {_valid:true})return null;
        var index=o._chosenIndex;o._chosenIndex=-1;
        return EnterChild(index);
    }
    internal static void ObserveBeforeLeaf(SpellEffect effect) {
        var o=s_active;if(o is not null)o.BeforeEffect(o._traversal,effect);
    }
    internal static void ObserveAfterLeaf()=>s_active?.AfterEffect();
    internal static void InvalidateCurrent()=>s_active?.Invalidate();

    private CombatObservation(QueuedCombatAction action,ulong duel,int round,int ordinal,int effects) {
        _action=action;_duel=duel;_round=round;_ordinal=ordinal;_expectedEffects=effects;
        _slots=action.SpellCaster._duelActor.ActiveSubCircles.ToDictionary(p=>p.SlotIndex);
        _latest=Capture();
    }

    internal static CombatObservation TryBegin(QueuedCombatAction action,ulong duel,int round,int ordinal,bool alreadyPaid) {
        if(!Enabled||ProcessBinding is null||alreadyPaid)return null;
        try {
            if(action?.Spell is null||action.SpellCaster is null||action.SpellTemplate?.m_effects is not {Count:>0 and <=16} effects||
                duel==0||round<0||ordinal is <0 or >=1024||action.SpellCaster.SlotIndex is <0 or >=32||action.Spell.m_templateID==0||
                action.ShownTemplateId!=0&&action.ShownTemplateId!=action.Spell.m_templateID||
                !ValidTree(effects))return null;
            return new(action,duel,round,ordinal,effects.Count);
        }catch(Exception){return null;}
    }
    internal void Invalidate()=>_valid=false;
    private static void Require(bool ok) { if(!ok)throw new InvalidOperationException("Unprovable local observation"); }
    private static bool Same(Participant a,Participant b)=>a.Pips.SequenceEqual(b.Pips)&&a.Hanging.SequenceEqual(b.Hanging);

    private Dictionary<int,Participant> Capture() {
        var slots=_action.SpellCaster._duelActor.ActiveSubCircles;
        Require(slots.Length==_slots.Count&&slots.Length is >0 and <=16&&slots.All(s=>_slots.TryGetValue(s.SlotIndex,out var initial)&&ReferenceEquals(s,initial)));
        var result=new Dictionary<int,Participant>();var ids=new HashSet<ulong>();
        foreach(var s in slots.OrderBy(p=>p.SlotIndex)) {
            Require(s.SlotIndex is >=0 and <32&&s.CombatParticipant is not null);
            var p=s.CombatParticipant;
            var pip=p.m_pipCount;
            int[] pips=[pip.m_genericPips,pip.m_powerPips,pip.m_shadowPips,pip.m_balancePips,pip.m_deathPips,pip.m_firePips,pip.m_icePips,pip.m_lifePips,pip.m_mythPips,pip.m_stormPips];
            Require(pips.All(n=>n is >=0 and <=7)&&pips.Where((_,i)=>i!=2).Sum()<=7);
            var hanging=new List<Hanging>();
            foreach(var e in p.m_hangingEffects??[]) {
                Require(e is not null&&hanging.Count<64&&ids.Count<64);
                var id=s_instances.GetValue(e,_=>new InstanceId((ulong)Interlocked.Increment(ref s_nextInstance))).Value;
                Require(id>0&&ids.Add(id));
                var kind=e.m_effectType.ToString();var school=(string)e.m_sDamageType??"";var disposition=e.m_disposition.ToString();
                Require(kind.Length is >0 and <=80&&school.Length<=80&&kind.All(c=>c is >= ' ' and <= '~')&&school.All(c=>c is >= ' ' and <= '~')&&
                    disposition is "kBoth" or "kBeneficial" or "kHarmful");
                var source=CombatCharms.SourceOf(e);Require(source is >=0 and <=2);
                hanging.Add(new(id,e.m_spellTemplateID,e.m_enchantmentSpellTemplateID,source,kind,school,disposition,e.m_effectParam,e.m_numRounds,e.m_paramPerRound));
            }
            result.Add(s.SlotIndex,new(pips,hanging.ToArray()));
        }
        return result;
    }

    // Only branches whose actual resolver semantics give one unique raw template path.
    // Team conditionals and per-target random rolls may visit the same leaf multiple times;
    // those require a separate target-aware contract, never a guessed path.
    private enum TreeKind { Leaf, All, Choice, Unsupported }
    private static TreeKind Children(SpellEffect e,out SpellEffect[] children) {
        children=[];
        if(e is null||e.m_chancePerTarget!=0)return TreeKind.Unsupported;
        if(e.GetType()==typeof(SpellEffect))
            return (Supported.Contains(e.m_effectType)||e.m_effectType is kSpellEffects.kDamagePerTotalPipPower or kSpellEffects.kDamageOverTime or kSpellEffects.kHealOverTime or kSpellEffects.kDeferredDamage or kSpellEffects.kStealHealth or kSpellEffects.kDivideDamage or kSpellEffects.kStun or kSpellEffects.kStunBlock or kSpellEffects.kRemoveCharm or kSpellEffects.kRemoveWard or kSpellEffects.kRemoveOverTime or kSpellEffects.kRemoveAura)&&e.m_actNum>=0&&e.m_effectTarget is not (kEffectTarget.kGlobal or kEffectTarget.kSpell or kEffectTarget.kSpecificSpells)
                ?TreeKind.Leaf:TreeKind.Unsupported;
        if(e.GetType()==typeof(RandomSpellEffect)&&e is RandomSpellEffect random)children=random.m_effectList?.ToArray()??[];
        else if(e.GetType()==typeof(VariableSpellEffect)&&e is VariableSpellEffect variable)children=variable.m_effectList?.ToArray()??[];
        else if(e.GetType()==typeof(TargetCountSpellEffect)&&e is TargetCountSpellEffect count)children=count.m_effectLists?.Cast<SpellEffect>().ToArray()??[];
        else if(e.GetType()==typeof(ConditionalSpellEffect)&&e is ConditionalSpellEffect cond) {
            if(cond.m_effectTarget is kEffectTarget.kEnemyTeam or kEffectTarget.kEnemyTeamAllAtOnce or kEffectTarget.kFriendlyTeam or kEffectTarget.kFriendlyTeamAllAtOnce or kEffectTarget.kMultiTargetEnemy or kEffectTarget.kMultiTargetFriendly)return TreeKind.Unsupported;
            children=cond.m_elements?.Select(x=>x?.m_pEffect).ToArray()??[];
        }else if(e.GetType()==typeof(EffectListSpellEffect)&&e is EffectListSpellEffect list) {
            children=list.m_effectList?.ToArray()??[];
            return TreeKind.All;
        }else return TreeKind.Unsupported;
        return TreeKind.Choice;
    }
    private static bool ValidTree(IEnumerable<SpellEffect> effects) {
        var count=0;
        bool Visit(SpellEffect effect,int depth) {
            if(++count>1024||depth>16)return false;
            var kind=Children(effect,out var children);
            return kind==TreeKind.Leaf||kind!=TreeKind.Unsupported&&children.Length is >0 and <=1024&&
                children.Distinct(ReferenceEqualityComparer.Instance).Count()==children.Length&&children.All(c=>Visit(c,depth+1));
        }
        return effects.All(e=>Visit(e,1));
    }
    internal static int[] ChildPath(int[] parent,int index)=>parent is null?null:[..parent,index];

    private bool IsExactLeaf(int[] path,SpellEffect effect) {
        if(path is not { Length:>0 and <=16 }||path[0]<0||path[0]>=_expectedEffects)return false;
        var current=_action.SpellTemplate.m_effects[path[0]];
        foreach(var index in path.Skip(1)) {
            var kind=Children(current,out var children);
            if(kind is not (TreeKind.All or TreeKind.Choice)||index<0||index>=children.Length)return false;
            current=children[index];
        }
        return ReferenceEquals(current,effect)&&Children(current,out _)==TreeKind.Leaf;
    }
    // Every list child, exactly one selected child of each choice, each root in order.
    // A skipped leaf, repeated path, incomplete tree, or reordered leaf invalidates the entire receipt.
    private bool CoversExecutedTree() {
        var cursor=0;
        bool Visit(SpellEffect node,int[] prefix) {
            var kind=Children(node,out var children);
            if(cursor>=_frames.Count)return false;
            var next=_frames[cursor].Path;
            if(kind==TreeKind.Leaf) {
                if(!next.SequenceEqual(prefix))return false;
                cursor++;return true;
            }
            if(kind==TreeKind.All) {
                for(var i=0;i<children.Length;i++)if(!Visit(children[i],ChildPath(prefix,i)))return false;
                return true;
            }
            if(kind!=TreeKind.Choice||next.Length<=prefix.Length||!next.Take(prefix.Length).SequenceEqual(prefix))return false;
            var child=next[prefix.Length];
            return child>=0&&child<children.Length&&Visit(children[child],ChildPath(prefix,child));
        }
        for(var i=0;i<_expectedEffects;i++)if(!Visit(_action.SpellTemplate.m_effects[i],[i]))return false;
        return cursor==_frames.Count;
    }
    internal void BeforeEffect(int[] path,SpellEffect effect) {
        if(!_valid)return;
        try {
            Require(_path is null&&_frames.Count<127&&IsExactLeaf(path,effect));
            var actual=Capture();Require(actual.All(kv=>Same(_latest[kv.Key],kv.Value)));
            _path=path;_act=effect.m_actNum;_kind=effect.m_effectType.ToString();
        }catch(Exception){Invalidate();}
    }
    internal void AfterEffect() {
        if(!_valid)return;
        try {
            Require(_path is not null);
            Add("effect",_path,_act,_kind,Capture());
            _path=null;
        }catch(Exception){Invalidate();}
    }

    private void Add(string phase,int[] path,int act,string kind,Dictionary<int,Participant> next) {
        var oldIds=_latest.SelectMany(kv=>kv.Value.Hanging.Select(h=>(Slot:kv.Key,Data:h))).ToDictionary(e=>e.Data.Instance);
        var newIds=next.SelectMany(kv=>kv.Value.Hanging.Select(h=>(Slot:kv.Key,Data:h))).ToDictionary(e=>e.Data.Instance);
        // Stable references prove ordinary insertion/removal. A possible replacement or transfer,
        // or a change to unencoded absorb/DoT remaining amount, is not claimed by this first version.
        var removed=oldIds.Keys.Any(id=>!newIds.ContainsKey(id));var added=newIds.Keys.Any(id=>!oldIds.ContainsKey(id));
        // ApplyStunEffect removes a pre-existing block OR creates a new block
        // independently for each target. Mixed slots are not a transfer.
        if(removed&&added){
            Require(kind=="kStun");
            var removedBlocks=oldIds.Where(kv=>!newIds.ContainsKey(kv.Key)).Select(kv=>kv.Value).ToArray();
            var addedBlocks=newIds.Where(kv=>!oldIds.ContainsKey(kv.Key)).Select(kv=>kv.Value).ToArray();
            Require(removedBlocks.All(x=>x.Data.Kind=="kStunBlock")&&addedBlocks.All(x=>x.Data.Kind=="kStunBlock")&&
                !removedBlocks.Select(x=>x.Slot).Intersect(addedBlocks.Select(x=>x.Slot)).Any());
        }
        foreach(var (id,old) in oldIds)if(newIds.TryGetValue(id,out var current))Require(old.Slot==current.Slot&&old.Data.ParamPerRound==current.Data.ParamPerRound);
        var deltas=next.Where(kv=>!Same(_latest[kv.Key],kv.Value)).OrderBy(kv=>kv.Key).Select(kv=>new Delta(kv.Key,_latest[kv.Key],kv.Value)).ToArray();
        _frames.Add(new(_frames.Count,phase,path,act,kind,deltas));_latest=next;
    }

    private string BuildReceipt(CombatAction action,string notes) {
        if(!_valid)return null;
        try {
            Require(ProcessBinding is not null&&_path is null&&_traversal is null&&_chosenIndex==-1&&CoversExecutedTree()&&string.IsNullOrEmpty(notes)&&action.m_spell is not null&&
                action.m_spell.m_templateID==_action.Spell.m_templateID&&action.m_spellCaster==_action.SpellCaster.SlotIndex);
            // Capture actual end-of-cast removal, intercepts and pip expenditure after game logic did them.
            Add("cast-end",[],-1,"",Capture());
            var envelope=new Envelope(1,Session,ProcessBinding.Id,ProcessBinding.StartUtcTicks,_duel,_round,_ordinal,action.m_spellCaster,action.m_spell.m_templateID,true,_frames.ToArray());
            var json=SerializeReceipt(envelope);
            _valid=false; // one complete receipt per accepted cast, never emit twice
            return Encoding.UTF8.GetByteCount(json)<MaxBytes-200?json:null;
        }catch(Exception){Invalidate();return null;}
    }
    internal void Finish(CombatAction action,string notes) {
        try {
            if(BuildReceipt(action,notes) is {} json)Logger.Debug("BMOBS1 {0}",Logger.Args(json));
        }catch(Exception){Invalidate();}
    }
}
