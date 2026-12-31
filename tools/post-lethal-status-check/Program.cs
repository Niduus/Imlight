using System.Reflection;
using System.Runtime.CompilerServices;
using Imcodec.IO;
using Imcodec.ObjectProperty.TypeCache;
using Imlight.CoreLib.Game.Combat;
using Imlight.CoreLib.Shared.Behaviors;

// No server, network, game data, database or real duel is started. The same checked-in
// resolver/applicator methods run on isolated participants constructed in memory.
var ini = Path.GetTempFileName();
try { Imlight.Common.ConfigurationManager.Initialize(ini); } finally { File.Delete(ini); }

const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
var assembly = typeof(CombatDuelSubCircle).Assembly;
var circleType = typeof(CombatDuelSubCircle);
var duelType = assembly.GetType("Imlight.CoreLib.Game.Zone.Components.CombatDuelComponent", true);
var applicator = assembly.GetType("Imlight.CoreLib.Game.Combat.CombatEffectApplicator", true);
var resolver = assembly.GetType("Imlight.CoreLib.Game.Combat.CombatActionResolver", true);
var castType = resolver.GetNestedType("Cast", Members);
var requires = applicator.GetMethod("RequiresLivingStatusTarget", Members);
var applyHanging = applicator.GetMethod("ApplyHangingEffect", Members);
var applyPlain = resolver.GetMethod("ApplyPlain", Members);
var timing = assembly.GetType("Imlight.CoreLib.Game.Spells.AnimationTimes", true);
timing.GetField("s_state", Members).SetValue(null, timing.GetField("s_empty", Members).GetValue(null));
int passed = 0;

void Check(bool condition, string label) {
    if (!condition) throw new InvalidOperationException("FAIL " + label);
    Console.WriteLine("PASS " + label);
    passed++;
}

SpellEffect Effect(kSpellEffects kind, kEffectTarget target = kEffectTarget.kEnemySingle) => new() {
    m_effectType = kind, m_effectTarget = target, m_effectParam = 30,
    m_spellTemplateID = 12345, m_disposition = kHangingDisposition.kHarmful,
    m_sDamageType = new ByteString("Storm"), m_actNum = 1,
};

Fixture MakeFixture() {
    var duel = RuntimeHelpers.GetUninitializedObject(duelType);
    var circles = new CombatDuelSubCircle[3];
    var stats = new ServerWizGameStats[3];
    var participants = new CombatParticipant[3];
    for (int i = 0; i < circles.Length; i++) {
        var circle = (CombatDuelSubCircle)RuntimeHelpers.GetUninitializedObject(circleType);
        circleType.GetProperty("SlotIndex", Members).SetValue(circle, i);
        var slotType = circleType.GetProperty("SlotType", Members);
        slotType.SetValue(circle, Enum.Parse(slotType.PropertyType, i == 0 ? "Player" : "Creature"));
        circleType.GetField("_duelActor", Members).SetValue(circle, duel);
        circleType.GetProperty("ParticipantObject", Members).SetValue(circle, new CoreObject());
        var participant = new CombatParticipant { m_hangingEffects = [] };
        circleType.GetProperty("CombatParticipant", Members).SetValue(circle, participant);
        var stat = (ServerWizGameStats)RuntimeHelpers.GetUninitializedObject(typeof(ServerWizGameStats));
        stat.m_currentHitpoints = 100;
        circleType.GetProperty("ParticipantGameStats", Members).SetValue(circle, stat);
        circleType.GetProperty("AddedToDuel", Members).SetValue(circle, true);
        circles[i] = circle;
        stats[i] = stat;
        participants[i] = participant;
    }
    duelType.GetProperty("SubCircles", Members).SetValue(duel, circles);
    var action = new QueuedCombatAction {
        SpellCaster = circles[0], SelectedTarget = circles[1],
        Spell = new Spell { m_templateID = 12345 }, SpellTemplate = new SpellTemplate(),
    };
    var wire = new CombatAction { m_spellCaster = 0, m_spell = action.Spell, m_targetSubcircleList = [] };
    var cast = Activator.CreateInstance(castType, true);
    castType.GetField("Action", Members).SetValue(cast, action);
    castType.GetField("CombatAction", Members).SetValue(cast, wire);
    castType.GetField("Worth", Members).SetValue(cast, true);
    return new(circles, stats, participants, cast, wire);
}

IList<string> Notes(Fixture f) => (IList<string>)castType.GetField("Notes", Members).GetValue(f.Cast);
IList<SpellEffect> Used(Fixture f) => (IList<SpellEffect>)castType.GetField("UsedCharms", Members).GetValue(f.Cast);
float CinematicTime(Fixture f) => (float)castType.GetField("CinematicTime", Members).GetValue(f.Cast);
void Plain(SpellEffect effect, Fixture f, CombatDuelSubCircle only = null)
    => applyPlain.Invoke(null, [effect, f.Cast, f.Circles[1], only]);
