/*
 * Imlight
 * Copyright (C) 2026 Niduus
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with this program. If not, see <http://www.gnu.org/licenses/>.
 */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Imcodec.ObjectProperty.TypeCache;
using Imlight.Common;

namespace Imlight.CoreLib.Game.Quests;

/// <summary>
/// A talk step can name an NPC that is not placed in its zone while its own lines are said by a copy that is: Das Day
/// Afternoon's "Talk To Sandiago" names AR-ARC-NPC36 (in the Life School) for the Arcanum's hub, where its lines are
/// Sandiago's copy AR-ARC-NPC36-B beside Zander. The arrow and the talk went to his other copy across the hub (MoMi,
/// 2026-12-08). Such a step names that copy.
/// </summary>
internal static class TalkStepCopies {

    private static readonly Regex s_copy = new(@"^(?<main>.*\d)(?:-?[A-Za-z])?$", RegexOptions.Compiled);

    internal static void ApplyAll(IEnumerable<QuestTemplate> quests) {
        var list = (quests ?? []).ToList();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // The talk steps' zone files read side by side first (ZoneObjectTags keeps them): read one at a time in the loop
        // below, they held the server's start up about 10 of its 20 seconds (2026-12-09).
        var zones = list.SelectMany(q => (q?.m_goals ?? []).OfType<PersonaGoalTemplate>())
            .Select(g => (string) g.m_destinationZone).Where(z => !string.IsNullOrEmpty(z))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Parallel.ForEach(zones, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount) }, zone => {
            try {
                Placed(zone);
            }
            catch {
                // Read again, and reported, by the loop below.
            }
        });

        Zone.Core.ZoneObjectTags.Keep();
        var read = clock.ElapsedMilliseconds;
        var changed = 0;
        foreach (var quest in list) {
            foreach (var goal in (quest?.m_goals ?? []).OfType<PersonaGoalTemplate>()) {
                var zone = (string) goal.m_destinationZone;
                var persona = PersonaName.Key(goal.m_personaName);
                if (string.IsNullOrEmpty(zone)) {
                    continue;
                }

                if (s_copy.Match(persona) is not { Success: true } own) {
                    changed += SameNameStandingThere(quest, goal, zone, persona) ? 1 : 0;
                    continue;
                }

                // The step's own speakers that are other copies of its NPC (no zone read for the rest).
                var copies = ((goal.m_dialogList as ActorDialogList)?.m_dialogs ?? [])
                    .SelectMany(d => d?.m_dialogEntries ?? [])
                    .OfType<NPCDialogEntry>()
                    .Select(e => (Persona: (string) e.m_personaName, Key: PersonaName.Key(e.m_personaName)))
                    .Where(s => !string.Equals(s.Key, persona, StringComparison.OrdinalIgnoreCase)
                                && s_copy.Match(s.Key) is { Success: true } m
                                && string.Equals(m.Groups["main"].Value, own.Groups["main"].Value, StringComparison.OrdinalIgnoreCase))
                    .DistinctBy(s => s.Key, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var placed = Placed(zone);
                // A zone that can't be read, or the named NPC is there after all: left as it is.
                if (placed.Count == 0 || placed.Contains(persona)) {
                    continue;
                }

                var here = copies.Where(c => placed.Contains(c.Key)).ToList();
                if (here.Count != 1) {
                    changed += SameNameStandingThere(quest, goal, zone, persona) ? 1 : 0;
                    continue;
                }

                Logger.Information("Talk step copies: {0} step {1} talks to {2} in {3}, the copy placed there that says its lines (it named {4}).",
                    Logger.Args(quest.m_questName, goal.m_goalName, here[0].Persona, zone, (string) goal.m_personaName));
                goal.m_personaName = here[0].Persona;
                changed++;
            }
        }

        Logger.Information("Talk step copies: {0} talk steps name the copy placed in their zone ({1} zones read in {2} ms, checked in {3} ms).",
            Logger.Args(changed, zones.Count, read, clock.ElapsedMilliseconds - read));
    }

    // Built once per zone: rebuilt for every talk step (twice for some), it took most of the start's 9 seconds here.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, HashSet<string>> s_placed =
        new(StringComparer.OrdinalIgnoreCase);

    private static HashSet<string> Placed(string zone)
        => s_placed.GetOrAdd(zone, z => Zone.Core.ZoneObjectTags.Tags(z)
            .Select(t => PersonaName.Key(t.Replace(" instance", "", StringComparison.OrdinalIgnoreCase).Trim()))
            .ToHashSet(StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// The step's NPC is not placed in its zone, but exactly one NPC there has its game name: Woop Woop Workaround's
    /// "Talk To Opal Bilburrow" names WL-HOPE-NPC49, placed nowhere, while Opal stands in the Juggernaut Crab Theater
    /// as WL-HOPE-NPC05 (both NPCs_01749338). Nobody there had the talk (MoMi, 2026-12-08). Such a step names her.
    /// </summary>
    private static bool SameNameStandingThere(QuestTemplate quest, PersonaGoalTemplate goal, string zone, string persona) {
        var placed = Placed(zone);
        // If the original NPC is already there (or the zone is unknown), a name lookup cannot change the step.
        // Do not read its object template merely to discard the result.
        if (placed.Count == 0 || placed.Contains(persona)) {
            return false;
        }

        var name = DisplayKey(goal.m_personaName);
        if (string.IsNullOrEmpty(name)) {
            return false;
        }

        // Not a stand-in: the game builds those itself for its scenes (WL-StandIn-KrokodileDundara), so nobody talks to one.
        var here = (ByName(zone).GetValueOrDefault(name) ?? [])
            .Where(t => !string.Equals(t, persona, StringComparison.OrdinalIgnoreCase)).ToList();
        if (here.Count != 1) {
            return false;
        }

        Logger.Information("Talk step copies: {0} step {1} talks to {2} in {3}, placed there under the same name as {4}.",
            Logger.Args(quest.m_questName, goal.m_goalName, here[0], zone, (string) goal.m_personaName));
        goal.m_personaName = here[0] + PersonaName.SUFFIX;
        return true;
    }

    // A zone's placed NPCs (not stand-ins) by their game name, built once per zone: looked up for every object of the
    // zone on every talk step, the names took 2.6 seconds of the server's start (2026-12-09).
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Dictionary<string, List<string>>> s_byName =
        new(StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, List<string>> ByName(string zone)
        => s_byName.GetOrAdd(zone, z => Placed(z)
            .Where(t => !t.Contains("standin", StringComparison.OrdinalIgnoreCase))
            .Select(t => (Tag: t, Name: DisplayKey(t)))
            .Where(x => x.Name.Length > 0)
            .GroupBy(x => x.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Tag).ToList(), StringComparer.Ordinal));

    // Kept per name: the same objects stand in many zones.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> s_displayKeys =
        new(StringComparer.Ordinal);

    private static string DisplayKey(string personaOrObject)
        => s_displayKeys.GetOrAdd(personaOrObject ?? "", name =>
            Imlight.CoreLib.Game.Madlibs.QuestMadlibs.SpeakerTemplateOf(name, 0) is var id and not 0
            && Imlight.CoreLib.Shared.Resources.CoreObjectFactory.GetCoreTemplate(id) is GameObjectTemplate t
                ? (string) t.m_displayName ?? ""
                : "");

}
