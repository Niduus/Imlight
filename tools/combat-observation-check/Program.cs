using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Imcodec.IO;
using Imcodec.ObjectProperty.TypeCache;
using Imlight.CoreLib.Game.Combat;
using Imlight.CoreLib.Shared.Behaviors;

// Run twice, in fresh processes: dotnet run --project tools/combat-observation-check
// and dotnet run --project tools/combat-observation-check -- --disabled.
// Real CoreLib/Imcodec fixture objects; no listener, server, game data, account or log needed.
// State transitions are controlled test inputs. We test the observation contract, not damage math.
var disabled = args is ["--disabled"];
var healthMode=args is ["--health"];
if (args.Length != 0 && !disabled && !healthMode) throw new ArgumentException("Expected no arguments, --disabled or --health.");
Environment.SetEnvironmentVariable("IMLIGHT_BMOBS2",healthMode?"1":null);
Environment.SetEnvironmentVariable("IMLIGHT_BMOBS1", disabled ? null : "1");

const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
var assembly = typeof(Imlight.CoreLib.Game.Combat.CombatResolver).Assembly;
var observer = assembly.GetType("Imlight.CoreLib.Game.Combat.CombatObservation", true);
var resolver = assembly.GetType("Imlight.CoreLib.Game.Combat.CombatActionResolver", true);
var duelType = assembly.GetType("Imlight.CoreLib.Game.Zone.Components.CombatDuelComponent", true);
var circleType = typeof(CombatDuelSubCircle);
int checks = 0;
void Check(bool ok, string label) {
    if (!ok) throw new InvalidOperationException("FAIL " + label);
    Console.WriteLine("PASS " + label); checks++;
}
object Call(string name, object instance, params object[] values) =>
    observer.GetMethod(name, Members).Invoke(instance, values);
void Set(System.Type type, object instance, string name, object value) =>
    type.GetProperty(name, Members).SetValue(instance, value);
SpellEffect Leaf(kSpellEffects kind = kSpellEffects.kModifyPips, int amount = -1, int act = 0) => new() {
    m_effectType = kind, m_effectParam = amount, m_spellTemplateID = 12345,
    m_disposition = kHangingDisposition.kBeneficial, m_sDamageType = new ByteString("Storm"), m_actNum = act,
};
(QueuedCombatAction Action, CombatAction Wire, CombatParticipant Caster, CombatParticipant Target, CombatDuelSubCircle[] Circles) Fixture(params SpellEffect[] effects) {
    var duel = RuntimeHelpers.GetUninitializedObject(duelType);
    var circles = new CombatDuelSubCircle[2];
    var participants = new CombatParticipant[2];
    for (int i = 0; i < circles.Length; i++) {
        var circle = (CombatDuelSubCircle)RuntimeHelpers.GetUninitializedObject(circleType);
        Set(circleType, circle, "SlotIndex", i);
        circleType.GetField("_duelActor", Members).SetValue(circle, duel);
        Set(circleType, circle, "ParticipantObject", new CoreObject());
        var participant = new CombatParticipant {
            m_pipCount = new PipCount { m_genericPips = 3, m_powerPips = 1 }, m_hangingEffects = [],
        };
        Set(circleType, circle, "CombatParticipant", participant);
        participants[i] = participant; circles[i] = circle;
    }
    Set(duelType, duel, "SubCircles", circles);
    var action = new QueuedCombatAction {
        SpellCaster = circles[0], Spell = new Spell { m_templateID = 12345 },
        SpellTemplate = new SpellTemplate { m_effects = [.. effects] },
    };
    return (action, new CombatAction { m_spellCaster = 0, m_spell = action.Spell }, participants[0], participants[1], circles);
}
object Begin(QueuedCombatAction action, bool paid = false) =>
    Call("TryBegin", null, action, 1234UL, 7, 2, paid);
string Finish(object observation, CombatAction action, string notes = "") =>
    (string)Call("BuildReceipt", observation, action, notes);
void Before(object observation, SpellEffect effect, params int[] path) =>
    Call("BeforeEffect", observation, path, effect);
