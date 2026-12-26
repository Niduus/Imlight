using System.Diagnostics;
using System.Reflection;
using System.Xml.Linq;
using Imcodec.ObjectProperty.TypeCache;
using Imlight.CoreLib.Game.Quests;
using Imlight.CoreLib.Game.Zone.Core;
using Imlight.CoreLib.Game.Madlibs;
using Imlight.CoreLib.Shared.Resources;
using Imlight.Common;
using Before = Imlight.CoreLib.Game.Quests.Baseline.TalkStepCopies;
using After = Imlight.CoreLib.Game.Quests.TalkStepCopies;

int checks = 0;
void Check(bool yes, string name) { if (!yes) throw new Exception(name); Console.WriteLine("PASS " + name); checks++; }
void Reset(Type implementation) {
    foreach (var name in new[] { "s_placed", "s_byName", "s_displayKeys" }) {
        var cache = implementation.GetField(name, BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        cache.GetType().GetMethod("Clear")!.Invoke(cache, null);
    }
    ZoneObjectTags.Data.Clear();
    QuestMadlibs.Ids.Clear();
    QuestMadlibs.Resolutions = 0;
    CoreObjectFactory.Data.Clear();
    CoreObjectFactory.Loaded.Clear();
    CoreObjectFactory.Parsing = 0;
    Logger.Events.Clear();
    Logger.Summary = default;
}
void Npc(string id, string name) {
    var key = (ulong)QuestMadlibs.Ids.Count + 1;
    QuestMadlibs.Ids.Add(id, key);
    // Synthetic XML has multiple fields; work is actual parsing, not a timed sleep.
    CoreObjectFactory.Data.Add(key, new XElement("object", new XElement("name", name),
        Enumerable.Range(0, 16).Select(i => new XElement("property", new XAttribute("id", i), new string('x', 32)))).ToString());
}
PersonaGoalTemplate Goal(string label, string zone, string raw, params string[] speakers) => new() {
    m_goalName = label, m_destinationZone = zone, m_personaName = raw,
    m_dialogList = new ActorDialogList { m_dialogs = [new ActorDialog {
        m_dialogEntries = speakers.Select(s => (object)new NPCDialogEntry { m_personaName = s }).ToList()
    }] }
};
QuestTemplate Quest(int i, params PersonaGoalTemplate[] goals) => new() { m_questName = "q" + i, m_goals = goals.Cast<object>().ToList() };
List<QuestTemplate> Cases() {
    Npc("same-person", "same"); Npc("empty-person", "empty");
    Npc("missing-person", "unique"); Npc("placed-unique", "unique"); Npc("StandIn-Unique", "unique");
    Npc("ambiguous-person", "ambiguous"); Npc("placed-first", "ambiguous"); Npc("placed-second", "ambiguous");
    Npc("case-person", "Case"); Npc("case-same", "case");
    Npc("COPY-NPC1", "original"); Npc("COPY-NPC1-A", "other"); Npc("COPY-NPC1-B", "original");
    Npc("ABSENT-NPC2", "fallback"); Npc("placed-fallback", "fallback");
    Npc("stand-person", "stand"); Npc("StandIn-Only", "stand");
    Npc("blank-person", ""); Npc("UNUSED-NPC7", "already");
    ZoneObjectTags.Data["same"] = [" SAME_PERSON instance "];
    ZoneObjectTags.Data["empty"] = [];
    ZoneObjectTags.Data["unique"] = ["placed-unique", "StandIn-Unique"];
    ZoneObjectTags.Data["ambiguous"] = ["placed-first", "placed-second"];
    ZoneObjectTags.Data["case"] = ["case-same"];
    ZoneObjectTags.Data["own"] = ["COPY-NPC1-A"];
    ZoneObjectTags.Data["own-ambiguous"] = ["COPY-NPC1-A", "COPY-NPC1-B"];
    ZoneObjectTags.Data["fallback"] = ["placed-fallback"];
    ZoneObjectTags.Data["stand"] = ["StandIn-Only"];
    ZoneObjectTags.Data["blank"] = ["placed-unique"];
    ZoneObjectTags.Data["already-numbered"] = ["UNUSED-NPC7", "UNUSED-NPC7-B"];
    return [
        Quest(0, Goal("same","same","same_person_Persona"), Goal("empty","empty","empty-person_Persona"),
            Goal("no-zone","","missing-person_Persona"), Goal("unique","unique","missing-person_Persona")),
        Quest(1, Goal("ambiguity","ambiguous","ambiguous-person_Persona"), Goal("exact-case","case","case-person_Persona"),
            Goal("own-copy","own","COPY-NPC1_Persona","copy-npc1-a_Persona","COPY-NPC1-A_Persona")),
        Quest(2, Goal("own-ambiguous","own-ambiguous","COPY-NPC1_Persona","COPY-NPC1-A","COPY-NPC1-B"),
            Goal("unique-fallback","fallback","ABSENT-NPC2_Persona","ABSENT-NPC2-B"),
            Goal("stand-only","stand","stand-person_Persona"), Goal("blank","blank","blank-person_Persona"),
            Goal("already-numbered","already-numbered","UNUSED-NPC7_Persona","UNUSED-NPC7-B"))
    ];
}
List<QuestTemplate> Workload() {
    var result = new List<QuestTemplate>();
    for (int z = 0; z < 250; z++) {
        string zone = "synthetic-zone-" + z;
        var placed = new List<string>();
        var goals = new List<PersonaGoalTemplate>();
        for (int n = 0; n < 24; n++) {
            string id = $"actor-{z}-{n}-npc"; // Non-number suffix takes same-name path.
            Npc(id, $"name-{z}-{n}");
            if (n < 18) placed.Add(id);
            else if (n < 22) {
                string replacement = $"actor-{z}-{n}-replacement";
                Npc(replacement, $"name-{z}-{n}");
                placed.Add(replacement);
            }
            for (int repeat = 0; repeat < 3; repeat++) goals.Add(Goal($"step-{n}-{repeat}", zone, id + "_Persona"));
        }
        ZoneObjectTags.Data[zone] = z % 10 == 0 ? [] : placed.ToArray();
        result.Add(Quest(z, goals.ToArray()));
    }
    return result;
}
(string[] State, string[] Logs, (int Changed, int Zones) Summary, int Resolve, int Parse, double Ms) Run(bool baseline, Func<List<QuestTemplate>> fixture) {
    Reset(baseline ? typeof(Before) : typeof(After));
    var quests = fixture();
    var clock = Stopwatch.StartNew();
    if (baseline) Before.ApplyAll(quests); else After.ApplyAll(quests);
    clock.Stop();
    return (quests.SelectMany(q => q.m_goals.Cast<PersonaGoalTemplate>()).Select(g => g.m_personaName).ToArray(),
        Logger.Events.ToArray(), Logger.Summary, QuestMadlibs.Resolutions, CoreObjectFactory.Parsing, clock.Elapsed.TotalMilliseconds);
}
var a = Run(true, Cases);
var b = Run(false, Cases);
Check(a.State.SequenceEqual(b.State), "actual baseline/candidate fixture state identical");
Check(a.Logs.SequenceEqual(b.Logs) && a.Summary == b.Summary, "exact ordered logs and changed/zone counts identical");
Check(b.State[0] == "same_person_Persona" && b.State[1] == "empty-person_Persona", "same normalized persona and empty zone unchanged");
Check(b.State[2] == "missing-person_Persona", "empty destination unchanged");
Check(b.State[3] == "placed-unique_Persona", "unique same-name replacement excludes stand-in");
Check(b.State[4] == "ambiguous-person_Persona", "ambiguous same name unchanged");
Check(b.State[5] == "case-person_Persona", "case-sensitive display key preserved");
Check(b.State[6] == "copy-npc1-a_Persona", "unique own speaker preserves original spelling and suffix");
Check(b.State[7] == "COPY-NPC1-B_Persona", "ambiguous own speakers still use unique fallback");
Check(b.State[8] == "placed-fallback_Persona", "no own speaker still uses unique fallback");
Check(b.State[9] == "stand-person_Persona" && b.State[10] == "blank-person_Persona", "stand-in only and empty display left alone");
Check(b.State[11] == "UNUSED-NPC7_Persona", "already placed numbered copy unchanged");
Check(b.Summary.Changed == 4, "exact changed count");
Check(a.Resolve > b.Resolve && a.Parse > b.Parse, "candidate avoids real fixture resolution and XML parsing");
Console.WriteLine($"Fixture resolutions {a.Resolve} -> {b.Resolve}; parses {a.Parse} -> {b.Parse}");
// Warm both JIT paths, then pair in alternating order to reduce order bias. Every pass starts with cold fixture caches.
_ = Run(true, Workload); _ = Run(false, Workload);
var baseTimes = new List<double>(); var candidateTimes = new List<double>();
for (int i = 0; i < 6; i++) {
    var first = Run(i % 2 == 0, Workload); var second = Run(i % 2 != 0, Workload);
    var original = i % 2 == 0 ? first : second; var candidate = i % 2 == 0 ? second : first;
    Check(original.State.SequenceEqual(candidate.State) && original.Logs.SequenceEqual(candidate.Logs) &&
          original.Summary == candidate.Summary, $"paired workload {i + 1} exact state/logs/counts");
    Check(candidate.Resolve < original.Resolve && candidate.Parse < original.Parse, $"paired workload {i + 1} avoids lookup and parse");
    baseTimes.Add(original.Ms); candidateTimes.Add(candidate.Ms);
    Console.WriteLine($"PAIR {i + 1}: baseline {original.Ms:F2} ms, candidate {candidate.Ms:F2} ms; resolutions {original.Resolve}->{candidate.Resolve}, XML parses {original.Parse}->{candidate.Parse}; changed {candidate.Summary.Changed}");
}
double Median(List<double> times) { times.Sort(); return (times[2] + times[3]) / 2; }
Console.WriteLine($"SYNTHETIC 18000 goals, 250 zones median baseline {Median(baseTimes):F2} ms, candidate {Median(candidateTimes):F2} ms; NOT a real boot benchmark");
Console.WriteLine($"TOTAL {checks} controls passed");
