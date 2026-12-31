using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Imcodec.IO;
using Imcodec.ObjectProperty.TypeCache;
using Imlight.CoreLib.Game.Combat;
using Imlight.CoreLib.Shared.Behaviors;
using Imlight.Common;
using CombatResolver=Imlight.CoreLib.Game.Combat.CombatResolver;

// Fresh process per mode. Real resolver and damage/healing methods, no server or account data.
var disabled=args is ["--disabled"];
var v1=args is ["--v1-only"];
if(args.Length!=0&&!disabled&&!v1)throw new ArgumentException("Expected --disabled or --v1-only");
Environment.SetEnvironmentVariable("IMLIGHT_BMOBS1",disabled?null:"1");
Environment.SetEnvironmentVariable("IMLIGHT_BMOBS2",disabled||v1?null:"1");
const BindingFlags M=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance|BindingFlags.Static;
var assembly=typeof(CombatResolver).Assembly;
var observer=assembly.GetType("Imlight.CoreLib.Game.Combat.CombatObservation",true)!;
var circleType=typeof(CombatDuelSubCircle);
var duelType=assembly.GetType("Imlight.CoreLib.Game.Zone.Components.CombatDuelComponent",true)!;
int checks=0;
void Check(bool pass,string msg){if(!pass)throw new InvalidOperationException("FAIL "+msg);Console.WriteLine("PASS "+msg);checks++;}
object Call(string name,params object[] values)=>observer.GetMethod(name,M)!.Invoke(null,values);
object InstanceCall(string name,object owner,params object[] values)=>observer.GetMethod(name,M)!.Invoke(owner,values);
void Set(System.Type type,object obj,string key,object value)=>type.GetProperty(key,M)!.SetValue(obj,value);
JsonElement Parse(string json){using var doc=JsonDocument.Parse(json);return doc.RootElement.Clone();}
int I(JsonElement e,string k)=>e.GetProperty(k).GetInt32();
string S(JsonElement e,string k)=>e.GetProperty(k).GetString();
SpellEffect Effect(kSpellEffects kind,int per,int rounds,uint spell=12345,kHangingDisposition disposition=kHangingDisposition.kHarmful)=>new(){
 m_effectType=kind,m_effectParam=per,m_paramPerRound=per,m_numRounds=rounds,m_spellTemplateID=spell,m_sDamageType=new ByteString("Storm"),m_disposition=disposition};