void After(object observation) => Call("AfterEffect", observation);
JsonElement Parse(string json) {
    using var doc = JsonDocument.Parse(json);
    return doc.RootElement.Clone();
}
int Pip(JsonElement delta, string when, int index) =>
    delta.GetProperty(when).GetProperty("pips")[index].GetInt32();
int[] PathOf(JsonElement effect) =>
    effect.GetProperty("path").EnumerateArray().Select(p => p.GetInt32()).ToArray();

ServerWizGameStats Stats(int hp,int max){
    var stats=(ServerWizGameStats)RuntimeHelpers.GetUninitializedObject(typeof(ServerWizGameStats));
    stats.m_currentHitpoints=hp;stats.m_baseHitpoints=max;return stats;
}
if(healthMode){
    var dmg=Leaf(kSpellEffects.kDamage,400,1);var heal=Leaf(kSpellEffects.kHeal,200,2);
    var hit=Fixture(dmg,heal);
    Set(circleType,hit.Circles[0],"ParticipantGameStats",Stats(650,800));
    Set(circleType,hit.Circles[1],"ParticipantGameStats",Stats(80,80));
    var observe=Begin(hit.Action);
    using((IDisposable)Call("Activate",null,observe)){
        Before(observe,dmg,0);
        circleType.GetMethod("DamageParticipant",Members).Invoke(hit.Circles[1],[400]);
        After(observe);
        Before(observe,heal,1);
        circleType.GetMethod("HealParticipant",Members).Invoke(hit.Circles[0],[200]);
        After(observe);
    }
    var v2=Parse(Finish(observe,hit.Wire));
    var effects=v2.GetProperty("effects");
    var damageEvent=effects[0].GetProperty("healthEvents")[0];var healed=effects[1].GetProperty("healthEvents")[0];
    Check(v2.GetProperty("version").GetInt32()==2&&damageEvent.GetProperty("slot").GetInt32()==1&&damageEvent.GetProperty("kind").GetString()=="damage"&&
        damageEvent.GetProperty("amount").GetInt32()==400&&damageEvent.GetProperty("before").GetInt32()==80&&damageEvent.GetProperty("after").GetInt32()==0,
        "real creature DamageParticipant hook retains requested overkill and actual clamped HP");
    Check(healed.GetProperty("slot").GetInt32()==0&&healed.GetProperty("kind").GetString()=="heal"&&healed.GetProperty("amount").GetInt32()==200&&
        healed.GetProperty("before").GetInt32()==650&&healed.GetProperty("after").GetInt32()==800&&effects[2].GetProperty("healthEvents").GetArrayLength()==0,
        "real HealParticipant hook retains requested amount and actual capped HP, cost frame empty");
    return;
}
if(!disabled){
var removal=Leaf(kSpellEffects.kRemoveWard,1,0);
var removeFixture=Fixture(removal);
var oldestWard=Leaf(kSpellEffects.kModifyIncomingDamage,-50,0);
var latestWard=oldestWard with {m_enchantmentSpellTemplateID=79};
var stunWard=Leaf(kSpellEffects.kStunBlock,1,0);
removeFixture.Target.m_hangingEffects=[oldestWard,latestWard,stunWard];
var removeObservation=Begin(removeFixture.Action);
Check(removeObservation is not null,"actual explicit ward removal supported");
Before(removeObservation,removal,0);
var applicator=assembly.GetType("Imlight.CoreLib.Game.Combat.CombatEffectApplicator",true);
// A fixture-only empty timing table keeps the actual removal method independent of server data/config.
var timings=assembly.GetType("Imlight.CoreLib.Game.Spells.AnimationTimes",true);
timings.GetField("s_state",Members).SetValue(null,timings.GetField("s_empty",Members).GetValue(null));
applicator.GetMethod("ApplyRemoveWardEffect",Members).Invoke(null,[removal,new[]{removeFixture.Circles[1]}]);
After(removeObservation);
var removalReceipt=Parse(Finish(removeObservation,removeFixture.Wire));
var explicitWardDelta=removalReceipt.GetProperty("effects")[0].GetProperty("participants")[0];
var oldWards=explicitWardDelta.GetProperty("before").GetProperty("hanging");
var newWards=explicitWardDelta.GetProperty("after").GetProperty("hanging");
Check(newWards.GetArrayLength()==2&&oldWards[0].GetProperty("instance").GetUInt64()==newWards[0].GetProperty("instance").GetUInt64()&&oldWards[2].GetProperty("instance").GetUInt64()==newWards[1].GetProperty("instance").GetUInt64(),
    "real Pierce-like removal takes only newest exact ward; identical template sibling and stun block retained");
var protectedFixture=Fixture(removal);
protectedFixture.Target.m_hangingEffects=[latestWard with{m_protected=true}];
var protectionObservation=Begin(protectedFixture.Action);
Before(protectionObservation,removal,0);
protectedFixture.Target.m_hangingEffects[0]=protectedFixture.Target.m_hangingEffects[0] with {m_protected=false};
After(protectionObservation);
Check(protectedFixture.Target.m_hangingEffects.Count==1&&!protectedFixture.Target.m_hangingEffects[0].m_protected&&Finish(protectionObservation,protectedFixture.Wire) is null,
    "controlled protection replacement is correctly not misreported as a removed ward");
foreach(var (kind,hangingKind) in new[]{
    (kSpellEffects.kRemoveCharm,kSpellEffects.kModifyOutgoingDamage),
    (kSpellEffects.kRemoveOverTime,kSpellEffects.kDamageOverTime),
    (kSpellEffects.kRemoveAura,kSpellEffects.kModifyIncomingDamage)}){
    var root=Leaf(kind,1,0);var f=Fixture(root);
    f.Target.m_hangingEffects=[Leaf(hangingKind,30,0)];
    var ob=Begin(f.Action);Check(ob is not null,kind+" exact raw leaf admitted");
    Before(ob,root,0);f.Target.m_hangingEffects=[];After(ob);
    var observed=Parse(Finish(ob,f.Wire));
    Check(observed.GetProperty("effects")[0].GetProperty("participants")[0].GetProperty("after").GetProperty("hanging").GetArrayLength()==0,
        kind+" exact state delta retained (controlled input)");
}
}
var leaf = Leaf();
var fixture = Fixture(leaf);
var obs = Begin(fixture.Action);
if (disabled) {
    Check(obs is null, "default disabled: no observer created");
    return;
}
Check(obs is not null, "explicitly enabled: supported cast admitted");
Before(obs, leaf, 0);
fixture.Target.m_pipCount.m_genericPips = 2;
After(obs);
fixture.Caster.m_pipCount.m_genericPips = 1;
var receipt = Parse(Finish(obs, fixture.Wire));
using (var process = Process.GetCurrentProcess()) {
    Check(receipt.GetProperty("processId").GetInt32() == process.Id &&
        receipt.GetProperty("processStartUtcTicks").GetInt64() == process.StartTime.ToUniversalTime().Ticks,
        "receipt bound to exact producing process");
}
var frames = receipt.GetProperty("effects");
Check(frames.GetArrayLength() == 2 && frames[0].GetProperty("phase").GetString() == "effect" &&
      PathOf(frames[0]).SequenceEqual([0]) && Pip(frames[0].GetProperty("participants")[0], "before", 0) == 3 &&
      Pip(frames[0].GetProperty("participants")[0], "after", 0) == 2 &&
      frames[1].GetProperty("phase").GetString() == "cast-end" &&
      Pip(frames[1].GetProperty("participants")[0], "after", 0) == 1,
      "exact leaf pip delta and final caster cost");
