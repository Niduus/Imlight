/*
 * Imlight
 * Copyright (C) 2025 Revive101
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
using Imcodec.ObjectProperty.TypeCache;
using Imlight.CoreLib.WizardData.Models.Player;

namespace Imlight.CoreLib.Game.Requirements.Handlers;

internal sealed class ReqHasEntryHandler : BaseRequirementHandler<ReqHasEntry> {

    public override bool Evaluate(IRequirementContext context) {
        var wizard = context.GetWizard();
        if (wizard == null) {
            return false;
        }

        // The game's code for a quest we rebuilt, as the quest or at the front of an entry ("LM-NIGHT-MAIN-001_Complete").
        var questName = Imlight.CoreLib.WizardData.QuestCodeAliases.Resolve(Requirement.m_questName);
        if (Requirement.m_isQuestRegistry && string.IsNullOrEmpty(questName)) {
            return false;
        }

        var entryName = Requirement.m_isQuestRegistry
            ? (string) Requirement.m_entryName
            : Imlight.CoreLib.WizardData.QuestCodeAliases.ResolveEntry(Requirement.m_entryName);
        if (string.IsNullOrEmpty(entryName)) {
            return false;
        }

        // A quest the Manager's Quest Editor skips counts as done for everything that waits for it.
        if (Requirement.m_isQuestRegistry
            && string.Equals(entryName, "Complete", StringComparison.OrdinalIgnoreCase)
            && Imlight.CoreLib.Game.Quests.QuestOptions.IsSkipped(questName)) {
            return true;
        }

        // The same for the "<quest>_Complete" entry the game keeps when a quest is done (dungeon sigils ask for it).
        if (!Requirement.m_isQuestRegistry
            && entryName.ToString() is var entry
            && entry.EndsWith("_Complete", StringComparison.OrdinalIgnoreCase)
            && Imlight.CoreLib.Game.Quests.QuestOptions.IsSkipped(entry[..^"_Complete".Length])) {
            return true;
        }

        // A quest of the live game the server has no file for, which the game's files wait on (QuestsCountedDone.json),
        // counts as done: Cyclops Lane's chariot to Aquila waits for "WC-PreAQ-C02-002_Complete" (2026-12-18).
        if (Requirement.m_isQuestRegistry
            && string.Equals(entryName, "Complete", StringComparison.OrdinalIgnoreCase)
            && Imlight.CoreLib.WizardData.QuestsCountedDone.Has(questName)) {
            return true;
        }

        if (!Requirement.m_isQuestRegistry
            && entryName.ToString() is var countedEntry
            && countedEntry.EndsWith("_Complete", StringComparison.OrdinalIgnoreCase)
            && Imlight.CoreLib.WizardData.QuestsCountedDone.Has(countedEntry[..^"_Complete".Length])) {
            return true;
        }

        // The game sets "<quest>_Complete" when the quest ends; the rebuilt quests do not all set it, so a door that asks
        // for it stayed shut for a wizard who finished the quest (Arcanum's way to the Musicology Office waits for
        // "AR-PreKARA-MAIN-001_Complete"). Having finished the quest counts.
        if (!Requirement.m_isQuestRegistry
            && entryName.ToString() is var doneEntry
            && doneEntry.EndsWith("_Complete", StringComparison.OrdinalIgnoreCase)
            && wizard.HasCompletedQuest(Imlight.CoreLib.WizardData.QuestCodeAliases.Resolve(doneEntry[..^"_Complete".Length])
                                         ?? doneEntry[..^"_Complete".Length])) {
            return true;
        }

        if (Requirement.m_isQuestRegistry
            && string.Equals(entryName, "Complete", StringComparison.OrdinalIgnoreCase)
            && context is IZoneStateContext { InstanceQuestCompleted: { } instanceCompleted }
            && instanceCompleted(questName) is { } completed) {
            return completed;
        }

        return GetEntryValue(wizard, questName, entryName);
    }

    private bool GetEntryValue(Wizard wizard, string questName, string entryName) {
        if (Requirement.m_isQuestRegistry) {
            return wizard.HasQuestRegistryValue(questName, entryName);
        }
        else {
            return wizard.HasRegistryValue(entryName);
        }
    }

}