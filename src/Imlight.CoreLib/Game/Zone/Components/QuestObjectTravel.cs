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
using System.Linq;
using Akka.Actor;
using Imcodec.ObjectProperty.TypeCache;
using Imlight.CoreLib.Game.Zone.Core;
using Imlight.CoreLib.Shared.Packets;
using Imlight.CoreLib.WizardData.Collections;
using Imlight.CoreLib.WizardData.Models.Player;

namespace Imlight.CoreLib.Game.Zone.Components;

/// <summary>
/// A thing whose use waits on a quest's step takes the wizard to where that quest goes on, when the quest's open step is
/// in another zone. Some places have no door at all: the live server sends the wizard there when the thing is used.
/// Qyburn Stellargaze's Stellarometer in the Arcanum (usable once "talk to Qyburn Stellargaze" of AR-PreNV-MAIN-001 is
/// done) is the only way into the Unformed World; the rebuilt quest has no step for it, so using it did nothing.
/// Things that count for a step themselves, doors, sigils and people are left to their own services.
/// </summary>
internal static class QuestObjectTravel {

    internal static void AfterUse(ZoneEntity entity, IActorRef playerActor, Wizard wizard) {
        if (wizard?.QuestBehavior?.CurrentQuestInstances is not { } quests || playerActor is null
            || entity.Template is not GameObjectTemplate template
            || entity.Zone?.ZonePath is not { Length: > 0 } here) {
            return;
        }

        var named = template.m_behaviors?
            .OfType<InteractableBehaviorTemplate>()
            .SelectMany(b => b.m_interactOptions ?? [])
            .Where(o => o is not null)
            // Read by name: upstream Imcodec gives only the state options this field, the plain ones need a local Imcodec
            // edit (the Stellarometer's option is plain). shortcut: reflection, drop it once Imcodec carries the field.
            .SelectMany(o => (o.GetType().GetProperty("m_requirements")?.GetValue(o) as RequirementList)?.m_requirements ?? [])
            .Select(r => r switch {
                ReqHasGoal g => (string) g.m_questName,
                ReqHasQuest q => (string) q.m_questName,
                ReqHasEntry e when e.m_isQuestRegistry => (string) e.m_questName,
                _ => null,
            })
            .Where(n => !string.IsNullOrEmpty(n))
            .Select(Imlight.CoreLib.WizardData.QuestCodeAliases.Resolve)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (named is null || named.Count == 0) {
            return;
        }

        foreach (var quest in quests.Where(q => q is not null && named.Contains(q.QuestName))) {
            if (QuestTemplateCollection.GetQuestByName(quest.QuestName) is not { m_goals: { } goals } questTemplate) {
                continue;
            }

            var open = quest.GoalProgress?.FirstOrDefault(g => g is not null && g.DoesPlayerHaveGoal() && !g.IsGoalCompleted());
            var index = open is null ? -1 : goals.FindIndex(g => g is not null && g.m_goalName == open.GoalName);
            if (index < 0 || Imlight.CoreLib.Game.Tools.QuestStepSpots.Find(questTemplate, index + 1) is not { } spot
                || string.IsNullOrEmpty(spot.Zone) || string.Equals(spot.Zone, here, StringComparison.OrdinalIgnoreCase)) {
                continue;
            }

            Imlight.Common.Logger.Information("Quest thing {0} in {1}: used on {2}, whose open step {3} is in {4}; it takes the wizard there ({5}).",
                Imlight.Common.Logger.Args((string) template.m_objectName, here, quest.QuestName, open.GoalName, spot.Zone, spot.Location));
            playerActor.Tell(new ZONE_102_PROTOCOL.MSG_ZONETRANSFER {
                DestinationZone = spot.Zone,
                DestinationLocation = spot.Location ?? "",
                SendToClient = true,
                ByZoneDoor = true,
            });
            return;
        }
    }
}