Check(Finish(obs, fixture.Wire) is null, "complete receipt cannot be emitted twice");

var perPipDamage = Leaf(kSpellEffects.kDamagePerTotalPipPower, 80, 0);
var removePips = Leaf(kSpellEffects.kModifyPips, -3, 1);
fixture = Fixture(perPipDamage, removePips);
obs = Begin(fixture.Action);
Check(obs is not null, "Mana Burn authored damage-per-pip followed by removal admitted");
Before(obs, perPipDamage, 0); After(obs);
Before(obs, removePips, 1); fixture.Target.m_pipCount.m_genericPips = 0; After(obs);
frames = Parse(Finish(obs, fixture.Wire)).GetProperty("effects");
Check(frames.GetArrayLength()==3 && frames[0].GetProperty("kind").GetString()=="kDamagePerTotalPipPower"
    && frames[0].GetProperty("participants").GetArrayLength()==0
    && frames[1].GetProperty("kind").GetString()=="kModifyPips"
    && PathOf(frames[1]).SequenceEqual([1]) && Pip(frames[1].GetProperty("participants")[0],"after",0)==0,
    "Mana Burn retains actual pip-loss stage and damage-before-loss order");

foreach(var timeKind in new[]{kSpellEffects.kDamageOverTime,kSpellEffects.kHealOverTime,kSpellEffects.kDeferredDamage}){
    var initialHit=Leaf(kSpellEffects.kDamage,200,0);
    var duration=Leaf(timeKind,500,2);
    duration.m_numRounds=3;
    fixture=Fixture(initialHit,duration);obs=Begin(fixture.Action);
    Check(obs is not null,timeKind+" exact duration leaf admitted");
    Before(obs,initialHit,0);After(obs);Before(obs,duration,1);
    // The real applicator inserts a distinct effect per target; fixture emulates that
    // state transition, not the game's damage math or future rounds.
    fixture.Target.m_hangingEffects.Add(duration with{m_paramPerRound=167});
    After(obs);frames=Parse(Finish(obs,fixture.Wire)).GetProperty("effects");
    var added=frames[1].GetProperty("participants")[0].GetProperty("after").GetProperty("hanging")[0];
    Check(frames[1].GetProperty("act").GetInt32()==2&&PathOf(frames[1]).SequenceEqual([1])&&
        added.GetProperty("kind").GetString()==timeKind.ToString()&&added.GetProperty("rounds").GetInt32()==3&&
        added.GetProperty("instance").GetUInt64()>0,
        timeKind+" uses exact added instance and authored act; no future tick claim");
}
foreach(var hitKind in new[]{kSpellEffects.kStealHealth,kSpellEffects.kDivideDamage}){
    var hit=Leaf(hitKind,100,0);
    fixture=Fixture(hit);var used=Leaf(kSpellEffects.kModifyIncomingDamage,-50);
    fixture.Target.m_hangingEffects.Add(used);obs=Begin(fixture.Action);
    Before(obs,hit,0);fixture.Target.m_hangingEffects.Clear();After(obs);
    frames=Parse(Finish(obs,fixture.Wire)).GetProperty("effects");
    Check(frames[0].GetProperty("kind").GetString()==hitKind.ToString()&&
        frames[0].GetProperty("participants")[0].GetProperty("after").GetProperty("hanging").GetArrayLength()==0,
        hitKind+" actual incoming ring removal retained without guessing damage");
}
var stun=Leaf(kSpellEffects.kStun,1,2);
fixture=Fixture(stun);
var oldBlock=Leaf(kSpellEffects.kStunBlock,1);
fixture.Caster.m_hangingEffects.Add(oldBlock);obs=Begin(fixture.Action);
Before(obs,stun,0);fixture.Caster.m_hangingEffects.Clear();fixture.Target.m_hangingEffects.Add(Leaf(kSpellEffects.kStunBlock,1));After(obs);
frames=Parse(Finish(obs,fixture.Wire)).GetProperty("effects");
Check(frames[0].GetProperty("participants").GetArrayLength()==2&&frames[0].GetProperty("kind").GetString()=="kStun",
    "actual multi-target stun can consume and create distinct blocks on disjoint slots");
