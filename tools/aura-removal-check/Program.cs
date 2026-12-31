using System.Reflection;
using System.Runtime.CompilerServices;
using Imcodec.ObjectProperty.TypeCache;
using Imlight.CoreLib.Game.Combat;

// Isolated empty config for CombatResolver defaults, not the real server configuration.
var ini = Path.GetTempFileName();
try { Imlight.Common.ConfigurationManager.Initialize(ini); } finally { File.Delete(ini); }

const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
var assembly = typeof(Imlight.CoreLib.Game.Combat.CombatResolver).Assembly;
var applicator = assembly.GetType("Imlight.CoreLib.Game.Combat.CombatEffectApplicator", true);
var remove = applicator.GetMethod("ApplyRemoveAuraEffect", Members);
var timing = assembly.GetType("Imlight.CoreLib.Game.Spells.AnimationTimes", true);
timing.GetField("s_state", Members).SetValue(null, timing.GetField("s_empty", Members).GetValue(null));
var charms = assembly.GetType("Imlight.CoreLib.Game.Combat.CombatCharms", true);
var markSource = charms.GetMethod("MarkSource", Members);
int passed = 0;

void Check(bool condition, string label) {
    if (!condition) throw new InvalidOperationException("FAIL " + label);
    Console.WriteLine("PASS " + label);
    passed++;
}

SpellEffect Aura(kSpellEffects kind, uint spell = 588677141, int amount = 15) => new() {
    m_effectType = kind, m_spellTemplateID = spell, m_effectParam = amount,
    m_numRounds = 4, m_disposition = kHangingDisposition.kBoth,
};

CombatDuelSubCircle Circle(params SpellEffect[] effects) {
    var circle = (CombatDuelSubCircle)RuntimeHelpers.GetUninitializedObject(typeof(CombatDuelSubCircle));
    typeof(CombatDuelSubCircle).GetProperty("CombatParticipant", Members).SetValue(circle,
        new CombatParticipant { m_hangingEffects = [.. effects] });
    return circle;
}

float Remove(int count, bool bypass, params CombatDuelSubCircle[] circles) =>
    (float)remove.Invoke(null, [new SpellEffect {
        m_effectType = kSpellEffects.kRemoveAura, m_effectParam = count,
        m_disposition = kHangingDisposition.kBoth, m_bypassProtection = bypass,
    }, circles]);

CombatParticipant Participant(CombatDuelSubCircle circle) => (CombatParticipant)typeof(CombatDuelSubCircle).GetProperty("CombatParticipant", Members).GetValue(circle);

bool Remains(CombatDuelSubCircle circle, params SpellEffect[] expected) =>
    Participant(circle).m_hangingEffects.Count == expected.Length &&
    expected.All(e => Participant(circle).m_hangingEffects.Any(x => ReferenceEquals(x, e)));

var accuracy = Aura(kSpellEffects.kModifyAccuracy);
var pierce = Aura(kSpellEffects.kModifyOutgoingArmorPiercing);
var ward = Aura(kSpellEffects.kModifyIncomingDamage) with { m_numRounds = 0 };
var dot = Aura(kSpellEffects.kDamageOverTime);
var pact = Aura(kSpellEffects.kShadowPact);
var target = Circle(ward, accuracy, dot, pierce, pact);
Check(Remove(1, false, target) == 1 && Remains(target, ward, dot, pact),
    "Supernova removes both Infallible components, not one, with one consume interval; non-auras stay");

var old = Aura(kSpellEffects.kModifyOutgoingDamage, 100);
target = Circle(old, accuracy, pierce);
Check(Remove(1, false, target) == 1 && Remains(target, old), "newest aura only");
target = Circle(old, accuracy, pierce);
Check(Remove(2, false, target) == 2 && Remains(target), "count is number of auras, not number of stat effects");
target = Circle(old, accuracy, pierce, dot, pact);
Check(Remove(-1, false, target) == 2 && Remains(target, dot, pact), "remove all still excludes timed non-auras");
var anonymous1 = Aura(kSpellEffects.kModifyAccuracy, 0);
var anonymous2 = Aura(kSpellEffects.kModifyOutgoingArmorPiercing, 0);
target = Circle(anonymous1, anonymous2);
Check(Remove(1, false, target) == 1 && Remains(target, anonymous1), "unknown template IDs never guessed to be a group");
var enchanted = accuracy with { m_enchantmentSpellTemplateID = 42 };
target = Circle(enchanted, accuracy, pierce);
Check(Remove(1, false, target) == 1 && Remains(target, enchanted), "different enchantment identity stays");
var item = accuracy with {};
markSource.Invoke(null, [item, 2]);
target = Circle(item, accuracy, pierce);
Check(Remove(1, false, target) == 1 && Remains(target, item), "different card source identity stays");
var protectedPierce = pierce with { m_protected = true };
target = Circle(accuracy, protectedPierce);
Check(Remove(1, false, target) == 0 && Participant(target).m_hangingEffects.Count == 2 &&
      !Participant(target).m_hangingEffects.Any(e => e.m_protected), "protection preserves entire aura without partial removal");
Check(Remove(1, false, target) == 1 && Remains(target), "subsequent removal consumes the whole unprotected aura");
target = Circle(accuracy, protectedPierce);
Check(Remove(1, true, target) == 1 && Remains(target), "bypass protection removes whole aura");
var second = Circle(accuracy, pierce);
target = Circle(accuracy, pierce);
Check(Remove(1, false, target, second, null) == 2 && Remains(target) && Remains(second), "targets independent, null safe");
Console.WriteLine($"{passed} aura removal checks passed.");
