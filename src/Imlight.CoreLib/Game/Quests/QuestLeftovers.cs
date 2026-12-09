using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Imcodec.IO;
using Imcodec.ObjectProperty;
using Imcodec.ObjectProperty.TypeCache;
using Imlight.Common;
using Imlight.CoreLib.Game.Services;
using Imlight.CoreLib.Game.Zone.Core;
using Imlight.CoreLib.Shared.Resources;
using Imlight.CoreLib.WizardData;
using Imlight.CoreLib.WizardData.Collections;
using Imlight.CoreLib.WizardData.Models.Player;

namespace Imlight.CoreLib.Game.Quests;

internal static class QuestLeftovers {
    private const float RADIUS = 900f;
    private static readonly Regex s_blocker = new(
        "(^|[^a-z])(ice|icy|frozen|freeze|frost|collision|barrier|blocker|block|boulder|rubble|stone|cage|web|thorn|bramble|brambles|lock|wall|shell|crystal|snow|sealed|gate)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex s_rescueTitle = new(
        "^\\s*(save|free|rescue|release|untie|unchain|cure|revive|wake|heal|cut|chop|clear|slash|smash|destroy)\\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly bool s_off =
        !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("IMLIGHT_NO_AUTO_HIDE"));
    private static readonly object s_lock = new();
    private static readonly Dictionary<string, bool> s_rescueKeys = new(StringComparer.OrdinalIgnoreCase);
    private static Tuple<int, Dictionary<string, List<string>>> s_index =
        Tuple.Create(-1, new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase));
    private static Tuple<int, Dictionary<string, List<(string Quest, string Goal)>>> s_usage =
        Tuple.Create(-1, new Dictionary<string, List<(string, string)>>(StringComparer.OrdinalIgnoreCase));

    public static ResultList RescueHides(GoalTemplate goal) {
        if (s_off || goal is null || goal.m_goalType != GOAL_TYPE.GOAL_TYPE_USAGE) return null;
        var tags = goal.m_clientTags;
        if (tags is null || tags.Count == 0) return null;
        if ((goal.m_completeResults?.m_results ?? []).Any(r => r is ResAddDynaMod or ResRemoveDynaMod)) return null;

        var title = (string?)goal.m_goalTitle;
        if (string.IsNullOrWhiteSpace(title)) return null;
        var input = title.Contains(' ') ? title : (Locale.FindInAnyTable(title) ?? title);
        if (!s_rescueTitle.IsMatch(input)) return null;

        var results = new ResultList { m_results = [] };
        foreach (ByteString tag in tags) {
            var name = (string)tag;
            if (string.IsNullOrEmpty(name)) continue;
            results.m_results.Add(new ResAddDynaMod {
                m_dynaModClientTag = name.EndsWith(" instance", StringComparison.OrdinalIgnoreCase) ? name : name + " instance",
                m_dynaModState = "",
                m_zoneName = "",
                m_bShowsObject = false,
                m_dynaModRemove = true,
                m_persist = true,
            });
        }
        return results.m_results.Count > 0 ? results : null;
    }

    public static bool LooksLikeBlocker(string zoneTag)
        => !s_off && !string.IsNullOrEmpty(zoneTag) && s_blocker.IsMatch(zoneTag);

    private static string Norm(string tag) {
        if (tag is null) return null;
        return tag.EndsWith(" instance", StringComparison.OrdinalIgnoreCase)
            ? tag[..^" instance".Length]
            : tag;
    }

    public static bool ActiveUsageNames(Wizard wizard, string zoneTag) {
        var tag = Norm(zoneTag);
        if (s_off || wizard is null || string.IsNullOrEmpty(tag)) return false;
        foreach (var (usageTag, sources) in UsageGoals()) {
            if (string.Equals(Norm(usageTag), tag, StringComparison.OrdinalIgnoreCase)
                && sources.Any(g => GoalActive(wizard, g.Quest, g.Goal))) return true;
        }
        return false;
    }

    private static bool GoalActive(Wizard wizard, string quest, string goal) =>
        wizard.QuestBehavior?.CurrentQuestInstances?
            .FirstOrDefault(q => q != null && string.Equals(q.QuestName, quest, StringComparison.OrdinalIgnoreCase))
            ?.IsGoalActive(goal) ?? false;

    private static bool GoalDone(Wizard wizard, string quest, string goal) =>
        wizard.QuestBehavior?.CurrentQuestInstances?
            .FirstOrDefault(q => string.Equals(q.QuestName, quest, StringComparison.OrdinalIgnoreCase))
            ?.IsGoalCompleted(goal) ?? false;

    private static Dictionary<string, List<(string Quest, string Goal)>> UsageGoals() {
        if (s_usage.Item1 == QuestOptions.Version) return s_usage.Item2;
        lock (s_lock) {
            var version = QuestOptions.Version;
            if (s_usage.Item1 == version) return s_usage.Item2;
            var index = new Dictionary<string, List<(string, string)>>(StringComparer.OrdinalIgnoreCase);
            foreach (var quest in SpiralDB.QuestTemplates) {
                foreach (var goal in quest?.m_goals ?? []) {
                    if (goal is null || goal.m_goalType != GOAL_TYPE.GOAL_TYPE_USAGE) continue;
                    foreach (ByteString tag in goal.m_clientTags ?? []) {
                        var name = (string)tag;
                        if (string.IsNullOrEmpty(name)) continue;
                        if (!index.TryGetValue(name, out var goals)) index[name] = goals = [];
                        goals.Add((quest.m_questName, goal.m_goalName));
                    }
                }
            }
            s_usage = Tuple.Create(version, index);
            return index;
        }
    }

    public static bool ShouldHide(Imlight.CoreLib.Game.Zone.Core.Zone zone, string zoneTag, Wizard wizard) {
        if (s_off || wizard is null || string.IsNullOrEmpty(zoneTag)) return false;
        var objects = zone?.ZoneData?.m_objectList;
        if (objects is null) return false;
        var target = objects.FirstOrDefault(o => string.Equals(o.m_zoneTag, zoneTag, StringComparison.OrdinalIgnoreCase));
        if (target is null) return false;
        foreach (var goalObject in objects) {
            var goalTag = (string?)goalObject?.m_zoneTag;
            if (string.IsNullOrEmpty(goalTag) || !UsageGoals().TryGetValue(Norm(goalTag), out var sources)) continue;
            var dx = goalObject.m_location.X - target.m_location.X;
            var dy = goalObject.m_location.Y - target.m_location.Y;
            var dz = goalObject.m_location.Z - target.m_location.Z;
            if (dx * dx + dy * dy + dz * dz <= RADIUS * RADIUS
                && sources.Any(g => GoalDone(wizard, g.Quest, g.Goal))) return true;
        }
        return false;
    }

    // Whether a "use" step of some quest names this placed object, by its tag or its template's name.
    private static bool UsedByAStep(CoreObjectInfo placed) {
        var usage = UsageGoals();
        if (usage.ContainsKey(Norm((string?)placed?.m_zoneTag) ?? "")) {
            return true;
        }

        return placed is not null && CoreObjectFactory.GetCoreTemplate(placed.m_templateID) is GameObjectTemplate template
               && !template.m_objectName.IsEmpty && usage.ContainsKey(template.m_objectName.ToString());
    }

    public static List<string> FinishedUsageBlockerTags(string zonePath, GoalTemplate goal) {
        var result = new List<string>();
        if (string.IsNullOrEmpty(zonePath) || goal is null || goal.m_goalType != GOAL_TYPE.GOAL_TYPE_USAGE) return result;
        if (!ResourceManager.TryLoadArchive(zonePath, out var wad)) return result;
        var data = ResourceManager.OpenZoneData(wad)?.ToArray();
        if (data is null || !new BindSerializer().Deserialize<WizZoneData>(data, 1u, out var zone) || zone?.m_objectList is null) return result;

        var usageTags = new HashSet<string>(goal.m_clientTags?.Select(t => Norm((string)t)) ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var usage in zone.m_objectList) {
            if (!usageTags.Contains(Norm((string?)usage?.m_zoneTag))) continue;
            // A thing some quest's "use" step names (by its placed tag or its template's name) is that step's to use, not a
            // wall left over: Sepidious's EM-Blockage_01 went after the sulfur barrel of EM-SEPI-MAIN-001, and the next
            // step, "Place Sulfur and Charcoal" at the blockage, had nothing to use.
            var blocker = zone.m_objectList
                .Where(o => !string.IsNullOrEmpty((string?)o?.m_zoneTag) && LooksLikeBlocker((string)o.m_zoneTag)
                            && !UsedByAStep(o))
                .Select(o => (Object: o, Distance: DistanceSquared(o.m_location, usage.m_location)))
                .Where(x => x.Distance <= 400000000d)
                .OrderBy(x => x.Distance)
                .FirstOrDefault().Object;
            if (blocker is null) continue;
            var name = (string)blocker.m_zoneTag;
            result.Add(name);
            result.Add(name.EndsWith(" instance", StringComparison.OrdinalIgnoreCase) ? name : name + " instance");
        }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// The tags of the goal's own objects that are only a wall (solid collision, no model or states): used, each is the
    /// way through and goes for the wizard who used it. Kondha's KR_Kondha_SecretPassage, the "hush-hush way through" of
    /// No Country for Old Mice!, says nothing of a wall in its name, so it stayed and the next step behind it could not be
    /// reached (2026-11-27). Only for that wizard: anyone else on the quest still has it to use.
    /// </summary>
    public static List<string> UsedBareBlockerTags(string zonePath, GoalTemplate goal) {
        var result = new List<string>();
        if (s_off || string.IsNullOrEmpty(zonePath) || goal is null || goal.m_goalType != GOAL_TYPE.GOAL_TYPE_USAGE) return result;
        if (!ResourceManager.TryLoadArchive(zonePath, out var wad)) return result;
        var data = ResourceManager.OpenZoneData(wad)?.ToArray();
        if (data is null || !new BindSerializer().Deserialize<WizZoneData>(data, 1u, out var zone) || zone?.m_objectList is null) return result;

        var usageTags = new HashSet<string>(goal.m_clientTags?.Select(t => Norm((string)t)) ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var usage in zone.m_objectList) {
            if (usage is null || !usageTags.Contains(Norm((string?)usage.m_zoneTag))
                || !Imlight.CoreLib.Game.Zone.Components.UsedQuestObjects.IsBareBlocker(
                    CoreObjectFactory.GetCoreTemplate(usage.m_templateID) as GameObjectTemplate)) {
                continue;
            }

            result.Add((string)usage.m_zoneTag);
        }

        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private const double WAY_REACH = 1500d;
    private const double WAY_WALL_REACH = 600d;
    private static readonly Regex s_opens = new("open", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static Tuple<int, HashSet<string>> s_questTouched;

    /// <summary>
    /// The gates of a zone on its way to another zone: a placed blocker (a gate, barrier, wall ... by name) with no spawn
    /// needs, no quest naming it, standing by the zone's "From &lt;place&gt;" spot for that zone. A step there opens it.
    /// Kingsland's WL-Gate-Kingsland stood shut by "From Outback" while WL-KING-MAIN-003 said "Talk To Sandiago in
    /// Outback": the rebuilt quest has no results, and on live a quest result took the gate away (MoMi, 2026-12-09).
    /// </summary>
    public static List<string> WaysTo(string zonePath, string toZone) {
        var result = new List<string>();
        if (s_off || string.IsNullOrEmpty(zonePath) || string.IsNullOrEmpty(toZone)
            || string.Equals(zonePath, toZone, StringComparison.OrdinalIgnoreCase)
            || !ResourceManager.TryLoadArchive(zonePath, out var wad)) return result;
        var data = ResourceManager.OpenZoneData(wad)?.ToArray();
        if (data is null || !new BindSerializer().Deserialize<WizZoneData>(data, 1u, out var zone) || zone?.m_objectList is null) return result;

        var target = Regex.Replace(toZone.Split('/')[^1], "[^a-z0-9]", "", RegexOptions.IgnoreCase).ToLowerInvariant();
        var doors = (zone.m_locationList ?? []).Where(l => l?.m_locName is { } n
                && Regex.Match((string)n, @"^\W*(?:target\W*)?from\W*(.+)$", RegexOptions.IgnoreCase) is { Success: true } m
                && Regex.Replace(m.Groups[1].Value, "[^a-z0-9]", "", RegexOptions.IgnoreCase).ToLowerInvariant() is { Length: >= 4 } place
                && (target == place || target.EndsWith(place)))
            .Select(l => l.m_location).ToList();
        if (doors.Count == 0) return result;

        var touched = QuestTouchedTags();
        foreach (var o in zone.m_objectList) {
            var tag = (string?)o?.m_zoneTag;
            if (string.IsNullOrEmpty(tag) || o.m_spawnRequirements?.m_requirements is { Count: > 0 }
                || touched.Contains(Norm(tag)) || !LooksLikeBlocker(tag)
                || !doors.Any(d => DistanceSquared(d, o.m_location) <= WAY_REACH * WAY_REACH)) continue;
            result.Add(tag);
        }
        return result;
    }

    private static readonly Regex s_gateWord = new("gate", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex s_notAGate = new("teleport|destroy|broken|open", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// The gates by where a talk step was finished: the one talked to keeps the gate (Collie Ranch's Judge Judi by
    /// WL-RANCH-MainGate01, which stayed shut after WL-RANCH-MAIN-001's talk, MoMi 2026-12-09). On live the talk's results
    /// opened it; the rebuilt quests have none. A gate by its name anywhere in it ("MainGate"), placed with no spawn needs
    /// and named by no quest; not a teleport gate or the broken copy standing in its place.
    /// </summary>
    public static List<string> GatesBy(string zonePath, Imcodec.Math.Vector3 at) {
        var result = new List<string>();
        if (s_off || string.IsNullOrEmpty(zonePath) || !ResourceManager.TryLoadArchive(zonePath, out var wad)) return result;
        var data = ResourceManager.OpenZoneData(wad)?.ToArray();
        if (data is null || !new BindSerializer().Deserialize<WizZoneData>(data, 1u, out var zone) || zone?.m_objectList is null) return result;

        var touched = QuestTouchedTags();
        foreach (var o in zone.m_objectList) {
            var tag = (string?)o?.m_zoneTag;
            if (string.IsNullOrEmpty(tag) || !s_gateWord.IsMatch(tag) || s_notAGate.IsMatch(tag)
                || o.m_spawnRequirements?.m_requirements is { Count: > 0 } || touched.Contains(Norm(tag))
                || DistanceSquared(o.m_location, at) > WAY_WALL_REACH * WAY_WALL_REACH) continue;
            result.Add(tag);
        }
        return result;
    }

    /// <summary>The gates by where an NPC of template <paramref name="templateId"/> stands in the zone (GatesBy).</summary>
    public static List<string> GatesByNpc(string zonePath, ulong templateId) {
        if (s_off || templateId == 0 || string.IsNullOrEmpty(zonePath) || !ResourceManager.TryLoadArchive(zonePath, out var wad)) return [];
        var data = ResourceManager.OpenZoneData(wad)?.ToArray();
        if (data is null || !new BindSerializer().Deserialize<WizZoneData>(data, 1u, out var zone) || zone?.m_objectList is null) return [];
        return zone.m_objectList.Where(o => o is not null && o.m_templateID.Full == templateId)
            .SelectMany(o => GatesBy(zonePath, o.m_location)).Distinct().ToList();
    }

    /// <summary>
    /// The spot of <paramref name="toZone"/> named for arriving from <paramref name="fromZone"/> ("Target_From_Outback" in
    /// the Dreamscape), when <paramref name="fromZone"/> has no way into it by name (no object, spot or trigger named for
    /// it: a sigil, a door, a teleport volume). Then the way in is something used there, as the Outback's campfire into
    /// the Dreamscape (WL-OUT-MAIN-006, MoMi 2026-12-09), and the rebuilt quest lost the teleport it ran.
    /// </summary>
    public static string LandingOnlyByUse(string fromZone, string toZone) {
        if (s_off || string.IsNullOrEmpty(fromZone) || string.IsNullOrEmpty(toZone)
            || string.Equals(fromZone, toZone, StringComparison.OrdinalIgnoreCase)
            || !toZone.Contains("/Interiors/", StringComparison.OrdinalIgnoreCase)
            || !ResourceManager.TryLoadArchive(toZone, out var toWad)
            || ResourceManager.OpenZoneData(toWad)?.ToArray() is not { } toData
            || !new BindSerializer().Deserialize<WizZoneData>(toData, 1u, out var to)) return null;

        static string Flat(string s) => Regex.Replace(s ?? "", "[^a-z0-9]", "", RegexOptions.IgnoreCase).ToLowerInvariant();
        static string Place(string zone) => Flat(Regex.Replace(zone.Split('/')[^1], @"^[A-Za-z]+_Z\d+_?(I\d+_)?", ""));
        var fromStem = Flat(fromZone.Split('/')[^1]);
        var fromPlace = Place(fromZone);
        var landing = (to?.m_locationList ?? []).Select(l => (string)l?.m_locName).FirstOrDefault(n => n is not null
            && Regex.Match(n, @"from\W*(.+)$", RegexOptions.IgnoreCase) is { Success: true } m
            && Flat(m.Groups[1].Value) is { Length: >= 4 } p
            && (p == fromStem || p == fromPlace || fromStem.EndsWith(p)));
        if (landing is null) return null;

        var toPlace = Place(toZone);
        if (toPlace.Length < 4 || !ResourceManager.TryLoadArchive(fromZone, out var wad)) return null;
        var names = new List<string>();
        if (ResourceManager.OpenZoneData(wad)?.ToArray() is { } data && new BindSerializer().Deserialize<WizZoneData>(data, 1u, out var from)) {
            names.AddRange((from?.m_objectList ?? []).Select(o => (string)o?.m_zoneTag));
            names.AddRange((from?.m_locationList ?? []).Select(l => (string)l?.m_locName));
        }
        if (wad.OpenFile("triggers.xml")?.ToArray() is { } bytes
            && new BindSerializer().Deserialize<WizZoneTriggers>(bytes, 1, out var triggers) && triggers?.m_triggers is not null) {
            names.AddRange(triggers.m_triggers.Select(t => (string)t?.m_triggerName));
        }
        return names.Any(n => Flat(n).Contains(toPlace)) ? null : landing;
    }

    /// <summary>
    /// The way a finished step opens where it was finished: a gate or door near the spot (an object whose state set has
    /// one way out of its start state, ending in an "open" state it never leaves) that has a wall right by it (a blocker
    /// by name, or a bare collision). The gate goes to its open state and the wall goes, for this wizard. The Basstille's
    /// PL_Bastille_Gate and PL_BasstilleGate_Collision stayed shut after "Use the Key" (PL-WALR-MAIN-010, 2026-11-27):
    /// the rebuilt quest has the step but not the results that opened them. Objects a quest's own results or steps name
    /// are left to that quest.
    /// </summary>
    public static List<(string Tag, string State, bool Remove)> OpenedWays(string zonePath, Imcodec.Math.Vector3 at) {
        var result = new List<(string Tag, string State, bool Remove)>();
        if (s_off || string.IsNullOrEmpty(zonePath) || !ResourceManager.TryLoadArchive(zonePath, out var wad)) return result;
        var data = ResourceManager.OpenZoneData(wad)?.ToArray();
        if (data is null || !new BindSerializer().Deserialize<WizZoneData>(data, 1u, out var zone) || zone?.m_objectList is null) return result;

        var touched = QuestTouchedTags();
        foreach (var gate in zone.m_objectList) {
            var tag = (string?)gate?.m_zoneTag;
            if (string.IsNullOrEmpty(tag) || touched.Contains(Norm(tag))
                || DistanceSquared(gate.m_location, at) > WAY_REACH * WAY_REACH
                || OpenState(CoreObjectFactory.GetCoreTemplate(gate.m_templateID) as GameObjectTemplate) is not { } open) {
                continue;
            }

            var walls = zone.m_objectList
                .Where(o => o is not null && !ReferenceEquals(o, gate) && !string.IsNullOrEmpty((string?)o.m_zoneTag)
                    && !touched.Contains(Norm((string)o.m_zoneTag))
                    && DistanceSquared(o.m_location, gate.m_location) <= WAY_WALL_REACH * WAY_WALL_REACH
                    && (LooksLikeBlocker((string)o.m_zoneTag)
                        || Imlight.CoreLib.Game.Zone.Components.UsedQuestObjects.IsBareBlocker(
                            CoreObjectFactory.GetCoreTemplate(o.m_templateID) as GameObjectTemplate)))
                .Select(o => (string)o.m_zoneTag)
                .ToList();
            if (walls.Count == 0) continue;

            result.Add((tag, open, false));
            result.AddRange(walls.Select(w => (w, "", true)));
        }

        return result.Distinct().ToList();
    }

    /// <summary>
    /// The ways a won fight opens in a dungeon of combat rooms: the gates (OpenState) and walls (named collision, blocker
    /// or barrier, or a bare collision) between that room's fight and the next one, counted from the zone's start spot.
    /// The Lock-Up's bars LM-LockUp_Gate_R1 and wall LM-FortressDoor_Blocker_R1 stayed shut after Room 1's Moo Crew
    /// (LM-HEAP-ENC-002, MoMisGrand 2026-12-04): live opens them with the encounter's step results, which the rebuilt quest
    /// lacks, and no trigger of the room names them (its Monster_Killed triggers only respawn the mobs). Water Treatment's
    /// fences are the same. A fight is a combat sigil a room trigger starts (ResInitiateCombat); only zones with two or
    /// more. The fight is the <paramref name="nth"/> one from the start, or else the one nearest <paramref name="at"/>.
    /// Objects a quest or a trigger of the zone names are left to them.
    /// </summary>
    public static List<(string Tag, string State, bool Remove)> WaysPastFight(string zonePath, int? nth, Imcodec.Math.Vector3? at) {
        var result = new List<(string Tag, string State, bool Remove)>();
        if (!ReadFightRooms(zonePath, out var zone, out var triggers, out var start, out var sigils, out var fights)) return result;
        var results = triggers.SelectMany(t => t.m_results?.m_results ?? []).Where(r => r is not null).ToList();

        int won;
        if (nth is { } n && n >= 0 && n < fights.Count) won = n;
        else if (at is { } spot) {
            var sigilSpots = zone.m_objectList.Where(o => o is not null && sigils.Contains((string)o.m_zoneTag)).ToList();
            var nearest = sigilSpots.OrderBy(o => DistanceSquared(o.m_location, spot)).First();
            won = fights.IndexOf(Flat(start.m_location, nearest.m_location));
        }
        else return result;
        var from = fights[won];
        var to = won + 1 < fights.Count ? fights[won + 1] : double.MaxValue;

        // A trigger that waits only on events nothing posts never fires, so the objects it names are not left to it: the
        // Bass Chamber's doors open on "OpenDoor01" and "OpenDoor02", which live's encounter steps post and the rebuilt
        // quest (LM-TELOS-ENC-001) does not.
        var posted = results.OfType<ResPostEvent>().Select(r => (string)r.m_eventName).Concat(QuestPostedEvents())
            .Where(e => !string.IsNullOrEmpty(e)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        results = triggers.Where(t => !WaitsOnNothing(t, posted)).SelectMany(t => t.m_results?.m_results ?? []).Where(r => r is not null).ToList();
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in results) {
            if (r is ResRemoveTriggerObject rm) named.Add(Norm((string)rm.m_triggerObjName));
            if (r is ResModifyTriggerObject md) named.Add(Norm((string)md.m_triggerObjName));
            if (r is ResAddTriggerObject ad) named.Add(Norm((string)ad.m_triggerObjName));
        }
        foreach (var t in triggers) {
            if (t.m_triggerObjInfo?.m_zoneTag is { } tag) named.Add(Norm((string)tag));
        }
        var touched = QuestTouchedTags();
        foreach (var o in zone.m_objectList) {
            var tag = (string?)o?.m_zoneTag;
            if (string.IsNullOrEmpty(tag) || touched.Contains(Norm(tag)) || named.Contains(Norm(tag))) continue;
            var d = Flat(start.m_location, o.m_location);
            if (d <= from || d >= to) continue;
            var template = CoreObjectFactory.GetCoreTemplate(o.m_templateID) as GameObjectTemplate;
            if (OpenState(template) is { } open) result.Add((tag, open, false));
            else if (s_wallWord.IsMatch(tag) || Imlight.CoreLib.Game.Zone.Components.UsedQuestObjects.IsBareBlocker(template)) result.Add((tag, "", true));
        }
        return result;
    }

    /// <summary>How many room fights (combat sigils a room trigger starts) a dungeon has; 0 when fewer than two.</summary>
    public static int FightCount(string zonePath)
        => ReadFightRooms(zonePath, out _, out _, out _, out _, out var fights) ? fights.Count : 0;

    // A zone's objects and triggers, its start spot, its fight sigils' tags and their floor distances from the start (sorted);
    // false unless it has a start spot and two fights or more.
    private static bool ReadFightRooms(string zonePath, out WizZoneData zone, out List<Trigger> triggers, out LocationTemplate start,
        out HashSet<string> sigils, out List<double> fights) {
        zone = null; triggers = []; start = null; sigils = []; fights = [];
        if (s_off || string.IsNullOrEmpty(zonePath) || !ResourceManager.TryLoadArchive(zonePath, out var wad)) return false;
        var data = ResourceManager.OpenZoneData(wad)?.ToArray();
        var triggerBytes = wad.OpenFile("triggers.xml")?.ToArray();
        if (data is null || triggerBytes is null
            || !new BindSerializer().Deserialize<WizZoneData>(data, 1u, out zone) || zone?.m_objectList is null
            || !new BindSerializer().Deserialize<WizZoneTriggers>(triggerBytes, 1u, out var zoneTriggers)) return false;
        triggers = zoneTriggers?.m_triggers?.Where(t => t is not null).ToList() ?? [];
        sigils = triggers.SelectMany(t => t.m_results?.m_results ?? []).OfType<ResInitiateCombat>()
            .Select(r => (string)r.m_sigilLabel).Where(s => !string.IsNullOrEmpty(s)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        start = zone.m_locationList?.FirstOrDefault(l => l is not null && string.Equals(l.m_locName, "Start", StringComparison.OrdinalIgnoreCase));
        if (start is null) return false;
        var from = start.m_location;
        var tags = sigils;
        fights = zone.m_objectList.Where(o => o is not null && tags.Contains((string)o.m_zoneTag))
            .Select(o => Flat(from, o.m_location)).OrderBy(d => d).ToList();
        return fights.Count >= 2;
    }

    // How far a spot is from the start on the floor (height left out: a wall's center stands higher than its gate's).
    private static double Flat(Imcodec.Math.Vector3 a, Imcodec.Math.Vector3 b)
        => Math.Sqrt((a.X - b.X) * (double)(a.X - b.X) + (a.Y - b.Y) * (double)(a.Y - b.Y));

    // Words that say what kind of thing an object is, not which one: a lever named for the bridge it works is
    // "PL_Bridge_Control_Lever", and only "Bridge" ties it to PL_TrollBridge and PL-BridgeBlago_Collision.
    private static readonly HashSet<string> s_kindWords = new(StringComparer.OrdinalIgnoreCase) {
        "control", "controls", "lever", "levers", "switch", "button", "crank", "valve", "wheel", "handle", "panel", "console",
        "collision", "collide", "blocker", "block", "blocking", "instance", "object", "quest", "item", "use", "the", "and",
        "of", "int", "ext", "anim", "fx", "state", "states", "trigger", "volume", "npc", "mob", "new", "old", "big", "small",
    };
    // Also "block" and a "Col" of its own: the Wellspring's LM_ComplexBlock_Col (and LM_CombelxBlock_Col) is the wall behind
    // LM_ComplexBlocker, so the door opened past the won fight while its wall stayed.
    private static readonly Regex s_wallWord = new(@"collision|blocker|barrier|block|(^|[_\- ])col($|[_\- \d])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex s_words =new("[A-Z]+(?![a-z])|[A-Z]?[a-z]+|\\d+", RegexOptions.Compiled);

    private static HashSet<string> NameWords(string name) {
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parts = Norm(name ?? "").Split(['_', '-', ' ', '.'], StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++) {
            // The world's own prefix (PL, KR, WC) and zone numbers (Z02) say where, not what.
            if (i == 0 && parts[i].Length <= 3 && parts[i].All(char.IsUpper)) continue;
            if (Regex.IsMatch(parts[i], "^[Zz]\\d+")) continue;
            foreach (Match m in s_words.Matches(parts[i])) {
                if (m.Value.Length >= 4 && !s_kindWords.Contains(m.Value) && !m.Value.All(char.IsDigit)) words.Add(m.Value);
            }
        }
        return words;
    }

    /// <summary>
    /// Whether two object names share a word that names the thing ("Bridge", "Throne"), not its kind ("Collision",
    /// "Gate") or its place (the world's prefix, zone numbers). Used to keep a by-name removal to the objects a trigger
    /// meant, instead of every wall of the zone.
    /// </summary>
    public static bool SharesNameWord(string a, string b) {
        var words = NameWords(a);
        words.ExceptWith(s_blockerKindWords);

        return words.Count > 0 && NameWords(b).Overlaps(words);
    }

    // Kinds of wall that a trigger's name says nothing particular with.
    private static readonly HashSet<string> s_blockerKindWords = new(StringComparer.OrdinalIgnoreCase) {
        "gate", "gates", "barrier", "barriers", "wall", "walls", "door", "doors", "dyna", "teleport",
    };

    /// <summary>
    /// The way a finished "use" step opens somewhere else on the quest's way: in the zones the quest's steps go to, the
    /// object that shares a rare name word with the used object and has one way out of its start state into a state it
    /// never leaves (a bridge that lowers, a door that opens), and the wall (named collision, blocker or barrier, or a bare
    /// collision) that shares that word with it. The thing goes to that state and the wall goes, for this wizard. New Blago's bridge stayed up after the
    /// control room's lever (PL-FORL-MAIN-006, 2026-11-28): the lever only tells the quest it was used, and the rebuilt
    /// quest lost the step's results that lowered PL_TrollBridge and took PL-BridgeBlago_Collision away in Forlorn Taiga.
    /// Objects a quest's own results or steps name are left to that quest.
    /// </summary>
    public static List<(string Zone, string Tag, string State, bool Remove)> LinkedWays(QuestTemplate quest, GoalTemplate used) {
        if (s_off || quest is null || used is null || used.m_goalType != GOAL_TYPE.GOAL_TYPE_USAGE) return [];
        var version = QuestOptions.Version;
        var key = ((string)quest.m_questName ?? "") + "\n" + ((string)used.m_goalName ?? "");
        if (s_linked.TryGetValue(key, out var known) && known.Version == version) return known.Ways;
        var ways = FindLinkedWays(quest, used);
        s_linked[key] = (version, ways);
        return ways;
    }

    // Worked out once a step (and again after quest changes): each zone change asks again for the steps already done.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int Version, List<(string Zone, string Tag, string State, bool Remove)> Ways)> s_linked = new();

    private static List<(string Zone, string Tag, string State, bool Remove)> FindLinkedWays(QuestTemplate quest, GoalTemplate used) {
        var result = new List<(string Zone, string Tag, string State, bool Remove)>();
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ByteString t in used.m_clientTags ?? []) words.UnionWith(NameWords((string)t));
        if (words.Count == 0) return result;

        var zones = new[] { (string)used.m_destinationZone }
            .Concat((quest.m_goals ?? []).Where(g => g is not null).Select(g => (string)g.m_destinationZone))
            .Where(z => !string.IsNullOrEmpty(z)).Distinct(StringComparer.OrdinalIgnoreCase);
        var touched = QuestTouchedTags();
        foreach (var zonePath in zones) {
            if (!ResourceManager.TryLoadArchive(zonePath, out var wad)) continue;
            var data = ResourceManager.OpenZoneData(wad)?.ToArray();
            if (data is null || !new BindSerializer().Deserialize<WizZoneData>(data, 1u, out var zone) || zone?.m_objectList is null) continue;

            // The word that ties them is a name, not a kind of wall ("Crystal", "Stone") and not the place: a word on more
            // than three of the zone's objects, or in its path ("Cloud", "Rachias"), would tie the lever to half the zone.
            var count = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in zone.m_objectList) {
                foreach (var w in NameWords((string)o?.m_zoneTag)) count[w] = count.GetValueOrDefault(w) + 1;
            }
            var ties = words.Where(w => !s_blocker.IsMatch(w) && !s_wallWord.IsMatch(w) && count.GetValueOrDefault(w) <= 3
                && !zonePath.Contains(w, StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (ties.Count == 0) continue;

            bool Free(string tag) => !string.IsNullOrEmpty(tag) && !touched.Contains(Norm(tag));
            var walls = zone.m_objectList
                .Where(o => o is not null && Free((string)o.m_zoneTag) && NameWords((string)o.m_zoneTag).Overlaps(ties)
                    && (s_wallWord.IsMatch((string)o.m_zoneTag)
                        || Imlight.CoreLib.Game.Zone.Components.UsedQuestObjects.IsBareBlocker(
                            CoreObjectFactory.GetCoreTemplate(o.m_templateID) as GameObjectTemplate)))
                .Select(o => (string)o.m_zoneTag)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (walls.Count == 0) continue;

            // The thing the used object works: one way out of its start state, into a state it stays in.
            var things = new List<(string Tag, string End)>();
            foreach (var thing in zone.m_objectList) {
                var tag = (string)thing?.m_zoneTag;
                if (!Free(tag) || walls.Contains(tag, StringComparer.OrdinalIgnoreCase) || !NameWords(tag).Overlaps(ties)
                    || EndState(CoreObjectFactory.GetCoreTemplate(thing.m_templateID) as GameObjectTemplate, requireOpen: false) is not { } end) {
                    continue;
                }
                things.Add((tag, end));
            }
            if (things.Count == 0) continue;

            // Each wall goes only with a thing it shares the tying word with.
            var thingWords = things.SelectMany(t => NameWords(t.Tag)).Where(ties.Contains).ToHashSet(StringComparer.OrdinalIgnoreCase);
            walls = walls.Where(w => NameWords(w).Overlaps(thingWords)).ToList();
            if (walls.Count == 0) continue;

            result.AddRange(things.Select(t => (zonePath, t.Tag, t.End, false)));
            result.AddRange(walls.Select(w => (zonePath, w, "", true)));
        }

        return result.Distinct().ToList();
    }

    /// <summary>The open state a gate or door ends in, or null when the object is not one.</summary>
    private static string OpenState(GameObjectTemplate template) => EndState(template, requireOpen: true);

    /// <summary>
    /// The state an object ends in after its one way out of its start state, when it never leaves that state; with
    /// <paramref name="requireOpen"/>, only when that state or the way there is called "open". Null otherwise.
    /// </summary>
    private static string EndState(GameObjectTemplate template, bool requireOpen) {
        var setName = template?.m_behaviors?.OfType<ObjectStateBehaviorTemplate>().Select(b => (string)b.m_stateSetName)
            .FirstOrDefault(n => !string.IsNullOrEmpty(n));
        if (setName is null || setName is "NPCMobileStates" or "InteractiveState" or "WispStates" or "Player") return null;
        var category = Imlight.CoreLib.Game.States.StateFactory.GetStateSet(setName)?.m_categories?
            .FirstOrDefault(c => c is not null && !string.Equals(c.m_categoryName, "Interacting", StringComparison.OrdinalIgnoreCase));
        var states = category?.m_states?.Where(s => s is not null).ToList();
        var start = states?.FirstOrDefault(s => s.m_stateName == category.m_startState);
        if (start?.m_transitions is not { Count: 1 } ways) return null;
        string target = ways[0].m_targetState;
        string through = ways[0].m_transitionState;
        var end = states.FirstOrDefault(s => s.m_stateName == target);
        if (end is null || target == start.m_stateName || end.m_transitions is { Count: > 0 }) return null;
        return !requireOpen || s_opens.IsMatch(target) || s_opens.IsMatch(through ?? "") ? target : null;
    }

    /// <summary>Tags any quest names in its results or steps: those objects are the quest's to change.</summary>
    // Events the game or the server raises on its own, which no result posts.
    private static readonly HashSet<string> s_raisedEvents = new(StringComparer.OrdinalIgnoreCase) {
        "StartZone", "EnterZone", "ExitZone", "Monster_Killed", "QuestStateChanged", "ExplodeIt", "AZ-SkyPillarRise",
    };
    private static readonly Regex s_questCode = new(@"[A-Z]{2,4}-[A-Za-z0-9]+-", RegexOptions.Compiled);

    /// <summary>Whether every event a trigger fires on is one nothing posts: not raised by the game or the server (an
    /// entered volume, a state change, a step's own event), and posted by no result of the zone or of any quest.</summary>
    private static bool WaitsOnNothing(Trigger trigger, HashSet<string> posted)
        => trigger.m_fireEvents is { Count: > 0 } fires && fires.All(f => {
            var e = (string)f ?? "";
            return e.Length > 0 && !posted.Contains(e) && !s_raisedEvents.Contains(e) && !e.Contains('.')
                   && !e.StartsWith("Enter_", StringComparison.OrdinalIgnoreCase) && !e.StartsWith("Exit_", StringComparison.OrdinalIgnoreCase)
                   && !e.StartsWith("CLIENTEVENT", StringComparison.OrdinalIgnoreCase) && !s_questCode.IsMatch(e);
        });

    private static Tuple<int, HashSet<string>> s_questPosted;

    /// <summary>Every event a quest's results post.</summary>
    private static HashSet<string> QuestPostedEvents() {
        var version = QuestOptions.Version;
        var cached = s_questPosted;
        if (cached is not null && cached.Item1 == version) return cached.Item2;
        var events = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Results(ResultList list) {
            foreach (var r in list?.m_results ?? []) {
                if (r is ResPostEvent post && (string)post.m_eventName is { Length: > 0 } name) events.Add(name);
            }
        }
        foreach (var quest in QuestTemplateCollection.GetAllQuests()) {
            if (quest is null) continue;
            Results(quest.m_startResults);
            Results(quest.m_endResults);
            foreach (var goal in quest.m_goals ?? []) {
                if (goal is not null) Results(goal.m_completeResults);
            }
        }
        s_questPosted = Tuple.Create(version, events);
        return events;
    }

    private static HashSet<string> QuestTouchedTags() {
        var version = QuestOptions.Version;
        var cached = s_questTouched;
        if (cached is not null && cached.Item1 == version) return cached.Item2;
        var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Results(ResultList list) {
            foreach (var r in list?.m_results ?? []) {
                switch (r) {
                    case ResAddDynaMod add: tags.Add(Norm((string)add.m_dynaModClientTag)); break;
                    case ResRemoveDynaMod remove: tags.Add(Norm((string)remove.m_dynaModClientTag)); break;
                }
            }
        }
        foreach (var quest in QuestTemplateCollection.GetAllQuests()) {
            if (quest is null) continue;
            Results(quest.m_startResults);
            Results(quest.m_endResults);
            foreach (var goal in quest.m_goals ?? []) {
                if (goal is null) continue;
                Results(goal.m_completeResults);
                foreach (ByteString t in goal.m_clientTags ?? []) tags.Add(Norm((string)t));
            }
        }
        tags.Remove(null);
        s_questTouched = Tuple.Create(version, tags);
        return tags;
    }

    public static ResultList FinishedUsageHides(string zonePath, GoalTemplate goal) {
        if (s_off || string.IsNullOrEmpty(zonePath) || goal is null || goal.m_goalType != GOAL_TYPE.GOAL_TYPE_USAGE) return null;
        if (!ResourceManager.TryLoadArchive(zonePath, out var wad)) return null;
        var data = ResourceManager.OpenZoneData(wad)?.ToArray();
        if (data is null || !new BindSerializer().Deserialize<WizZoneData>(data, 1u, out var zone) || zone?.m_objectList is null) return null;

        var tags = new HashSet<string>(goal.m_clientTags?.Select(t => Norm((string)t)) ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var usage in zone.m_objectList) {
            if (!tags.Contains(Norm((string?)usage?.m_zoneTag))) continue;
            // A thing some quest's "use" step names (by its placed tag or its template's name) is that step's to use, not a
            // wall left over: Sepidious's EM-Blockage_01 went after the sulfur barrel of EM-SEPI-MAIN-001, and the next
            // step, "Place Sulfur and Charcoal" at the blockage, had nothing to use.
            var blocker = zone.m_objectList
                .Where(o => !string.IsNullOrEmpty((string?)o?.m_zoneTag) && LooksLikeBlocker((string)o.m_zoneTag)
                            && !UsedByAStep(o))
                .Select(o => (Object: o, Distance: DistanceSquared(o.m_location, usage.m_location)))
                .Where(x => x.Distance <= 25000000d)
                .OrderBy(x => x.Distance)
                .FirstOrDefault().Object;
            if (blocker is not null) tags.Add(Norm((string)blocker.m_zoneTag));
        }

        var results = new ResultList { m_results = [] };
        foreach (var tag in tags) {
            results.m_results.Add(new ResAddDynaMod {
                m_dynaModClientTag = tag + " instance",
                m_dynaModState = "",
                m_zoneName = "",
                m_bShowsObject = false,
                m_dynaModRemove = true,
                m_persist = true,
            });
        }
        return results.m_results.Count > 0 ? results : null;
    }

    public static List<string> HideTagsBlockingActiveUsage(Wizard wizard) {
        var result = new List<string>();
        if (s_off) return result;
        foreach (var dynamod in (wizard?.DynamodSet?.Dynamods ?? []).ToList()) {
            if (dynamod is not null && !string.IsNullOrEmpty(dynamod.ClientTag)
                && IsUsageHide(dynamod.ModState) && ActiveUsageNames(wizard, dynamod.ClientTag)) {
                result.Add(dynamod.ClientTag);
            }
        }
        return result;
    }

    public static void ReleaseHidesBlockingActiveUsage(Wizard wizard) {
        if (wizard is null) return;
        foreach (var tag in HideTagsBlockingActiveUsage(wizard).ToList()) {
            try { wizard.RemoveDynamod(tag); }
            catch (InvalidOperationException) { }
        }
    }

    public static void ReleaseHidesBlockingActivePersonaGoals(Wizard wizard) {
        if (wizard is null) return;
        var personas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var quest in (wizard.QuestBehavior?.CurrentQuestInstances ?? []).ToList()) {
            QuestTemplate questTemplate;
            try { questTemplate = QuestTemplateCollection.GetQuestByName(quest.QuestName); }
            catch { continue; }
            foreach (var progress in quest.GoalProgress ?? []) {
                if (quest.IsGoalActive(progress.GoalName)
                    && questTemplate?.m_goals?.FirstOrDefault(g => g.m_goalName == progress.GoalName) is PersonaGoalTemplate persona
                    && !string.IsNullOrEmpty(persona.m_personaName)) {
                    personas.Add(NormalizePersona(persona.m_personaName));
                }
            }
        }
        foreach (var dynamod in wizard.DynamodSet?.Dynamods?.ToList() ?? []) {
            if (dynamod is null || string.IsNullOrEmpty(dynamod.ClientTag)) continue;
            if (personas.Contains(NormalizePersona(Norm(dynamod.ClientTag)))) wizard.RemoveDynamod(dynamod.ClientTag);
        }
    }

    private static bool IsUsageHide(string state) =>
        string.IsNullOrEmpty(state) || state.Equals("Off", StringComparison.OrdinalIgnoreCase)
        || state.Equals("Gone", StringComparison.OrdinalIgnoreCase);

    private static string NormalizePersona(string name) {
        if (string.IsNullOrEmpty(name)) return "";
        name = Norm(name);
        return name.EndsWith("_Persona", StringComparison.OrdinalIgnoreCase)
            ? name[..^"_Persona".Length]
            : name;
    }

    private static double DistanceSquared(Imcodec.Math.Vector3 a, Imcodec.Math.Vector3 b) {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        var dz = a.Z - b.Z;
        return dx * dx + dy * dy + dz * dz;
    }
}