fixture=Fixture(stun);fixture.Target.m_hangingEffects.Add(oldBlock);obs=Begin(fixture.Action);
Before(obs,stun,0);fixture.Target.m_hangingEffects.Clear();fixture.Target.m_hangingEffects.Add(Leaf(kSpellEffects.kStunBlock,1));After(obs);
Check(Finish(obs,fixture.Wire) is null,"same-slot stun block replacement is not asserted");
var directBlock=Leaf(kSpellEffects.kStunBlock,1);
fixture=Fixture(directBlock);obs=Begin(fixture.Action);Before(obs,directBlock,0);fixture.Target.m_hangingEffects.Add(directBlock with{});After(obs);
Check(Finish(obs,fixture.Wire) is not null,"direct stun-block addition admitted");
var damage = Leaf(kSpellEffects.kDamage);
fixture = Fixture(damage);
var ward1 = Leaf(kSpellEffects.kModifyIncomingDamage, -70);
var ward2 = Leaf(kSpellEffects.kModifyIncomingDamage, -70);
ward2.m_enchantmentSpellTemplateID = 86;
fixture.Target.m_hangingEffects.Add(ward1); fixture.Target.m_hangingEffects.Add(ward2);
obs = Begin(fixture.Action); Before(obs, damage, 0);
fixture.Target.m_hangingEffects.RemoveAt(0); After(obs);
var wardDelta = Parse(Finish(obs, fixture.Wire)).GetProperty("effects")[0].GetProperty("participants")[0];
var wardsBefore = wardDelta.GetProperty("before").GetProperty("hanging");
var wardsAfter = wardDelta.GetProperty("after").GetProperty("hanging");
Check(wardsBefore[0].GetProperty("instance").GetUInt64() != wardsBefore[1].GetProperty("instance").GetUInt64() &&
      wardsAfter[0].GetProperty("instance").GetUInt64() == wardsBefore[1].GetProperty("instance").GetUInt64() &&
      wardsAfter[0].GetProperty("enchantment").GetUInt32() == 86,
      "exact same-template ward instance removed; sibling retained");

