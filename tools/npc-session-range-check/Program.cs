using Imlight.CoreLib.Game.Zone.Components;

var tests = 0;
void Check(bool condition, string description) {
    if (!condition) throw new Exception(description);
    tests++;
    Console.WriteLine("PASS: " + description);
}
const ulong wizard = 42, other = 73;
var interaction = new Dictionary<ulong, string> { [wizard] = "old-session", [other] = "other-session" };
var render = new Dictionary<ulong, string>(interaction);
var arrivals = new HashSet<ulong> { wizard, other };
var held = new HashSet<string> { "old-session", "other-session" };
// The old predicate sees a reused object ID as already in reach, even when it belongs to a disconnected session.
Check(interaction.ContainsKey(wizard) && interaction[wizard] != "new-session", "reproduce old range predicate suppressing a new session");
Check(NpcServiceSession.ForgetPrevious(wizard, "new-session", interaction, render, arrivals, held), "detect replaced session on movement or arrival");
Check(!interaction.ContainsKey(wizard) && !render.ContainsKey(wizard), "new approach no longer blocked by stale ID");
Check(!arrivals.Contains(wizard) && !held.Contains("old-session"), "stale queued arrival and volume prompt cleared");
Check(interaction[other] == "other-session" && render[other] == "other-session" && arrivals.Contains(other) && held.Contains("other-session"), "unrelated nearby player remains intact");
interaction[wizard] = "new-session"; render[wizard] = "new-session"; arrivals.Add(wizard); held.Add("new-session");
Check(!NpcServiceSession.ForgetPrevious(wizard, "new-session", interaction, render, arrivals, held), "same-session movement doesn't retrigger prompt");
Check(interaction.ContainsKey(wizard) && arrivals.Contains(wizard) && held.Contains("new-session"), "same-session membership survives");
Check(!NpcServiceSession.Leave(wizard, "old-session", interaction, render, arrivals, held), "late old-session leave is not the current leave");
Check(interaction[wizard] == "new-session" && render[wizard] == "new-session" && arrivals.Contains(wizard) && held.Contains("new-session"), "late disconnect preserves newer session state");
Check(NpcServiceSession.Leave(wizard, "new-session", interaction, render, arrivals, held), "actual session leaves");
Check(!interaction.ContainsKey(wizard) && !render.ContainsKey(wizard) && !arrivals.Contains(wizard) && !held.Contains("new-session"), "normal departure or query timeout clears all local prompt membership");
// A partial stale entry is enough to suppress the next prompt: reconcile each dictionary independently.
interaction[wizard] = "old-session"; render[wizard] = "new-session"; arrivals.Add(wizard);held.Add("old-session");
Check(NpcServiceSession.ForgetPrevious(wizard,"new-session",interaction,render,arrivals,held),"mixed stale interaction/current render repaired");
Check(!interaction.ContainsKey(wizard) && render[wizard] == "new-session" && !held.Contains("old-session"),"current render entry not removed when clearing stale interaction");
interaction[wizard] = "new-session"; render[wizard] = "old-session";held.Add("old-session");
Check(!NpcServiceSession.Leave(wizard,"old-session",interaction,render,arrivals,held),"late timeout cannot evict newer in-range session");
Check(interaction[wizard] == "new-session" && !render.ContainsKey(wizard),"only matching old render entry removed");
Check(NpcServiceSession.Leave(99,"unknown",interaction,render,arrivals,held),"unknown leave is harmless");
Check(interaction[other] == "other-session" && render[other] == "other-session", "other wizard remains untouched across all transitions");
Console.WriteLine($"NPC session range controls passed: {tests}.");