void Hanging(SpellEffect effect, params CombatDuelSubCircle[] circles)
    => applyHanging.Invoke(null, [effect, circles, 12345u]);

foreach (var kind in new[] { kSpellEffects.kModifyIncomingDamage, kSpellEffects.kModifyOutgoingDamage,
         kSpellEffects.kDamageOverTime, kSpellEffects.kDeferredDamage, kSpellEffects.kHealOverTime, kSpellEffects.kStun }) {
    Check((bool)requires.Invoke(null, [kind]), $"{kind} requires a living status recipient");
}
foreach (var kind in new[] { kSpellEffects.kHeal, kSpellEffects.kHealPercent, kSpellEffects.kAfterlife,
         kSpellEffects.kDamage, kSpellEffects.kStealHealth }) {
    Check(!(bool)requires.Invoke(null, [kind]), $"{kind} retains separate non-status semantics");
}

var trap = Effect(kSpellEffects.kModifyIncomingDamage);
var f = MakeFixture();
f.Stats[1].m_currentHitpoints = 0;
Hanging(trap, f.Circles[1], f.Circles[2]);
Check(f.Participants[1].m_hangingEffects.Count == 0 && f.Participants[2].m_hangingEffects.Count == 1,
    "hanging status skips defeated participant but applies to surviving participant");
f.Stats[1].m_currentHitpoints = 30;
Hanging(trap, f.Circles[1]);
Check(f.Participants[1].m_hangingEffects.Count == 1, "revived participant can receive a later status");
f = MakeFixture();
f.Stats[1].m_currentHitpoints = 0;
f.Participants[1].m_hangingEffects = null;
Hanging(trap, f.Circles[1]);
Check(f.Participants[1].m_hangingEffects is null, "defeated guard does not initialize absent hanging list");

f = MakeFixture();
f.Stats[1].m_currentHitpoints = 0;
Plain(trap, f);
Check(f.Wire.m_targetSubcircleList.Count == 0 && f.Participants[1].m_hangingEffects.Count == 0 &&
    Notes(f).Count == 0 && Used(f).Count == 0 && CinematicTime(f) == 0,
    "post-lethal direct trap is an expected no-op before target announcement, charm consumption or timing");

f = MakeFixture();
f.Stats[1].m_currentHitpoints = f.Stats[2].m_currentHitpoints = 0;
f.Wire.m_targetSubcircleList.Add(1);
var teamTrap = Effect(kSpellEffects.kModifyIncomingDamage, kEffectTarget.kEnemyTeam);
Plain(teamTrap, f);
Check(f.Wire.m_targetSubcircleList.SequenceEqual(new[] { 1 }) && Notes(f).Count == 0 &&
    f.Participants[1].m_hangingEffects.Count == 0 && f.Participants[2].m_hangingEffects.Count == 0,
    "defeated previously addressed enemy team is expected no-op");
f = MakeFixture();
f.Stats[1].m_currentHitpoints = f.Stats[2].m_currentHitpoints = 0;
f.Wire.m_targetSubcircleList.Add(0);
Plain(teamTrap, f);
Check(Notes(f).Count == 1, "unrelated prior caster slot does not hide missing-target diagnostic");
f = MakeFixture();
f.Stats[1].m_currentHitpoints = f.Stats[2].m_currentHitpoints = 0;
f.Wire.m_targetSubcircleList.Add(1);
Plain(teamTrap, f, f.Circles[2]);
Check(Notes(f).Count == 1, "conditional team restriction does not suppress unrelated defeated-slot diagnostic");

foreach (var kind in new[] { kSpellEffects.kDamageOverTime, kSpellEffects.kDeferredDamage, kSpellEffects.kHealOverTime, kSpellEffects.kStun }) {
    f = MakeFixture();
    f.Stats[1].m_currentHitpoints = 0;
    Plain(Effect(kind), f);
    Check(f.Wire.m_targetSubcircleList.Count == 0 && f.Participants[1].m_hangingEffects.Count == 0 &&
        f.Participants[1].m_stunned == 0 && Notes(f).Count == 0 && Used(f).Count == 0 && CinematicTime(f) == 0,
        $"post-lethal {kind} is a no-op before side effects");
}
f = MakeFixture();
f.Stats[1].m_currentHitpoints = 0;
Hanging(Effect(kSpellEffects.kModifyOutgoingDamage, kEffectTarget.kSelf), f.Circles[0]);
Check(f.Participants[0].m_hangingEffects.Count == 1 && f.Participants[1].m_hangingEffects.Count == 0,
    "living caster self buff remains possible despite defeated enemy");
Console.WriteLine($"{passed} post-lethal status checks passed.");

sealed record Fixture(CombatDuelSubCircle[] Circles, ServerWizGameStats[] Stats,
    CombatParticipant[] Participants, object Cast, CombatAction Wire);