var a = Leaf(kSpellEffects.kModifyPips, -1, 2);
var b = Leaf(kSpellEffects.kModifyPowerPips, -1, 5);
var list = new EffectListSpellEffect { m_effectList = [a, b] };
var random = new RandomSpellEffect { m_effectList = [list] };
fixture = Fixture(random); obs = Begin(fixture.Action);
using ((IDisposable)Call("Activate", null, obs)) {
    using ((IDisposable)Call("EnterRoot", null, 0)) {
        var stack = new CombatEffectStack();
        var chosen = resolver.GetMethod("ChooseRandomEffect", Members).Invoke(null, [random, stack]);
        Check(ReferenceEquals(chosen, list), "real random chooser selected authored list");
        using ((IDisposable)Call("EnterChosenChild", null)) {
            using ((IDisposable)Call("EnterChild", null, 0)) {
                Call("ObserveBeforeLeaf", null, a); fixture.Target.m_pipCount.m_genericPips = 2; Call("ObserveAfterLeaf", null);
            }
            using ((IDisposable)Call("EnterChild", null, 1)) {
                Call("ObserveBeforeLeaf", null, b); fixture.Target.m_pipCount.m_powerPips = 0; Call("ObserveAfterLeaf", null);
            }
        }
    }
}
frames = Parse(Finish(obs, fixture.Wire)).GetProperty("effects");
Check(frames.GetArrayLength() == 3 && PathOf(frames[0]).SequenceEqual([0, 0, 0]) &&
      PathOf(frames[1]).SequenceEqual([0, 0, 1]) && frames[0].GetProperty("act").GetInt32() == 2 &&
      frames[1].GetProperty("act").GetInt32() == 5 && Pip(frames[1].GetProperty("participants")[0], "after", 1) == 0,
      "nested actual chooser/list paths, authored acts and exact observed pips");
fixture = Fixture(random); obs = Begin(fixture.Action);
Before(obs, b, 0, 0, 1); After(obs);
Check(Finish(obs, fixture.Wire) is null, "skipped list child rejected");
fixture = Fixture(random); obs = Begin(fixture.Action);
Before(obs, b, 0, 0, 0); After(obs);
Check(Finish(obs, fixture.Wire) is null, "wrong raw leaf identity rejected");

