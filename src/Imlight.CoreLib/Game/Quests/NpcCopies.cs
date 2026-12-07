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
using Imcodec.ObjectProperty.TypeCache;
using Imlight.CoreLib.WizardData.Collections;
using Imlight.CoreLib.WizardData.Models.Player;

namespace Imlight.CoreLib.Game.Quests;

/// <summary>
/// A room can hold two copies of one NPC, each meant for another part of the story: the Precinct has Dog Tracy as
/// LM-HEAP-NPC03 and LM-HEAP-NPC03e, and the game takes one away by events of quests the server rebuilt without them, so
/// both stood side by side. While a step the wizard is on names one copy exactly, the room's other copies are hidden from
/// that wizard. Nothing is saved: the hides go with the zone's mods and end when no step names a copy.
/// </summary>
internal static class NpcCopies {

    private static readonly Regex s_copy = new(@"^(?<main>.*\d)(?:-?[A-Za-z])?$", RegexOptions.Compiled);

    /// <summary>The copies to hide from this wizard in this zone (their placed tags).</summary>
    internal static List<string> HiddenFor(Wizard wizard, string zone) {
        var hidden = new List<string>();
        if (wizard?.QuestBehavior?.CurrentQuestInstances is not { } quests || string.IsNullOrEmpty(zone)) {
            return hidden;
        }

        // The NPCs the wizard's current steps name, as object names.
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var quest in quests) {
            if (QuestTemplateCollection.GetQuestByName(quest.QuestName) is not { } template) {
                continue;
            }

            foreach (var goal in template.m_goals.OfType<PersonaGoalTemplate>().Where(g => quest.IsGoalActive(g.m_goalName))) {
                var name = PersonaName.Key(goal.m_personaName);
                if (!string.IsNullOrEmpty(name)) {
                    named.Add(name);
                }
            }
        }

        if (named.Count == 0) {
            return hidden;
        }

        var tags = Zone.Core.ZoneObjectTags.Tags(zone);
        foreach (var family in tags.Where(t => !t.Contains("standin", StringComparison.OrdinalIgnoreCase))
                     .Select(t => (Tag: t, Name: PersonaName.Key(t.Replace(" instance", "", StringComparison.OrdinalIgnoreCase))))
                     .Where(t => s_copy.IsMatch(t.Name))
                     .GroupBy(t => s_copy.Match(t.Name).Groups["main"].Value, StringComparer.OrdinalIgnoreCase)
                     .Where(g => g.Count() > 1)) {
            if (!family.Any(c => named.Contains(c.Name))) {
                continue;
            }

            hidden.AddRange(family.Where(c => !named.Contains(c.Name)).Select(c => c.Tag));
        }

        return hidden;
    }

}