(CombatResolver Resolver,CombatDuelSubCircle Circle,CombatParticipant Participant,ServerWizGameStats Stats) Fixture(int hp,int max,params SpellEffect[] effects){
 var circle=(CombatDuelSubCircle)RuntimeHelpers.GetUninitializedObject(circleType);
 var duelActor=RuntimeHelpers.GetUninitializedObject(duelType);
 Set(circleType,circle,"SlotIndex",3);circleType.GetField("_duelActor",M)!.SetValue(circle,duelActor);
 Set(circleType,circle,"ParticipantObject",new CoreObject());
 var participant=new CombatParticipant{m_pipCount=new PipCount{m_genericPips=1},m_hangingEffects=[..effects]};
 Set(circleType,circle,"CombatParticipant",participant);
 var stats=(ServerWizGameStats)RuntimeHelpers.GetUninitializedObject(typeof(ServerWizGameStats));stats.m_currentHitpoints=hp;stats.m_baseHitpoints=max;
 Set(circleType,circle,"ParticipantGameStats",stats);Set(duelType,duelActor,"SubCircles",new[]{circle});
 return(new CombatResolver(new Duel(),[circle]),circle,participant,stats);
}
// Synthetic isolated INI solely for existing timing access on a lethal tick.
var config=Path.GetTempFileName();File.WriteAllText(config,"[Battle]\nFastAnimationTiming=true\n");ConfigurationManager.Initialize(config);
var timings=assembly.GetType("Imlight.CoreLib.Game.Spells.AnimationTimes",true)!;
timings.GetField("s_state",M)!.SetValue(null,timings.GetField("s_empty",M)!.GetValue(null));
object Begin(CombatDuelSubCircle c)=>Call("TryBeginPeriodic",c,445UL,7);
void Invoke(CombatResolver resolver,CombatDuelSubCircle circle,object batch){using((IDisposable)Call("ActivatePeriodic",batch))typeof(CombatResolver).GetMethod("InvokeOverTimeEffects",M)!.Invoke(resolver,[circle]);}
CombatActionListObj Bind(object batch,CombatAction action){var list=new CombatActionListObj{m_actionList=[]};using((IDisposable)Call("BindPeriodicAction",batch,list))list.m_actionList.Add(action);return list;}
string[] Finish(CombatActionListObj list)=>(string[])Call("BuildPeriodicReceipts",list);
CombatAction Wire(uint spell=0,int owner=3)=>new(){m_spellCaster=owner,m_spell=spell==0?null:new Spell{m_templateID=spell},m_spellHits=(char)0};
if(disabled||v1){var f=Fixture(500,1000,Effect(kSpellEffects.kDamageOverTime,100,1));Check(Begin(f.Circle)==null,"periodic producer disabled unless both existing opt-in flags enabled");Invoke(f.Resolver,f.Circle,null);Check(f.Stats.m_currentHitpoints==400&&f.Participant.m_hangingEffects.Count==0,"disabled observation does not alter actual tick gameplay");File.Delete(config);return;}
var dot=Effect(kSpellEffects.kDamageOverTime,200,2);var hot=Effect(kSpellEffects.kHealOverTime,500,1,23456,kHangingDisposition.kBeneficial);
var wait=Effect(kSpellEffects.kDeferredDamage,999,2,34567);
var shield=Effect(kSpellEffects.kModifyIncomingDamage,-50,1,45678,kHangingDisposition.kBeneficial);
var cap=Effect(kSpellEffects.kMaximumIncomingDamage,80,1,56789);
var a=Fixture(800,1000,dot,hot,wait,shield,cap);
// Obtain the same instance identifier from existing v2 cast state capture, then tick it.
var made=new QueuedCombatAction{SpellCaster=a.Circle,Spell=new Spell{m_templateID=999},SpellTemplate=new SpellTemplate{m_effects=[Effect(kSpellEffects.kModifyPips,1,1,999,kHangingDisposition.kBeneficial)]}};
var existing=Call("TryBegin",made,445UL,6,0,false);InstanceCall("BeforeEffect",existing,new[]{0},made.SpellTemplate.m_effects[0]);
a.Participant.m_pipCount.m_genericPips=2;InstanceCall("AfterEffect",existing);
var old=Parse((string)InstanceCall("BuildReceipt",existing,Wire(999),""));var stable=old.GetProperty("effects")[0].GetProperty("participants")[0].GetProperty("before").GetProperty("hanging")[0].GetProperty("instance").GetUInt64();
var batch=Begin(a.Circle);Check(batch!=null,"periodic batch admitted with both flags independently of successful cast");Invoke(a.Resolver,a.Circle,batch);
var list=Bind(batch,Wire());list.m_actionList.Insert(0,Wire(100,9));var receipts=Finish(list);Check(receipts.Length==1&&Finish(list).Length==0,"same bound own-turn object publishes exactly once after inserted announcement");
var receipt=Parse(receipts[0]);var ticks=receipt.GetProperty("ticks");
Check(I(receipt,"version")==1&&receipt.GetProperty("duel").GetUInt64()==445&&I(receipt,"round")==7&&I(receipt,"ordinal")==1&&I(receipt,"holder")==3&&I(receipt,"spell")==0&&receipt.GetProperty("complete").GetBoolean(),"pass receipt binds final raw action ordinal and holder, not prior spell caster");
Check(receipt.GetProperty("processId").GetInt32()>0&&receipt.GetProperty("processStartUtcTicks").GetInt64()>0&&receipt.GetProperty("session").GetGuid()!=Guid.Empty,"same process/session identity is present");
Check(ticks.GetArrayLength()==2&&I(ticks[0],"sequence")==0&&I(ticks[1],"sequence")==1,"actual ordered damage and heal ticks; nonterminal bomb countdown silent");
Check(ticks[0].GetProperty("instance").GetUInt64()==stable&&S(ticks[0],"kind")=="kDamageOverTime"&&I(ticks[0],"rawAmount")==200&&I(ticks[0],"amount")==80&&I(ticks[0],"before")==800&&I(ticks[0],"after")==720&&I(ticks[0],"roundsBefore")==2&&I(ticks[0],"roundsAfter")==1&&!ticks[0].GetProperty("removed").GetBoolean(),"real ward/cap damage keeps raw, requested and clamped HP distinct with stable v2 instance identity");
Check(S(ticks[1],"kind")=="kHealOverTime"&&I(ticks[1],"amount")==500&&I(ticks[1],"before")==720&&I(ticks[1],"after")==1000&&ticks[1].GetProperty("removed").GetBoolean()&&a.Stats.m_currentHitpoints==1000&&wait.m_numRounds==1,"real overheal clamp and exact terminal removal");
var lethal=Effect(kSpellEffects.kDamageOverTime,400,1);var skipped=Effect(kSpellEffects.kHealOverTime,500,1,23456,kHangingDisposition.kBeneficial);var l=Fixture(80,1000,lethal,skipped);var lb=Begin(l.Circle);Invoke(l.Resolver,l.Circle,lb);var lr=Parse(Finish(Bind(lb,Wire(678)))[0]);var lt=lr.GetProperty("ticks");
Check(I(lr,"spell")==678&&lt.GetArrayLength()==1&&I(lt[0],"amount")==400&&I(lt[0],"before")==80&&I(lt[0],"after")==0&&l.Participant.m_hangingEffects.Count==0,"fizzle receipt independent, actual overkill clamped; post-lethal HOT removal emits no tick");
var bomb=Effect(kSpellEffects.kDeferredDamage,123,1);var b=Fixture(700,1000,bomb);var bb=Begin(b.Circle);Invoke(b.Resolver,b.Circle,bb);var bt=Parse(Finish(Bind(bb,Wire()))[0]).GetProperty("ticks");Check(bt.GetArrayLength()==1&&S(bt[0],"kind")=="kDeferredDamage"&&I(bt[0],"after")==577,"terminal deferred bomb has one exact tick");
object NewObserved(){var f=Fixture(800,1000,Effect(kSpellEffects.kDamageOverTime,30,1));var ob=Begin(f.Circle);Invoke(f.Resolver,f.Circle,ob);return ob;}
Check(Finish(Bind(NewObserved(),Wire(1,4))).Length==0,"wrong holder wire action fails closed");
var dupe=Bind(NewObserved(),Wire());dupe.m_actionList.Add(dupe.m_actionList[0]);Check(Finish(dupe).Length==0,"duplicated exact action reference fails closed");
var ambiguous=NewObserved();var many=new CombatActionListObj{m_actionList=[]};using((IDisposable)Call("BindPeriodicAction",ambiguous,many)){many.m_actionList.Add(Wire());many.m_actionList.Add(Wire());}Check(Finish(many).Length==0,"multiple possible own-turn actions fail closed before later insertions");
var changed=Bind(NewObserved(),Wire());changed.m_actionList[0]=Wire();Check(Finish(changed).Length==0,"same-value replacement with unprovable identity fails closed");
var absent=NewObserved();var empty=new CombatActionListObj{m_actionList=[]};using((IDisposable)Call("BindPeriodicAction",absent,empty)){}Check(Finish(empty).Length==0,"missing own-turn action fails closed");
var bad=Fixture(700,1000,Effect(kSpellEffects.kDamageOverTime,50,1));var badBatch=Begin(bad.Circle);using((IDisposable)Call("ActivatePeriodic",badBatch)){var e=bad.Participant.m_hangingEffects[0];Call("BeginPeriodicTick",bad.Circle,e);Call("RecordPeriodicHealth",bad.Circle,e,20,700,100);Call("FinishPeriodicTick",bad.Circle,e);}Check(Finish(Bind(badBatch,Wire())).Length==0,"impossible requested versus HP delta fails closed");
var same=Effect(kSpellEffects.kDamageOverTime,30,1);var twins=Fixture(700,1000,same,same with{});var tb=Begin(twins.Circle);Invoke(twins.Resolver,twins.Circle,tb);var tt=Parse(Finish(Bind(tb,Wire()))[0]).GetProperty("ticks");Check(tt.GetArrayLength()==2&&tt[0].GetProperty("instance").GetUInt64()!=tt[1].GetProperty("instance").GetUInt64(),"identical spell siblings retain separate actual instance IDs");
File.Delete(config);Console.WriteLine($"{checks} periodic observation controls passed");