a = Leaf(); a.m_pipNum = 1;
b = Leaf(); b.m_pipNum = 3;
var c = Leaf(); c.m_pipNum = 5;
var variable = new VariableSpellEffect { m_effectList = [c, a, b] };
fixture = Fixture(variable); obs = Begin(fixture.Action);
using ((IDisposable)Call("Activate", null, obs)) {
    using ((IDisposable)Call("EnterRoot", null, 0)) {
        var chosen = resolver.GetMethod("ChooseVariableEffect", Members).Invoke(null, [variable, 4, new CombatEffectStack()]);
        Check(ReferenceEquals(chosen, b), "real variable chooser selected affordable unordered tier");
        using ((IDisposable)Call("EnterChosenChild", null)) {
            Call("ObserveBeforeLeaf", null, b); fixture.Target.m_pipCount.m_genericPips = 1; Call("ObserveAfterLeaf", null);
        }
    }
}
frames = Parse(Finish(obs, fixture.Wire)).GetProperty("effects");
Check(PathOf(frames[0]).SequenceEqual([0, 2]), "actual selected variable child index, not pip total");

var conditional = new ConditionalSpellEffect {
    m_effectTarget = kEffectTarget.kSelf, m_elements = [new ConditionalSpellElement { m_pEffect = a }, new ConditionalSpellElement { m_pEffect = b }],
};
fixture = Fixture(conditional); obs = Begin(fixture.Action);
Before(obs, a, 0, 0); fixture.Caster.m_pipCount.m_genericPips = 2; After(obs);
Check(PathOf(Parse(Finish(obs, fixture.Wire)).GetProperty("effects")[0]).SequenceEqual([0, 0]), "single-target conditional raw path");
conditional.m_effectTarget = kEffectTarget.kFriendlyTeam;
Check(Begin(Fixture(conditional).Action) is null, "repeated target conditional excluded");
Check(Begin(Fixture(new RandomPerTargetSpellEffect { m_effectList = [a] }).Action) is null, "per-target random excluded");
Check(Begin(Fixture(new RandomSpellEffect { m_effectList = [a, Leaf(kSpellEffects.kPolymorph)] }).Action) is null,
      "unsupported possible branch excluded");
Check(Begin(Fixture(new EffectListSpellEffect { m_effectList = [a, a] }).Action) is null,
      "duplicate child identity excluded");

fixture = Fixture(damage);
obs = Begin(fixture.Action); Before(obs, damage, 0);
Call("Invalidate", obs); After(obs);
Check(Finish(obs, fixture.Wire) is null, "failed effect suppresses receipt");
fixture = Fixture(damage);
obs = Begin(fixture.Action); fixture.Target.m_pipCount.m_genericPips = 1;
Before(obs, damage, 0); After(obs);
Check(Finish(obs, fixture.Wire) is null, "unobserved intervening mutation suppresses receipt");
fixture.Action.ShownTemplateId = 999;
Check(Begin(fixture.Action) is null && Begin(Fixture(damage).Action, true) is null, "alias and already-paid action excluded");

fixture = Fixture(leaf); obs = Begin(fixture.Action);
using ((IDisposable)Call("Activate", null, obs)) {
    using ((IDisposable)Call("EnterRoot", null, 0)) {
        using ((IDisposable)Call("Activate", null, (object)null)) {
            Check(!(bool)observer.GetProperty("Active", Members).GetValue(null), "unsupported nested cast suspends outer observer");
        }
        Check((bool)observer.GetProperty("Active", Members).GetValue(null), "outer observer restored");
        Call("ObserveBeforeLeaf", null, leaf); fixture.Target.m_pipCount.m_genericPips = 2; Call("ObserveAfterLeaf", null);
    }
}
Check(Finish(obs, fixture.Wire) is not null && !(bool)observer.GetProperty("Active", Members).GetValue(null),
      "outer cast and activation scope close correctly");
Console.WriteLine(checks + " checks passed");
